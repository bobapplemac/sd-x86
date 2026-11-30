namespace Turtel.X86;

public sealed partial class Processor
{
    private void ExecutePortIo(byte opcode, int operandBytes, ref uint next)
    {
        ushort port = opcode < 0xec ? Fetch(ref next) : (ushort)ReadRegister(2, 2);
        int width = (opcode & 1) == 0 ? 1 : operandBytes;
        RequireIoPrivilege();

        if ((opcode & 2) == 0)
            WriteRegister(0, width, ports?.Read(port, width) ?? uint.MaxValue);
        else
            ports?.Write(port, width, ReadRegister(0, width));
    }
    private void RequireIoPrivilege()
    {
        if (CurrentPrivilegeLevel > ((EFlags >> 12) & 3))
            throw new NotSupportedException("I/O permission bitmap checks and fault delivery are not implemented.");
    }
}
