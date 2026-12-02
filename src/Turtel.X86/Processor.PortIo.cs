namespace Turtel.X86;

public sealed partial class Processor
{
    private void ExecutePortIo(byte opcode, int operandBytes, ref uint next)
    {
        ushort port = opcode < 0xec ? Fetch(ref next) : (ushort)ReadRegister(EdxRegister, 2);
        int width = (opcode & 1) == 0 ? 1 : operandBytes;
        RequireIoPrivilege(port, width);

        if ((opcode & 2) == 0)
            WriteRegister(EaxRegister, width, ReadPort(port, width));
        else
            WritePort(port, width, ReadRegister(EaxRegister, width));
    }

    private uint ReadPort(ushort port, int bytes)
    {
        uint value = ports?.Read(port, bytes) ?? uint.MaxValue;
        if (debugAccessEnabled)
            CheckAccessBreakpoints(port, bytes, write: false, io: true);
        return value;
    }

    private void WritePort(ushort port, int bytes, uint value)
    {
        ports?.Write(port, bytes, value);
        if (debugAccessEnabled)
            CheckAccessBreakpoints(port, bytes, write: true, io: true);
    }

    private void RequireIoPrivilege(ushort port, int bytes)
    {
        if ((EFlags & Virtual8086) == 0 && CurrentPrivilegeLevel <= ((EFlags >> 12) & 3))
            return;

        // The 32-bit TSS has a word at 66h containing the bitmap's byte offset.
        if ((TaskRegister.Selector & ~3) == 0 || (TaskRegister.Attributes & 0x9f) != 0x8b ||
            TaskRegister.Limit < 0x67)
            throw new CpuFault(13, 0, "The current task has no I/O permission bitmap.");

        uint map = ReadLinear(unchecked(TaskRegister.Base + 0x66), 2, supervisor: true);
        uint offset = map + (uint)(port >> 3);
        // Permission lookup reads two bytes even when the requested bits fit in the first.
        if (offset + 1 > TaskRegister.Limit)
            throw new CpuFault(13, 0, "The I/O permission lookup exceeds the TSS limit.");

        uint bitmap = ReadLinear(unchecked(TaskRegister.Base + offset), 2, supervisor: true);
        uint mask = ((1u << bytes) - 1) << (port & 7);
        if ((bitmap & mask) != 0)
            throw new CpuFault(13, 0, "The I/O permission bitmap denies the requested port.");
    }
}
