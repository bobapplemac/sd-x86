using System.Buffers.Binary;
using System.Text;
using SDx86.Machine;
using Turtel.x86;

namespace SDx86.Host.Boot;

/// <summary>Places a modern i386 bzImage and its 32-bit entry data in board RAM.</summary>
public static class LinuxBoot
{
    private const int SetupHeader = 0x01f1;
    private const int BootParamsSize = 0x1000;
    private const int E820Count = 0x01e8;
    private const int E820Table = 0x02d0;
    private const uint GdtAddress = 0x8000;
    private const uint BootParamsAddress = 0x10000;
    private const uint CommandLineAddress = 0x20000;
    private const uint PageSize = 4096;

    public static LinuxBootEntry Load(BoardMemory board, ReadOnlySpan<byte> kernel, ReadOnlySpan<byte> initrd, string commandLine)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(commandLine);
        if (commandLine.Contains('\0'))
            throw new ArgumentException("The command line contains a NUL character.", nameof(commandLine));

        if (kernel.Length < 0x0264 || Read16(kernel, 0x01fe) != 0xaa55 ||
            Read32(kernel, 0x0202) != 0x5372_6448 || kernel[0x0200] != 0xeb)
            throw new InvalidDataException("The input does not contain a Linux setup header.");

        int headerEnd = 0x0202 + kernel[0x0201];
        int setupSectors = kernel[SetupHeader] == 0 ? 4 : kernel[SetupHeader];
        int payloadStart = (setupSectors + 1) * 512;
        if (headerEnd < 0x0264 || headerEnd > 0x0290 || headerEnd > payloadStart || payloadStart >= kernel.Length)
            throw new InvalidDataException("The Linux setup header or protected-mode payload is out of bounds.");

        if (Read16(kernel, 0x0206) < 0x020c || (kernel[0x0211] & 1) == 0 ||
            (Read16(kernel, 0x0236) & 1) != 0)
            throw new InvalidDataException("A 32-bit bzImage with Linux boot protocol 2.12 or later is required.");

        ReadOnlySpan<byte> payload = kernel[payloadStart..];
        ulong preferred = Read64(kernel, 0x0258);
        uint initSize = Read32(kernel, 0x0260);
        if (initSize == 0)
            throw new InvalidDataException("The Linux setup header does not specify an initialization footprint.");

        bool relocatable = kernel[0x0234] != 0;
        ulong entry = BoardMemory.ExtendedRamBase;
        ulong runtime = preferred;
        if (relocatable)
        {
            uint alignment = Read32(kernel, 0x0230);
            if (alignment == 0 || (alignment & (alignment - 1)) != 0)
                throw new InvalidDataException("The kernel alignment is not a power of two.");

            entry = AlignUp(entry, alignment);
            ulong required = Math.Max((ulong)payload.Length, initSize);
            if ((preferred & (alignment - 1)) == 0 && FitsExtendedRam(preferred, required, board.RamEnd))
                entry = preferred;

            // Linux rounds up the larger of the load and preferred addresses for initialization.
            runtime = Math.Max(entry, preferred);
            if (runtime <= board.RamEnd)
                runtime = AlignUp(runtime, alignment);
        }

        if (!FitsExtendedRam(entry, (ulong)payload.Length, board.RamEnd) ||
            !FitsExtendedRam(runtime, initSize, board.RamEnd))
            throw new InvalidDataException("The protected-mode kernel and initialization footprint do not fit in RAM.");

        ulong kernelEnd = Math.Max(entry + (ulong)payload.Length, runtime + initSize);
        uint initrdAddress = 0;
        if (!initrd.IsEmpty)
        {
            // initrd_addr_max is the highest usable byte, while RamEnd is exclusive.
            ulong end = Math.Min(board.RamEnd, (ulong)Read32(kernel, 0x022c) + 1);
            if ((ulong)initrd.Length > end)
                throw new InvalidDataException("The initial RAM disk is too large.");

            ulong start = (end - (ulong)initrd.Length) & ~(PageSize - 1UL);
            if (start < kernelEnd)
                throw new InvalidDataException("The initial RAM disk overlaps the kernel initialization area.");
            initrdAddress = (uint)start;
        }

        int commandBytes = Encoding.UTF8.GetByteCount(commandLine);
        if ((uint)commandBytes > Read32(kernel, 0x0238) ||
            (ulong)commandBytes + 1 > BoardMemory.ConventionalRamEnd - CommandLineAddress)
            throw new ArgumentException("The command line exceeds the available Linux boot buffer.", nameof(commandLine));

        byte[] command = new byte[commandBytes + 1];
        Encoding.UTF8.GetBytes(commandLine, command);
        byte[] bootParams = new byte[BootParamsSize];
        kernel[SetupHeader..headerEnd].CopyTo(bootParams.AsSpan(SetupHeader));
        bootParams[0x0210] = 0xff; // Unregistered loader ID.
        Write32(bootParams, 0x0214, (uint)entry);
        Write32(bootParams, 0x0218, initrdAddress);
        Write32(bootParams, 0x021c, (uint)initrd.Length);
        Write32(bootParams, 0x0228, CommandLineAddress);
        bootParams.AsSpan(0x023c, 12).Clear(); // PC hardware subarchitecture.
        bootParams.AsSpan(0x0250, 8).Clear(); // No setup_data list.

        WriteE820(bootParams, 0, 0, BoardMemory.ConventionalRamEnd, 1);
        WriteE820(bootParams, 1, BoardMemory.ConventionalRamEnd,
            BoardMemory.ExtendedRamBase - BoardMemory.ConventionalRamEnd, 2);
        WriteE820(bootParams, 2, BoardMemory.ExtendedRamBase, board.RamEnd - BoardMemory.ExtendedRamBase, 1);
        bootParams[E820Count] = 3;

        Span<byte> gdt = stackalloc byte[32];
        gdt.Clear();
        // Flat ring-0 code and data, with 32-bit defaults, 4 KiB limit granularity and accessed bits set.
        BinaryPrimitives.WriteUInt64LittleEndian(gdt[16..], 0x00cf_9b00_0000_ffff);
        BinaryPrimitives.WriteUInt64LittleEndian(gdt[24..], 0x00cf_9300_0000_ffff);

        board.LoadRam((uint)entry, payload);
        board.LoadRam(GdtAddress, gdt);
        board.LoadRam(BootParamsAddress, bootParams);
        board.LoadRam(CommandLineAddress, command);
        if (!initrd.IsEmpty)
            board.LoadRam(initrdAddress, initrd);

        board.A20Enabled = true;
        return new LinuxBootEntry((uint)entry, BootParamsAddress, BootParamsAddress, GdtAddress, (ushort)(gdt.Length - 1));
    }

    private static bool FitsExtendedRam(ulong start, ulong length, ulong end) =>
        start >= BoardMemory.ExtendedRamBase && start <= end && length <= end - start;

    private static ulong AlignUp(ulong address, uint alignment) =>
        (address + alignment - 1) & ~((ulong)alignment - 1);

    private static void WriteE820(Span<byte> bootParams, int index, ulong start, ulong length, uint type)
    {
        Span<byte> entry = bootParams[(E820Table + index * 20)..];
        BinaryPrimitives.WriteUInt64LittleEndian(entry, start);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], length);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[16..], type);
    }

    private static ushort Read16(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);

    private static uint Read32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);

    private static ulong Read64(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt64LittleEndian(bytes[offset..]);

    private static void Write32(Span<byte> bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[offset..], value);
}

public readonly record struct LinuxBootEntry(
    uint InstructionPointer, uint BootParamsAddress, uint StackPointer, uint GdtBase, ushort GdtLimit)
{
    public void Enter(Processor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        Span<uint> registers = stackalloc uint[8];
        registers.Clear();
        registers[4] = StackPointer; // ESP
        registers[6] = BootParamsAddress; // ESI
        processor.InitializeFlatProtectedMode(
            new DescriptorTable(GdtBase, GdtLimit), 0x10, 0x18, InstructionPointer, registers);
    }
}
