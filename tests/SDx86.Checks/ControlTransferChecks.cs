using System.Buffers.Binary;
using SDx86.Machine;
using Turtel.x86;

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
            processor.ExecuteInstruction();
            throw new InvalidOperationException("The second word should cross the source segment limit.");
        }
        catch (CpuFault fault) when (fault.Vector == 13)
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

    public static void CodeTransferChecksPrivilegeBeforePresence()
    {
        (string Name, byte[] Instruction)[] transfers =
        [
            ("CALL gate", [0x9a, 0, 0, 0, 0, 0x28, 0]),
            ("JMP gate", [0xea, 0, 0, 0, 0, 0x28, 0]),
            ("INT 30h", [0xcd, 0x30]),
            ("RETF", [0xcb]),
            ("IRETD", [0xcf])
        ];
        foreach ((string name, byte[] instruction) in transfers)
        {
            CheckFault(name, instruction, access: 0x7a, vector: 13); // DPL 3 and absent
            CheckFault(name, instruction, access: 0xfa, vector: 13); // DPL 3 and present
            CheckFault(name, instruction, access: 0x1a, vector: 11); // DPL 0 and absent
        }
        CheckFault("NMI", [], access: 0x7a, vector: 13, external: true);

        static void CheckFault(string name, byte[] instruction, byte access, byte vector, bool external = false)
        {
            var board = new BoardMemory(2);
            var gdt = new byte[48];
            BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(16), 0x00cf_9b00_0000_ffff);
            BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(24), 0x00cf_9300_0000_ffff);
            BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(32), 0x00cf_0000_0000_ffff | ((ulong)access << 40));
            board.LoadRam(0x8000, gdt);
            board.LoadRam(0x8028, [0, 0, 0x20, 0, 0, 0x8c, 0x10, 0]); // Call gate to 20h.
            board.LoadRam(0x25000, [0x87, 1, 0, 0x60, 2, 0]); // IDTR at 26000h.
            board.LoadRam(0x26180, [0, 0, 0x20, 0, 0, 0x8e, 0x10, 0]);
            board.LoadRam(0x20000, [0, 0, 0x10, 0, 0x20, 0, 0, 0, 2, 0, 0, 0]);
            board.LoadRam(0x100000, [0x0f, 1, 0x1d, 0, 0x50, 2, 0, .. instruction]); // LIDT, then transfer.
            var cpu = new Processor(board);
            uint[] registers = [0, 0, 0, 0, 0x20000, 0, 0, 0];
            cpu.InitializeFlatProtectedMode(new DescriptorTable(0x8000, 47), 0x10, 0x18, 0x100000, registers);
            cpu.Step();

            if (external)
            {
                board.LoadRam(0x26010, [0, 0, 0x20, 0, 0, 0x8e, 0x10, 0]); // NMI gate to the faulty target.
                board.LoadRam(0x26068, [0, 1, 0x10, 0, 0, 0x8e, 0x10, 0]); // #GP handler.
                Require(cpu.DeliverNonMaskableInterrupt() && cpu.Eip == 0x100100 &&
                    board.ReadByte(0x1fff0) == 0x21 && board.ReadByte(0x1fff4) == 7,
                    "NMI delivery failure must save #GP with EXT set and the interrupted EIP.");
                return;
            }

            uint restart = cpu.Eip;
            try
            {
                cpu.ExecuteInstruction();
                throw new InvalidOperationException($"{name} should reject the target code segment.");
            }
            catch (CpuFault fault)
            {
                Require(fault.Vector == vector && fault.PushedErrorCode == 0x20,
                    $"{name} with access {access:X2} delivered vector {fault.Vector}, expected {vector} with selector 20h.");
                Require(cpu.Eip == restart && cpu.Cs.Selector == 0x10 && cpu.GeneralRegisters[4] == 0x20000,
                    $"{name} must preserve the instruction and stack on a descriptor fault.");
            }
        }
    }

    public static void PrivilegeStackLimitFaultUsesNewSelector()
    {
        byte[][] instructions = [[0x9a, 0, 0, 0, 0, 0x43, 0], [0xcd, 0x30]];
        foreach (byte[] instruction in instructions)
        {
            var board = new BoardMemory(2);
            var gdt = new byte[72];
            BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(16), 0x00cf_9b00_0000_ffff);
            BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(24), 0x00cf_9300_0000_ffff);
            BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(32), 0x00cf_fa00_0000_ffff);
            BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(40), 0x00cf_f200_0000_ffff);
            BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(48), 0x0000_8903_0000_0067); // TSS at 30000h.
            BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(56), 0x0040_9304_0000_00ff); // New stack at 40000h.
            board.LoadRam(0x8000, gdt);
            board.LoadRam(0x8040, [0, 1, 0x10, 0, 0, 0xec, 0x10, 0]); // DPL 3 call gate.
            board.LoadRam(0x30004, [8, 0, 0, 0, 0x38, 0]); // ESP0=8, SS0=38h.
            board.LoadRam(0x25000, [0x87, 1, 0, 0x60, 2, 0]); // IDTR at 26000h.
            board.LoadRam(0x26180, [0, 1, 0x10, 0, 0, 0xee, 0x10, 0]); // DPL 3 interrupt gate.
            board.LoadRam(0x20000, [0, 0, 0x11, 0, 0x23, 0, 0, 0, 2, 0, 0, 0, 0, 0x80, 2, 0, 0x2b, 0, 0, 0]);
            board.LoadRam(0x40000, [0x5a, 0, 0, 0, 0x5a]);
            board.LoadRam(0x100000,
            [
                0x0f, 1, 0x1d, 0, 0x50, 2, 0, // LIDT [25000h]
                0xb8, 0x30, 0, 0, 0,          // MOV EAX,30h
                0x0f, 0, 0xd8,                // LTR AX
                0xcf                           // IRETD to ring 3
            ]);
            board.LoadRam(0x110000, instruction);
            var cpu = new Processor(board);
            uint[] registers = [0, 0, 0, 0, 0x20000, 0, 0, 0];
            cpu.InitializeFlatProtectedMode(new DescriptorTable(0x8000, 71), 0x10, 0x18, 0x100000, registers);
            for (int step = 0; step < 4; step++)
                cpu.Step();

            try
            {
                cpu.ExecuteInstruction();
                throw new InvalidOperationException("The new stack cannot hold the transfer frame.");
            }
            catch (CpuFault fault)
            {
                Require(fault.Vector == 12 && fault.PushedErrorCode == 0x38,
                    $"The new stack limit must report #SS(38h), got vector {fault.Vector} and code {fault.PushedErrorCode:X}.");
                Require(cpu.Eip == 0x110000 && cpu.Cs.Selector == 0x23 && cpu.Ss.Selector == 0x2b &&
                    cpu.GeneralRegisters[4] == 0x28000 && board.ReadByte(0x40000) == 0x5a && board.ReadByte(0x40004) == 0x5a,
                    "The fault must preserve the caller and leave the new stack frame unwritten.");
            }
        }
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
            cpu.ExecuteInstruction();
            throw new InvalidOperationException("The next compare must stop at the segment limit.");
        }
        catch (CpuFault fault) when (fault.Vector == 13)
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
            cpu.ExecuteInstruction();
            throw new InvalidOperationException("LOCK XCHG with a register destination must fail.");
        }
        catch (CpuFault error) when (error.Vector == 6)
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
