using SDx86.Machine;
using Turtel.x86;

internal static class SystemChecks
{
    public static void InvalidAndUnavailableOpcodes()
    {
        (byte[] Instruction, byte Vector, uint? ErrorCode)[] cases =
        [
            ([0x0f, 0x33], 13, 0),             // RDPMC on a profile with no counters
            ([0xf0, 0x0f, 0x33], 6, null),     // The invalid prefix takes precedence
            ([0x0f, 0x24, 0xc0], 6, null),     // 386/486 test-register move
            ([0x0f, 0x05], 6, null),           // SYSCALL extension
            ([0x0f, 0x10, 0xc0], 6, null),     // SIMD extension
            ([0xf3, 0x0f, 0xb8, 0xc0], 6, null), // POPCNT extension
            ([0x0f, 0x0b], 6, null),           // UD2
            ([0xf0, 0xf3, 0x90], 6, null),     // Unsupported LOCK combination
        ];
        var rom = new byte[65536];
        new byte[] { 0xea, 0, 8, 0, 0 }.CopyTo(rom, 0xfff0);
        var board = new BoardMemory(2, rom);
        var cpu = new Processor(board);
        foreach ((byte[] instruction, byte vector, uint? errorCode) in cases)
        {
            board.LoadRam(0x800, instruction);
            cpu.Reset();
            cpu.Step();
            try
            {
                cpu.ExecuteInstruction();
                throw new InvalidOperationException($"{Convert.ToHexString(instruction)} completed without fault.");
            }
            catch (CpuFault fault) when (fault.Vector == vector && fault.PushedErrorCode == errorCode)
            {
                if (cpu.Eip != 0x800 || cpu.EFlags != 2 || cpu.GeneralRegisters[0] != 0 ||
                    cpu.GeneralRegisters[2] != 0x610)
                    throw new InvalidOperationException($"{Convert.ToHexString(instruction)} modified architectural state.");
            }
        }

        // Decode the AMD-prefetch opcode in the reserved NOP space. The 32-bit
        // effective offset exceeds the real-mode data segment limit.
        board.LoadRam(0x800, [0x67, 0x0f, 0x0d, 0x05, 0, 0, 0, 0x80]);
        cpu.Reset();
        cpu.Step();
        cpu.ExecuteInstruction();
        if (cpu.Eip != 0x808 || cpu.EFlags != 2)
            throw new InvalidOperationException("The reserved NOP must consume its address without accessing it.");
    }

    public static void TimestampMsrRoundTripAndReservedIndex()
    {
        byte[] rom = new byte[65536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        byte[] program =
        [
            0x66, 0xb9, 0x10, 0, 0, 0,      // MOV ECX,10h
            0x66, 0xb8, 0x78, 0x56, 0x34, 0x12,
            0x66, 0xba, 0xef, 0xcd, 0xab, 0x90,
            0x0f, 0x30,                      // WRMSR
            0x66, 0x31, 0xc0,                // XOR EAX,EAX
            0x66, 0x31, 0xd2,                // XOR EDX,EDX
            0x0f, 0x32,                      // RDMSR
            0x66, 0xb9, 0xff, 0xff, 0xff, 0xff,
            0x0f, 0x32                       // RDMSR with an unavailable index
        ];
        program.CopyTo(rom, 0);
        var cpu = new Processor(new BoardMemory(2, rom));
        for (int i = 0; i < 9; i++)
            cpu.Step();

        if (cpu.TimeStampCounter != 0x90ab_cdef_1234_5678 ||
            cpu.GeneralRegisters[0] != 0x1234_5678 || cpu.GeneralRegisters[2] != 0x90ab_cdef)
            throw new InvalidOperationException("The defined TSC MSR must round-trip EDX:EAX.");

        uint address = cpu.Eip;
        try
        {
            cpu.ExecuteInstruction();
            throw new InvalidOperationException("An unavailable MSR index must fault.");
        }
        catch (CpuFault fault) when (fault.Vector == 13 && fault.PushedErrorCode == 0)
        {
            if (cpu.Eip != address || cpu.GeneralRegisters[0] != 0x1234_5678 ||
                cpu.GeneralRegisters[2] != 0x90ab_cdef)
                throw new InvalidOperationException("Faulting MSR reads must preserve the instruction pointer and result registers.");
        }
    }
}
