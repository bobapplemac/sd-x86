using SDX86.Core;
using Turtel.X86;

internal static class SystemChecks
{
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
