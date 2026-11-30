using SDX86.Core;
using Turtel.X86;
using System.Text.Json;

if (args is ["--rom", string path])
{
    PrintRomSnapshot(path);
    return 0;
}

(string Name, Action Run)[] checks =
[
    (nameof(ResetState), ResetState),
    (nameof(RomAliases), RomAliases),
    (nameof(PhysicalMap), PhysicalMap),
    (nameof(A20Mask), A20Mask),
    (nameof(ResetVectorExecution), ResetVectorExecution),
    (nameof(IncompleteInstruction), IncompleteInstruction),
    (nameof(InstructionTooLong), InstructionTooLong),
    (nameof(MemoryOperandLimit), MemoryOperandLimit)
];
int failures = 0;
foreach ((string name, Action run) in checks)
{
    try
    {
        run();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception error)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {name}: {error}");
    }
}

Console.WriteLine($"{checks.Length - failures} passed, {failures} failed");
return failures == 0 ? 0 : 1;

static void PrintRomSnapshot(string path)
{
    var board = new BoardMemory(16, File.ReadAllBytes(path));
    var cpu = new Processor(board);
    for (int steps = 0; cpu.InstructionLinearAddress != 0xf0800; steps++)
    {
        if (steps == 100)
            throw new InvalidOperationException("The ROM did not reach the fixture endpoint.");
        cpu.Step();
    }

    string[] registerNames = ["EAX", "ECX", "EDX", "EBX", "ESP", "EBP", "ESI", "EDI"];
    var snapshot = new Dictionary<string, object>();
    for (int index = 0; index < registerNames.Length; index++)
        snapshot.Add(registerNames[index], cpu.GeneralRegisters[index]);
    int[] memory = new int[8];
    for (int index = 0; index < memory.Length; index++)
        memory[index] = board.ReadByte(0x200 + (ulong)index);
    snapshot.Add("memory", memory);
    Console.WriteLine(JsonSerializer.Serialize(snapshot));
}

static void ResetState()
{
    var cpu = new Processor(new BoardMemory(2));
    Equal(0xffff_fff0u, cpu.InstructionLinearAddress);
    Equal(0xfff0u, cpu.Eip);
    Equal(2u, cpu.EFlags);
    Equal(0x6000_0010u, cpu.Cr0);
    Equal(0u, cpu.Cr2);
    Equal(0u, cpu.Cr3);
    Equal(0u, cpu.Cr4);
    Equal(new SegmentState(0xf000, 0xffff_0000, 0xffff, 0x93), cpu.Cs);
    var data = new SegmentState(0, 0, 0xffff, 0x93);
    foreach (SegmentState segment in new[] { cpu.Ss, cpu.Ds, cpu.Es, cpu.Fs, cpu.Gs })
        Equal(data, segment);
    Equal(new DescriptorTable(0, 0xffff), cpu.Gdtr);
    Equal(new DescriptorTable(0, 0xffff), cpu.Idtr);
    ReadOnlySpan<uint> expectedRegisters = [0, 0, 0x610, 0, 0, 0, 0, 0];
    for (int index = 0; index < expectedRegisters.Length; index++)
        Equal(expectedRegisters[index], cpu.GeneralRegisters[index]);
}

static void RomAliases()
{
    byte[] image = new byte[65536];
    image[0] = 0x73;
    image[0xfff0] = 0xea;
    image[0xffff] = 0xfa;
    var board = new BoardMemory(2, image);
    image[0xfff0] = 0;
    Equal((byte)0x73, board.ReadByte(0x000f_0000));
    Equal((byte)0x73, board.ReadByte(0xffff_0000));
    Equal((byte)0xea, board.ReadByte(0x000f_fff0));
    Equal((byte)0xea, board.ReadByte(0xffff_fff0));
    board.WriteByte(0x000f_fff0, 0);
    board.WriteByte(0xffff_fff0, 0);
    Equal((byte)0xea, board.ReadByte(0xffff_fff0));
    Equal((byte)0xfa, board.ReadByte(0xffff_ffff));
    Equal((byte)0xff, board.ReadByte(0x1_ffff_ffff));
    Throws<ArgumentException>(() => new BoardMemory(2, new byte[65535]));
}

static void PhysicalMap()
{
    var board = new BoardMemory(2);
    Equal(0x20_0000UL, board.RamEnd);
    foreach (ulong address in new ulong[] { 0, 0x9_ffff, 0x10_0000, 0x1f_ffff })
    {
        Equal((byte)0, board.ReadByte(address));
        board.WriteByte(address, 0x4a);
        Equal((byte)0x4a, board.ReadByte(address));
    }

    foreach (ulong address in new ulong[] { 0xa_0000, 0xe_ffff, 0xf_0000, 0xf_ffff, 0x20_0000, 0xffff_fff0, 0x1_0000_0000 })
    {
        board.WriteByte(address, 0);
        Equal((byte)0xff, board.ReadByte(address));
    }
}

static void A20Mask()
{
    var board = new BoardMemory(4);
    board.WriteByte(0x20_0001, 0x11);
    board.WriteByte(0x30_0001, 0x22);
    board.A20Enabled = false;
    Equal((byte)0x11, board.ReadByte(0x30_0001));
    board.WriteByte(0x30_0001, 0x33);
    board.A20Enabled = true;
    Equal((byte)0x33, board.ReadByte(0x20_0001));
    Equal((byte)0x22, board.ReadByte(0x30_0001));
}

static void ResetVectorExecution()
{
    byte[] rom = new byte[65536];
    // JMP F000:0400 from the high reset alias, then MOV AX,1234 and NOP from the low alias.
    new byte[] { 0xea, 0x00, 0x04, 0x00, 0xf0 }.CopyTo(rom, 0xfff0);
    new byte[] { 0xb8, 0x34, 0x12, 0x90 }.CopyTo(rom, 0x0400);
    var cpu = new Processor(new BoardMemory(2, rom));
    cpu.Step();
    Equal(0x000f_0400u, cpu.InstructionLinearAddress);
    Equal(0x000f_0000u, cpu.Cs.Base);
    cpu.Step();
    Equal(0x1234u, cpu.GeneralRegisters[0]);
    cpu.Step();
    Equal(0x0404u, cpu.Eip);
    cpu.Reset();
    Equal(0xffff_fff0u, cpu.InstructionLinearAddress);
    Equal(0u, cpu.GeneralRegisters[0]);
}

static void IncompleteInstruction()
{
    byte[] rom = new byte[65536];
    // Jump to the last byte of the ROM where the immediate cannot be fetched.
    new byte[] { 0xea, 0xff, 0xff, 0x00, 0xf0 }.CopyTo(rom, 0xfff0);
    rom[0xffff] = 0xb8;
    var cpu = new Processor(new BoardMemory(2, rom));
    cpu.Step();
    Throws<NotSupportedException>(cpu.Step);
    Equal(0xffffu, cpu.Eip);
    Equal(0u, cpu.GeneralRegisters[0]);
}

static void InstructionTooLong()
{
    byte[] rom = new byte[65536];
    new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
    // Fourteen operand-size prefixes and an opcode fit. Fifteen prefixes and an opcode do not.
    Array.Fill(rom, (byte)0x66, 0, 14);
    rom[14] = 0x90;
    Array.Fill(rom, (byte)0x66, 15, 15);
    rom[30] = 0x90;
    var cpu = new Processor(new BoardMemory(2, rom));
    cpu.Step();
    cpu.Step();
    Equal(15u, cpu.Eip);
    Throws<NotSupportedException>(cpu.Step);
    Equal(15u, cpu.Eip);
}

static void MemoryOperandLimit()
{
    byte[] rom = new byte[65536];
    new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
    // MOV AX,1234; MOV [FFFF],AX. The whole word must fit before writing the first byte.
    new byte[] { 0xb8, 0x34, 0x12, 0x89, 0x06, 0xff, 0xff }.CopyTo(rom, 0);
    var board = new BoardMemory(2, rom);
    var cpu = new Processor(board);
    cpu.Step();
    cpu.Step();
    Throws<NotSupportedException>(cpu.Step);
    Equal(3u, cpu.Eip);
    Equal((byte)0, board.ReadByte(0xffff));
}

static void Equal<T>(T expected, T actual) where T : IEquatable<T>
{
    if (!expected.Equals(actual))
        throw new InvalidOperationException($"Expected {expected}, got {actual}.");
}

static void Throws<T>(Action action) where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}
