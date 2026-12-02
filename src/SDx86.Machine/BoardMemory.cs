using System.Buffers.Binary;
using Turtel.x86;

namespace SDx86.Machine;

public sealed class BoardMemory : IPhysicalMemory
{
    public const int DefaultRamMiB = 256;
    public const int SystemRomSize = 64 * 1024;
    public const ulong ConventionalRamEnd = 0x000a_0000;
    public const ulong SystemRomBase = 0x000f_0000;
    public const ulong ExtendedRamBase = 0x0010_0000;
    public const ulong ResetRomBase = 0xffff_0000;

    private const ulong A20Bit = 1UL << 20;
    private readonly byte[] ram;
    private readonly byte[]? systemRom;
    private bool a20Enabled = true;

    public BoardMemory(int ramMiB = DefaultRamMiB, ReadOnlySpan<byte> systemRom = default)
    {
        const int bytesPerMiB = 1024 * 1024;
        if (ramMiB < 1 || ramMiB > Array.MaxLength / bytesPerMiB)
            throw new ArgumentOutOfRangeException(nameof(ramMiB));
        if (!systemRom.IsEmpty && systemRom.Length != SystemRomSize)
            throw new ArgumentException("System ROM must be exactly 64 KiB.", nameof(systemRom));

        ram = new byte[ramMiB * bytesPerMiB];
        this.systemRom = systemRom.IsEmpty ? null : systemRom.ToArray();
    }

    public ulong RamEnd => (ulong)ram.Length;
    public bool A20Enabled
    {
        get => a20Enabled;
        set
        {
            if (value == a20Enabled)
                return;
            a20Enabled = value;
            AddressMappingVersion++;
        }
    }
    public bool HasStableInstructionReads => true;
    public bool SupportsReadTranslationCache => true;
    public bool SupportsWriteTranslationCache => true;
    public ulong AddressMappingVersion { get; private set; }

    public byte ReadByte(ulong address)
    {
        address = ApplyA20(address);
        if (IsRam(address))
            return ram[(int)address];

        if (systemRom is not null)
        {
            if (address >= SystemRomBase && address < ExtendedRamBase)
                return systemRom[(int)(address - SystemRomBase)];
            if (address >= ResetRomBase && address < ResetRomBase + SystemRomSize)
                return systemRom[(int)(address - ResetRomBase)];
        }

        return 0xff;
    }

    public void WriteByte(ulong address, byte value)
    {
        address = ApplyA20(address);
        if (IsRam(address))
            ram[(int)address] = value;
    }

    public bool TryReadAligned(ulong address, int bytes, out ulong value)
    {
        address = ApplyA20(address);
        // RAM endpoints and the A20 alias boundary are aligned to both supported widths.
        if (bytes is 4 or 8 && (address & (uint)(bytes - 1)) == 0 && IsRam(address))
        {
            ReadOnlySpan<byte> data = ram.AsSpan((int)address, bytes);
            value = bytes == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(data) :
                BinaryPrimitives.ReadUInt64LittleEndian(data);
            return true;
        }

        value = 0;
        return false;
    }

    public bool TryWriteAligned(ulong address, int bytes, ulong value)
    {
        address = ApplyA20(address);
        // RAM endpoints and the A20 alias boundary are aligned to both supported widths.
        if (bytes is not (4 or 8) || (address & (uint)(bytes - 1)) != 0 || !IsRam(address))
            return false;

        Span<byte> data = ram.AsSpan((int)address, bytes);
        if (bytes == 4)
            BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)value);
        else
            BinaryPrimitives.WriteUInt64LittleEndian(data, value);
        return true;
    }

    /// <summary>Copies host-loaded bytes into a contiguous range of installed RAM.</summary>
    public void LoadRam(uint address, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return;

        ulong end = (ulong)address + (uint)data.Length;
        bool inConventionalRam = end <= ConventionalRamEnd;
        bool inExtendedRam = address >= ExtendedRamBase && end <= RamEnd;
        if (!inConventionalRam && !inExtendedRam)
            throw new ArgumentOutOfRangeException(nameof(address), "The data must fit in one RAM range.");

        data.CopyTo(ram.AsSpan((int)address, data.Length));
    }

    private ulong ApplyA20(ulong address) => A20Enabled ? address : address & ~A20Bit;

    private bool IsRam(ulong address) =>
        address < ConventionalRamEnd || (address >= ExtendedRamBase && address < RamEnd);
}
