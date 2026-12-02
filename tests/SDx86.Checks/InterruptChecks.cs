using System.Buffers.Binary;
using SDx86.Machine;
using Turtel.x86;

internal static class InterruptChecks
{
    public static void RepeatedStoreDataBreakpointHasOneIterationDelay()
    {
        byte[] rom = new byte[65536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        byte[] program =
        [
            0xbc, 0, 0x80,                     // MOV SP,8000h
            0x66, 0xb8, 0, 3, 0, 0,           // MOV EAX,300h
            0x0f, 0x23, 0xc0,                  // MOV DR0,EAX
            0x66, 0xb8, 1, 4, 1, 0,           // MOV EAX,10401h
            0x0f, 0x23, 0xf8,                  // MOV DR7,EAX (one-byte write)
            0xbf, 0, 3,                        // MOV DI,300h
            0xb9, 3, 0,                        // MOV CX,3
            0xb0, 0xa7,                        // MOV AL,A7h
            0xf3, 0xaa                         // REP STOSB
        ];
        program.CopyTo(rom, 0);
        new byte[] { 0x0f, 0x21, 0xf0 }.CopyTo(rom, 0x100); // MOV EAX,DR6
        var board = new BoardMemory(2, rom);
        board.LoadRam(4, [0, 1, 0, 0xf0]);
        var cpu = new Processor(board);
        for (int step = 0; step < 9; step++)
            cpu.Step();

        uint stringEip = cpu.Eip;
        cpu.Step();
        Require(cpu.Eip == stringEip && cpu.GeneralRegisters[1] == 2 && board.ReadByte(0x300) == 0xa7,
            "The watched first store must complete before the P6 debug trap.");
        cpu.Step();
        Require(cpu.Eip == 0x100 && cpu.GeneralRegisters[1] == 1 && cpu.GeneralRegisters[7] == 0x302 &&
            board.ReadByte(0x301) == 0xa7 && board.ReadByte(0x302) == 0,
            "The handler must see two completed stores and one unexecuted iteration.");
        Require(board.ReadByte(0x7ffa) == (byte)stringEip, "The trap must save the repeating instruction's address.");
        cpu.Step();
        Require((cpu.GeneralRegisters[0] & 0xf) == 1, "The handler must see only DR6.B0 set.");
    }

    public static void PicInterruptWakesHaltedRealModeProcessor()
    {
        byte[] rom = new byte[65536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        byte[] program =
        [
            0xbc, 0, 0x80, // MOV SP,8000h
            0xb0, 0xfd,    // MOV AL,FDh
            0xe6, 0x21,    // OUT 21h,AL
            0xfb,           // STI
            0xf4,           // HLT
            0xbb, 0x42, 0x42
        ];
        program.CopyTo(rom, 0);
        byte[] handler = [0xb8, 0xcd, 0xab, 0xb0, 0x20, 0xe6, 0x20, 0xcf];
        handler.CopyTo(rom, 0x100);

        var board = new BoardMemory(2, rom);
        board.LoadRam(9 * 4, [0, 1, 0, 0xf0]); // IRQ1's reset vector points to F000:0100.
        var ports = new AtPortBus(board);
        var cpu = new Processor(board, ports);
        for (int step = 0; step < 4; step++)
            cpu.Step();
        ports.Pic.SetIrq(1, asserted: true);
        Require(ports.Pic.InterruptPending && !cpu.CanAcceptMaskableInterrupt, "IF must initially mask the PIC.");
        cpu.Step(); // STI
        Require(!cpu.CanAcceptMaskableInterrupt && !cpu.DeliverMaskableInterrupt(9),
            "STI must inhibit interrupts at the following instruction boundary.");
        cpu.Step(); // HLT
        Require(cpu.Halted && cpu.CanAcceptMaskableInterrupt, "HLT must retire before the interrupt is delivered.");
        Require(cpu.DeliverMaskableInterrupt(ports.Pic.Acknowledge()), "The CPU must accept the PIC vector.");
        ports.Pic.SetIrq(1, asserted: false);
        Require(!cpu.Halted && !cpu.CanAcceptMaskableInterrupt && cpu.Eip == 0x100,
            "Real-address entry must wake the CPU and clear IF.");
        Require(cpu.GeneralRegisters[4] == 0x7ffa && board.ReadByte(0x7ffa) == 9,
            "The interrupt frame must save the address immediately after HLT.");

        for (int step = 0; step < 4; step++)
            cpu.Step();
        Require(cpu.Eip == 9 && cpu.CanAcceptMaskableInterrupt && cpu.GeneralRegisters[4] == 0x8000,
            "IRET must restore IF, IP and SP.");
        cpu.Step();
        Require(cpu.GeneralRegisters[3] == 0x4242, "Execution must resume after the halt.");
        ports.Pic.WritePort(0x20, 0x0b);
        Require(ports.Pic.ReadPort(0x20) == 0, "The guest's EOI must clear the PIC ISR.");
    }

    public static void ProtectedInterruptAndTrapGateFrames()
    {
        var board = new BoardMemory(2);
        byte[] gdt = new byte[32];
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(16), 0x00cf_9b00_0000_ffff);
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(24), 0x00cf_9300_0000_ffff);
        board.LoadRam(0x8000, gdt);
        board.LoadRam(0x25000, [0xff, 0x03, 0, 0x60, 2, 0]); // IDTR at 26000h, limit 03FFh.
        board.LoadRam(0x26180, [0, 1, 0x10, 0, 0, 0x8e, 0x10, 0]); // 32-bit interrupt gate.
        board.LoadRam(0x26188, [0, 1, 0x10, 0, 0, 0x8f, 0x10, 0]); // 32-bit trap gate.
        board.LoadRam(0x10_0000, [0x0f, 1, 0x1d, 0, 0x50, 2, 0, 0xfb, 0x90, 0xcd, 0x30, 0xcd, 0x31]);
        board.LoadRam(0x10_0100, [0xcf]); // IRETD uses the current code segment operand size.
        var cpu = new Processor(board);
        uint[] registers = [0, 0, 0, 0, 0x20000, 0, 0, 0];
        cpu.InitializeFlatProtectedMode(new DescriptorTable(0x8000, 31), 0x10, 0x18, 0x10_0000, registers);
        for (int step = 0; step < 4; step++)
            cpu.Step();

        Require(cpu.Eip == 0x10_0100 && !cpu.CanAcceptMaskableInterrupt, "Interrupt gates must clear IF.");
        Require(cpu.GeneralRegisters[4] == 0x1fff4, "A same-level 32-bit gate must push three doublewords.");
        cpu.Step();
        Require(cpu.Eip == 0x10_000b && cpu.CanAcceptMaskableInterrupt, "IRETD must restore the first return address and IF.");
        cpu.Step();
        Require(cpu.Eip == 0x10_0100 && cpu.CanAcceptMaskableInterrupt, "Trap gates must preserve IF.");
        cpu.Step();
        Require(cpu.Eip == 0x10_000d && cpu.GeneralRegisters[4] == 0x20000, "The second IRETD must restore EIP and ESP.");
    }

    public static void DoubleFaultFrameAndShutdownReset()
    {
        const uint code = 0x100000;
        const uint stack = 0x20000;
        var machine = new AtMachine(2);
        BoardMemory board = machine.Memory;
        Processor cpu = machine.Processor;
        byte[] gdt = new byte[32];
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(16), 0x00cf_9b00_0000_ffff);
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(24), 0x00cf_9300_0000_ffff);
        board.LoadRam(0x8000, gdt);
        board.LoadRam(0x25000, [0x6f, 0, 0, 0x60, 2, 0]); // IDT through vector 13.
        board.LoadRam(code,
        [
            0x0f, 1, 0x1d, 0, 0x50, 2, 0, // LIDT [25000h]
            0x0f, 0x0b                    // UD2
        ]);
        board.LoadRam(0x26040, [0, 1, 0x10, 0, 0, 0x8e, 0x10, 0]); // Vector 8.
        board.LoadRam(code + 0x100, [0x0f, 0x0b]);
        uint[] registers = [0, 0, 0, 0, stack, 0, 0, 0];
        cpu.InitializeFlatProtectedMode(new DescriptorTable(0x8000, 31), 0x10, 0x18, code, registers);

        machine.Advance(); // LIDT
        machine.Advance(); // #UD, then #GP during #UD and #GP delivery.
        Require(cpu.Eip == code + 0x100 && cpu.GeneralRegisters[4] == stack - 16,
            "The two contributory failures must dispatch through the double-fault gate.");
        for (uint index = 0; index < 4; index++)
            Require(board.ReadByte(stack - 16 + index) == 0, "The double-fault error code must be zero.");

        board.LoadRam(0x26040, new byte[8]); // A failure delivering the next #DF shuts down the CPU.
        machine.Advance();
        Require(cpu.Shutdown && !cpu.CanAcceptMaskableInterrupt, "A failure during #DF delivery must shut down the core.");
        machine.Advance();
        Require(!cpu.Shutdown && cpu.InstructionLinearAddress == 0xfffffff0 && machine.Tick == 0 && cpu.TimeStampCounter == 1,
            "The AT board must reset a shut-down core on its next boundary.");
        Require(board.ReadByte(code) == 0x0f, "This board reset must preserve RAM.");
    }

    public static void GeneralDetectFaultRestartsDebugRegisterAccess()
    {
        byte[] rom = new byte[65536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        byte[] program =
        [
            0xbc, 0, 0x90,                // MOV SP,9000h
            0x66, 0xb8, 0, 0x20, 0, 0,    // MOV EAX,2000h
            0x0f, 0x23, 0xf8,             // MOV DR7,EAX
            0x0f, 0x21, 0xc0              // MOV EAX,DR0
        ];
        program.CopyTo(rom, 0);
        new byte[] { 0x0f, 0x21, 0xf1, 0xcf }.CopyTo(rom, 0x100); // MOV ECX,DR6; IRET.
        var board = new BoardMemory(2, rom);
        board.LoadRam(4, [0, 1, 0, 0xf0]);
        var cpu = new Processor(board);
        for (int i = 0; i < 5; i++)
            cpu.Step();
        Require(cpu.Eip == 0x100 && cpu.GeneralRegisters[0] == 0x2000 && board.ReadByte(0x8ffa) == 12,
            "DR7.GD must raise #DB before the debug register access commits.");
        cpu.Step();
        Require(cpu.GeneralRegisters[1] == 0xffff2ff0, "DR6.BD must identify the general-detect fault.");
        cpu.Step();
        cpu.Step();
        Require(cpu.Eip == 15 && cpu.GeneralRegisters[0] == 0 && cpu.GeneralRegisters[4] == 0x9000,
            "Vector delivery clears GD so the original debug register read can restart.");
    }

    public static void NmiMaskAndInterruptShadow()
    {
        byte[] rom = new byte[65_536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        byte[] program =
        [
            0xbc, 0, 0x90, // MOV SP,9000h
            0xfa, 0xf4,    // CLI; HLT
            0x8e, 0xd3,    // MOV SS,BX (BX is initially zero)
            0xbb, 0x34, 0x12,
            0xf4
        ];
        program.CopyTo(rom, 0);
        new byte[] { 0x40, 0xcf }.CopyTo(rom, 0x100); // INC AX; IRET.
        var machine = new AtMachine(2, rom);
        machine.Memory.LoadRam(8, [0, 1, 0, 0xf0]);
        Processor cpu = machine.Processor;
        for (int step = 0; step < 4; step++)
            machine.Advance();

        machine.Ports.Write(0x70, 1, 0x80);
        machine.RequestNmi();
        Require(!machine.Advance() && cpu.Halted, "The RTC NMI mask must hold a pending request.");
        machine.Ports.Write(0x70, 1, 0);
        machine.Advance();
        Require(!cpu.Halted && cpu.Eip == 0x100 && !cpu.CanAcceptMaskableInterrupt,
            "NMI must wake the processor independently of IF.");

        machine.RequestNmi();
        machine.Advance();
        Require(cpu.Eip == 0x101 && cpu.GeneralRegisters[0] == 1, "NMI delivery must be blocked during the handler.");
        machine.Advance(); // IRET
        machine.Advance();
        Require(cpu.Eip == 0x100, "IRET must release the queued second NMI.");
        machine.Advance();
        machine.Advance();

        machine.Advance(); // MOV SS
        machine.RequestNmi();
        machine.Advance(); // MOV BX,1234h
        Require(cpu.Eip == 10 && cpu.GeneralRegisters[3] == 0x1234,
            "The stack-segment shadow must let the following instruction complete before accepting NMI.");
        machine.Advance();
        Require(cpu.Eip == 0x100, "NMI must be eligible after the stack-segment shadow.");
    }

    public static void ByteAndWidePortIo()
    {
        byte[] image = new byte[65536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(image, 0xfff0);
        byte[] program =
        [
            0x66, 0xb8, 0x78, 0x56, 0x34, 0x12, // MOV EAX,12345678h
            0xe4, 0x92,                         // IN AL,92h
            0xba, 0xc0, 0x03,                   // MOV DX,03C0h
            0xef,                               // OUT DX,AX
            0x66, 0xed                         // IN EAX,DX
        ];
        program.CopyTo(image, 0);
        var board = new BoardMemory(2, image);
        var ports = new ProbePorts();
        var cpu = new Processor(board, ports);
        for (int step = 0; step < 6; step++)
            cpu.Step();
        Require(ports.Accesses.SequenceEqual(new[]
        {
            (Port: (ushort)0x92, Width: 1, Written: (uint?)null),
            (Port: (ushort)0x3c0, Width: 2, Written: (uint?)0x56fe),
            (Port: (ushort)0x3c0, Width: 4, Written: (uint?)null)
        }), "The CPU must use the encoded port, direction and operand width.");
        Require(cpu.GeneralRegisters[0] == 0x7654_3210, "A dword IN must replace EAX.");

        var at = new AtPortBus(board);
        at.Write(0x92, 1, 1);
        Require(!board.A20Enabled && at.Read(0x92, 1) == 0, "Fast A20 must follow bit 1 of port 92h.");
        Require(at.ConsumeResetRequest() && !at.ConsumeResetRequest(), "Fast reset must latch one request.");
        at.Write(0x92, 2, 3);
        Require(!at.ConsumeResetRequest() && !board.A20Enabled, "Wide writes must not address byte-only AT glue.");
    }

    private sealed class ProbePorts : IPortBus
    {
        public List<(ushort Port, int Width, uint? Written)> Accesses { get; } = [];

        public uint Read(ushort port, int bytes)
        {
            Accesses.Add((port, bytes, null));
            return bytes == 1 ? 0xfeu : 0x7654_3210u;
        }

        public void Write(ushort port, int bytes, uint value) => Accesses.Add((port, bytes, value));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
