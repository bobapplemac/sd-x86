using System.Buffers.Binary;
using SDX86.Core;
using Turtel.X86;

internal static class ControlTransferChecks
{
    public static void RepeatedMovePreservesPartialProgress()
    {
        byte[] rom = new byte[65536];
        byte[] jump = [0xea, 0, 0, 0, 0xf0];
        jump.CopyTo(rom, 0xfff0);
        byte[] program =
        [
            0xbe, 0xfd, 0xff, // MOV SI,FFFDh
            0xbf, 0x00, 0x02, // MOV DI,0200h
            0xb9, 0x02, 0x00, // MOV CX,2
            0xf3, 0xa5        // REP MOVSW
        ];
        program.CopyTo(rom, 0);
        var board = new BoardMemory(2, rom);
        board.LoadRam(0xfffd, [0xaa, 0xcc, 0xbb]);
        var processor = new Processor(board);
        for (int step = 0; step < 5; step++)
            processor.Step();

        CheckProgress();
        try
        {
            processor.Step();
            throw new InvalidOperationException("The second word should cross the source segment limit.");
        }
        catch (NotSupportedException error) when (error.Message.Contains("segment-limit"))
        {
            CheckProgress();
        }

        void CheckProgress()
        {
            Require(processor.Eip == 9 && processor.GeneralRegisters[1] == 1 &&
                processor.GeneralRegisters[6] == 0xffff && processor.GeneralRegisters[7] == 0x0202,
                "REP MOVSW must preserve the next source, destination, count and EIP.");
            Require(board.ReadByte(0x200) == 0xaa && board.ReadByte(0x201) == 0xcc && board.ReadByte(0x202) == 0,
                "Only the first element should have been written.");
        }
    }

    public static void ReloadsProtectedModeGdtAndSegment()
    {
        var board = new BoardMemory(2);
        byte[] initialGdt = new byte[32];
        BinaryPrimitives.WriteUInt64LittleEndian(initialGdt.AsSpan(16), 0x00cf_9b00_0000_ffff);
        BinaryPrimitives.WriteUInt64LittleEndian(initialGdt.AsSpan(24), 0x00cf_9300_0000_ffff);
        board.LoadRam(0x8000, initialGdt);

        byte[] program =
        [
            0x0f, 0x01, 0x15, 0x00, 0x50, 0x02, 0x00, // LGDT [25000h]
            0xb8, 0x18, 0x00, 0x00, 0x00,             // MOV EAX,18h
            0x8e, 0xd8,                               // MOV DS,AX
            0x8b, 0x1d, 0, 0, 0, 0                     // MOV EBX,[0]
        ];
        board.LoadRam(0x10_0000, program);
        board.LoadRam(0x25000, [31, 0, 0, 0x60, 0x02, 0]);
        // Present, writable data descriptor with accessed clear, base 30000h, byte limit FFh.
        board.LoadRam(0x26018, [0xff, 0, 0, 0, 3, 0x92, 0x40, 0]);
        board.LoadRam(0x30000, [0x12, 0x34, 0x56, 0x78]);

        var processor = new Processor(board);
        processor.InitializeFlatProtectedMode(new DescriptorTable(0x8000, 31), 0x10, 0x18, 0x10_0000, new uint[8]);
        for (int step = 0; step < 4; step++)
            processor.Step();

        Require(processor.Gdtr == new DescriptorTable(0x26000, 31), "LGDT must load base and limit.");
        Require(processor.Ds == new SegmentState(0x18, 0x30000, 0xff, 0x4093),
            "MOV DS must load the new hidden descriptor state.");
        Require(board.ReadByte(0x2601d) == 0x93, "The descriptor access bit must be set in RAM.");
        Require(processor.GeneralRegisters[3] == 0x7856_3412, "The data read must use the new segment base.");
    }

    public static void LoadsLocalAndTaskDescriptors()
    {
        var board = new BoardMemory(2);
        byte[] gdt = new byte[48];
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(16), 0x00cf_9b00_0000_ffff);
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(24), 0x00cf_9300_0000_ffff);
        // 32-bit TSS at 30000h, limit 67h. LDT at 28000h with one entry.
        gdt[32] = 0x67;
        gdt[36] = 3;
        gdt[37] = 0x89;
        gdt[40] = 7;
        gdt[43] = 0x80;
        gdt[44] = 2;
        gdt[45] = 0x82;
        board.LoadRam(0x8000, gdt);
        board.LoadRam(0x28000, [0xff, 0, 0, 0, 4, 0x92, 0x40, 0]);
        board.LoadRam(0x40000, [0x56, 0x34, 0x12, 0x78]);
        board.LoadRam(0x10_0000,
        [
            0xb8, 0x20, 0, 0, 0, // MOV EAX,20h
            0x0f, 0x00, 0xd8,    // LTR AX
            0x0f, 0x00, 0xc9,    // STR ECX
            0xb8, 0x28, 0, 0, 0, // MOV EAX,28h
            0x0f, 0x00, 0xd0,    // LLDT AX
            0xb8, 4, 0, 0, 0,    // MOV EAX,4h (index 0 in the LDT)
            0x8e, 0xd8,          // MOV DS,AX
            0xa1, 0, 0, 0, 0     // MOV EAX,[0]
        ]);
        var cpu = new Processor(board);
        cpu.InitializeFlatProtectedMode(new DescriptorTable(0x8000, 47), 0x10, 0x18, 0x10_0000, new uint[8]);
        for (int step = 0; step < 8; step++)
            cpu.Step();

        Require(cpu.TaskRegister == new SegmentState(0x20, 0x30000, 0x67, 0x8b), "LTR must cache the busy TSS descriptor.");
        Require(board.ReadByte(0x8025) == 0x8b && cpu.GeneralRegisters[1] == 0x20,
            "LTR must set the busy bit, and STR must read back the selector.");
        Require(cpu.Ldtr == new SegmentState(0x28, 0x28000, 7, 0x82) && cpu.Ds.Selector == 4,
            "LLDT must permit loading a data selector from the LDT.");
        Require(cpu.GeneralRegisters[0] == 0x7812_3456, "The data access must use the LDT descriptor base.");
    }

    public static void RepeatedCompareRestoresFlagsOnFault()
    {
        byte[] rom = new byte[65536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        // MOV DI,FFFDh; MOV CX,2; REPNE SCASW. The second element crosses the segment.
        new byte[] { 0xbf, 0xfd, 0xff, 0xb9, 2, 0, 0xf2, 0xaf }.CopyTo(rom, 0);
        var board = new BoardMemory(2, rom);
        board.LoadRam(0xfffd, [1, 0, 0]);
        var cpu = new Processor(board);
        for (int step = 0; step < 4; step++)
            cpu.Step();

        Require(cpu.Eip == 6 && cpu.EFlags != 2, "The first comparison must update flags and retain EIP.");
        try
        {
            cpu.Step();
            throw new InvalidOperationException("The next compare must stop at the segment limit.");
        }
        catch (NotSupportedException error) when (error.Message.Contains("segment-limit"))
        {
            Require(cpu.EFlags == 2 && cpu.Eip == 6 && cpu.GeneralRegisters[1] == 1 && cpu.GeneralRegisters[7] == 0xffff,
                "A repeat comparison fault must restore the original flags and preserve iteration progress.");
        }
    }

    public static void LockRejectsRegisterDestination()
    {
        byte[] rom = new byte[65536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        new byte[] { 0xb8, 0x34, 0x12, 0xf0, 0x87, 0xc0 }.CopyTo(rom, 0);
        var cpu = new Processor(new BoardMemory(2, rom));
        cpu.Step();
        cpu.Step();
        try
        {
            cpu.Step();
            throw new InvalidOperationException("LOCK XCHG with a register destination must fail.");
        }
        catch (NotSupportedException error) when (error.Message.Contains("LOCK"))
        {
            Require(cpu.Eip == 3 && cpu.GeneralRegisters[0] == 0x1234 && cpu.EFlags == 2,
                "An invalid LOCK encoding must preserve EIP, the operand and flags.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
