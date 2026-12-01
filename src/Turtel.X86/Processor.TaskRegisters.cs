namespace Turtel.X86;

public sealed partial class Processor
{
    public SegmentState Ldtr { get; private set; }
    public SegmentState TaskRegister { get; private set; }

    private void ResetTaskRegisters()
    {
        Ldtr = new SegmentState(0, 0, 0xffff, 0x82);
        TaskRegister = new SegmentState(0, 0, 0xffff, 0x8b);
        taskSwitched = taskDebugTrap = false;
    }

    private void ExecuteTaskRegisterInstruction(int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        if ((Cr0 & ProtectionEnable) == 0 || (EFlags & Virtual8086) != 0)
            throw new CpuFault(6, null, "Descriptor verification and task-register instructions require protected mode.");

        byte modRm = Fetch(ref next);
        int operation = (modRm >> 3) & 7;
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        switch (operation)
        {
            case 0 or 1: // SLDT / STR
                ushort current = operation == 0 ? Ldtr.Selector : TaskRegister.Selector;
                WriteOperand(operand, operand.IsRegister ? operandBytes : 2, current);
                break;
            case 2: // LLDT
                RequireRingZero();
                LoadLdt((ushort)ReadOperand(operand, 2));
                break;
            case 3: // LTR
                RequireRingZero();
                LoadTaskRegister((ushort)ReadOperand(operand, 2));
                break;
            case 4 or 5: // VERR / VERW
                VerifySegment((ushort)ReadOperand(operand, 2), writing: operation == 5);
                break;
            default:
                throw new NotSupportedException($"0F 00 /{operation} at {Cs.Selector:X4}:{Eip:X8} is not implemented.");
        }
    }

    private void LoadLdt(ushort selector)
    {
        if ((selector & ~3) == 0)
        {
            Ldtr = new SegmentState(selector, 0, 0, 0);
            return;
        }

        SegmentState segment = ReadSegmentDescriptor(selector, out _, globalOnly: true);
        if ((segment.Attributes & 0x9f) != 0x82)
            throw new NotSupportedException("Delivery of an LDT descriptor fault is not implemented.");
        Ldtr = segment;
    }

    private void LoadTaskRegister(ushort selector)
    {
        SegmentState segment = ReadSegmentDescriptor(selector, out uint address, globalOnly: true);
        if ((segment.Attributes & 0x9f) is not (0x81 or 0x89))
            throw new NotSupportedException("Delivery of a task-state descriptor fault is not implemented.");

        ushort busy = (ushort)(segment.Attributes | 2);
        WriteLinear(unchecked(address + 5), 1, (byte)busy, supervisor: true);
        TaskRegister = segment with { Attributes = busy };
    }
}
