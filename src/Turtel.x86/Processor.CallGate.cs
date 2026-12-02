namespace Turtel.x86;

public sealed partial class Processor
{
    private uint TransferThroughCallGate(bool call, SegmentState gate, ulong descriptor, uint returnAddress)
    {
        int oldPrivilege = CurrentPrivilegeLevel;
        uint gateError = SelectorErrorCode(gate.Selector, external: false);
        int gatePrivilege = (gate.Attributes >> 5) & 3;
        if (Math.Max(oldPrivilege, gate.Selector & 3) > gatePrivilege)
            throw new CpuFault(13, gateError, "The call gate cannot be used at this privilege.");
        if ((gate.Attributes & 0x80) == 0)
            throw new CpuFault(11, gateError, "The call gate is not present.");

        int width = (gate.Attributes & 8) == 0 ? 2 : 4;
        ushort selector = (ushort)(descriptor >> 16);
        uint offset = (ushort)descriptor;
        if (width == 4)
            offset |= (uint)(descriptor >> 32) & 0xffff_0000;
        SegmentState code = ReadTransferCode(selector, out uint descriptorAddress);
        int codePrivilege = (code.Attributes >> 5) & 3;
        bool conforming = (code.Attributes & 4) != 0;
        if (codePrivilege > oldPrivilege || (!call && !conforming && codePrivilege != oldPrivilege))
            throw new CpuFault(13, SelectorErrorCode(selector, external: false), "The call gate target's privilege is invalid.");
        RequireTransferCodePresent(code);
        RequireSegmentRange(code.Limit, offset, 1);

        int newPrivilege = conforming ? oldPrivilege : codePrivilege;
        code = MarkDescriptorAccessed(code, descriptorAddress) with { Selector = (ushort)((selector & ~3) | newPrivilege) };
        if (call && newPrivilege < oldPrivilege)
        {
            (SegmentState stack, uint pointer) = ReadInterruptStack(newPrivilege, external: false);
            int parameters = (int)(descriptor >> 32) & 31;
            Span<uint> frame = stackalloc uint[parameters + 4];
            frame[0] = Ss.Selector;
            frame[1] = registers[EspRegister];
            for (int i = 0; i < parameters; i++)
                frame[2 + i] = ReadStack(width, (uint)((parameters - 1 - i) * width));
            frame[^2] = Cs.Selector;
            frame[^1] = returnAddress;
            registers[EspRegister] = PushInterruptFrame(stack, pointer, width, supervisor: true, frame, observeData: true,
                stackLimitError: SelectorErrorCode(stack.Selector, external: false));
            Ss = stack;
        }
        else if (call)
        {
            registers[EspRegister] = PushInterruptFrame(Ss, registers[EspRegister], width,
                supervisor: false, [Cs.Selector, returnAddress], observeData: true);
        }
        Cs = code;
        return offset;
    }

    private uint ReturnFar(int width, uint parameterBytes)
    {
        uint offset = ReadStack(width);
        ushort selector = (ushort)ReadStack(width, (uint)width);
        uint stackBytes = (uint)(2 * width) + parameterBytes;
        if ((Cr0 & ProtectionEnable) == 0 || InVirtual8086Mode)
        {
            RequireSegmentRange(0xffff, offset, 1);
            AdvanceStack(stackBytes);
            Cs = InVirtual8086Mode ? Virtual8086Segment(selector)
                : new SegmentState(selector, (uint)selector << 4, 0xffff, 0x9b);
            return offset;
        }

        int oldPrivilege = CurrentPrivilegeLevel;
        SegmentState code = PrepareReturnCode(selector, offset, oldPrivilege, out uint descriptorAddress);
        int newPrivilege = selector & 3;
        if (newPrivilege > oldPrivilege)
        {
            uint pointer = ReadStack(width, stackBytes);
            ushort stackSelector = (ushort)ReadStack(width, stackBytes + (uint)width);
            SegmentState stack = LoadProtectedDataSegment(Segment.Ss, stackSelector, newPrivilege);
            Cs = MarkDescriptorAccessed(code, descriptorAddress);
            RestoreOuterStack(stack, pointer, newPrivilege);
            AdvanceStack(parameterBytes);
        }
        else
        {
            Cs = MarkDescriptorAccessed(code, descriptorAddress);
            AdvanceStack(stackBytes);
        }
        return offset;
    }

    private SegmentState PrepareReturnCode(ushort selector, uint offset, int oldPrivilege, out uint descriptorAddress)
    {
        SegmentState code = ReadTransferCode(selector, out descriptorAddress);
        int newPrivilege = selector & 3;
        int descriptorPrivilege = (code.Attributes >> 5) & 3;
        bool conforming = (code.Attributes & 4) != 0;
        if (newPrivilege < oldPrivilege || (conforming ? descriptorPrivilege > newPrivilege : descriptorPrivilege != newPrivilege))
            throw new CpuFault(13, SelectorErrorCode(selector, external: false), "The return code segment's privilege is invalid.");
        RequireTransferCodePresent(code);
        RequireSegmentRange(code.Limit, offset, 1);
        return code;
    }

    private void RestoreOuterStack(SegmentState stack, uint pointer, int privilege)
    {
        Ss = stack;
        registers[EspRegister] = pointer;
        Es = InvalidateOuterSegment(Es, privilege);
        Ds = InvalidateOuterSegment(Ds, privilege);
        Fs = InvalidateOuterSegment(Fs, privilege);
        Gs = InvalidateOuterSegment(Gs, privilege);
    }
}
