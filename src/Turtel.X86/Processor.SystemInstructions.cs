namespace Turtel.X86;

public sealed partial class Processor
{
    private void ExecuteTwoByteOpcode(int operandBytes, bool address32, Segment segmentOverride, RepeatPrefix repeat, ref uint next)
    {
        byte opcode = Fetch(ref next);
        // Later processors reuse these encodings for TZCNT and LZCNT.
        if (repeat == RepeatPrefix.Equal && opcode is not (0x1e or 0xbc or 0xbd))
            throw new NotSupportedException($"F3 prefix on opcode 0F {opcode:X2} is not implemented.");
        if (lockPrefix && opcode is not (0xab or 0xb0 or 0xb1 or 0xb3 or 0xba or 0xbb or 0xc0 or 0xc1 or 0xc7))
            throw new CpuFault(6, null, "Invalid LOCK opcode.");
        switch (opcode)
        {
            case 0x00:
                ExecuteTaskRegisterInstruction(operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x01:
                byte modRm = Fetch(ref next);
                int operation = (modRm >> 3) & 7;
                Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
                if (!operand.IsRegister && operation is 2 or 3)
                {
                    RequireRingZero();
                    uint address = ResolveOperandAddress(operand, 6, write: false);
                    ushort limit = (ushort)ReadData(address, 2);
                    uint tableBase = ReadData(unchecked(address + 2), 4);
                    if (operandBytes == 2)
                        tableBase &= 0x00ff_ffff;
                    if (operation == 2)
                        Gdtr = new DescriptorTable(tableBase, limit);
                    else
                        Idtr = new DescriptorTable(tableBase, limit);
                    break;
                }

                if (!operand.IsRegister && operation == 7) // INVLPG
                {
                    RequireRingZero();
                    ResolveOperandAddress(operand, 1, write: false);
                    // No translation cache is kept by Turtel.
                    break;
                }

                throw new NotSupportedException($"0F 01 /{operation} at {Cs.Selector:X4}:{Eip:X8} is not implemented.");
            case 0x02 or 0x03: // LAR / LSL
                ReadDescriptorAttribute(limit: opcode == 0x03, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x06: // CLTS
                RequireRingZero();
                Cr0 &= ~TaskSwitched;
                break;
            case 0x08 or 0x09: // INVD / WBINVD
                RequireRingZero();
                // All writes are already visible to the physical bus.
                break;
            case 0x0b: // UD2
                throw new CpuFault(6, null, "UD2.");
            case 0x1e when repeat == RepeatPrefix.Equal: // ENDBR32 on a processor without CET.
                if (Fetch(ref next) != 0xfb)
                    throw new NotSupportedException("This F3 0F 1E encoding is not implemented.");
                break;
            case 0x1f: // Multi-byte NOP decodes the address without accessing memory.
                byte nopModRm = Fetch(ref next);
                if ((nopModRm & 0x38) != 0)
                    throw new CpuFault(6, null, "Invalid multi-byte NOP encoding.");
                DecodeOperand(nopModRm, address32, segmentOverride, ref next);
                break;
            case 0x20 or 0x22: // MOV to/from control registers
                MoveControlRegister(opcode, ref next);
                break;
            case 0x21 or 0x23: // MOV to/from debug registers
                MoveDebugRegister(opcode, ref next);
                break;
            case 0x30 or 0x32: // WRMSR / RDMSR
                AccessModelSpecificRegister(write: opcode == 0x30);
                break;
            case 0x31: // RDTSC
                ReadTimeStampCounter();
                break;
            case >= 0x40 and <= 0x4f: // CMOVcc
                byte cmovModRm = Fetch(ref next);
                Operand cmovSource = DecodeOperand(cmovModRm, address32, segmentOverride, ref next);
                uint conditional = ReadOperand(cmovSource, operandBytes);
                if (BranchCondition(opcode & 15))
                    WriteRegister((cmovModRm >> 3) & 7, operandBytes, conditional);
                break;
            case >= 0x80 and <= 0x8f:
                ConditionalJump(opcode & 15, operandBytes, operandBytes, ref next);
                break;
            case >= 0x90 and <= 0x9f: // SETcc
                Operand setTarget = DecodeOperand(Fetch(ref next), address32, segmentOverride, ref next);
                WriteOperand(setTarget, 1, BranchCondition(opcode & 15) ? 1u : 0);
                break;
            case 0xa0 or 0xa8: // PUSH FS/GS
                Push(GetSegment(opcode == 0xa0 ? Segment.Fs : Segment.Gs).Selector, operandBytes);
                break;
            case 0xa1 or 0xa9: // POP FS/GS
                PopSegment(opcode == 0xa1 ? Segment.Fs : Segment.Gs, operandBytes);
                break;
            case 0xa2: // CPUID
                IdentifyProcessor();
                break;
            case 0xa4 or 0xa5 or 0xac or 0xad: // SHLD, SHRD
                ExecuteDoubleShift(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xa3 or 0xab or 0xb3 or 0xba or 0xbb: // BT, BTS, BTR, BTC
                ExecuteBitOperation(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xbc or 0xbd: // BSF, BSR
                ExecuteBitScan(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xaf: // IMUL r, r/m
                ExecuteSignedMultiply(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xb2 or 0xb4 or 0xb5: // LSS / LFS / LGS
                Segment pointerSegment = opcode switch
                {
                    0xb2 => Segment.Ss,
                    0xb4 => Segment.Fs,
                    _ => Segment.Gs
                };
                LoadFarPointer(pointerSegment, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xb0 or 0xb1:
                CompareExchange(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xc0 or 0xc1:
                ExchangeAdd(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xc7:
                CompareExchange8(address32, segmentOverride, ref next);
                break;
            case 0xb6 or 0xb7 or 0xbe or 0xbf: // MOVZX, MOVSX
                byte moveModRm = Fetch(ref next);
                int sourceBytes = (opcode & 1) == 0 ? 1 : 2;
                if (sourceBytes == operandBytes)
                    throw new NotSupportedException("An extending move with equal operand widths is not implemented.");

                Operand moveSource = DecodeOperand(moveModRm, address32, segmentOverride, ref next);
                uint value = ReadOperand(moveSource, sourceBytes);
                if ((opcode & 8) != 0)
                    value = unchecked((uint)SignExtend(value, sourceBytes));
                WriteRegister((moveModRm >> 3) & 7, operandBytes, value);
                break;
            case >= 0xc8 and <= 0xcf: // BSWAP r32
                int swapped = opcode & 7;
                if (operandBytes == 2)
                    WriteRegister(swapped, 2, 0); // The 16-bit result is undefined.
                else
                    registers[swapped] = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(registers[swapped]);
                break;
            default:
                throw new NotSupportedException($"Opcode 0F {opcode:X2} at {Cs.Selector:X4}:{Eip:X8} is not implemented.");
        }
    }

    private void MoveFromSegment(int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Segment source = ((modRm >> 3) & 7) switch
        {
            0 => Segment.Es,
            1 => Segment.Cs,
            2 => Segment.Ss,
            3 => Segment.Ds,
            4 => Segment.Fs,
            5 => Segment.Gs,
            _ => throw new NotSupportedException("Delivery of an invalid segment-register encoding fault is not implemented.")
        };
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next);
        WriteOperand(destination, destination.IsRegister ? operandBytes : 2, GetSegment(source).Selector);
    }

    private void MoveToSegment(bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Segment destination = ((modRm >> 3) & 7) switch
        {
            0 => Segment.Es,
            2 => Segment.Ss,
            3 => Segment.Ds,
            4 => Segment.Fs,
            5 => Segment.Gs,
            _ => throw new NotSupportedException("Delivery of an invalid segment-register encoding fault is not implemented.")
        };
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        ushort selector = (ushort)ReadOperand(operand, 2);
        SetDataSegment(destination, PrepareDataSegment(destination, selector));
    }

    private int CurrentPrivilegeLevel =>
        InVirtual8086Mode ? 3 : (Cr0 & ProtectionEnable) == 0 ? 0 : Cs.Selector & 3;

    private void RequireRingZero()
    {
        if (CurrentPrivilegeLevel != 0)
            throw new CpuFault(13, 0, "The instruction requires ring zero.");
    }

    private SegmentState LoadProtectedDataSegment(Segment destination, ushort selector, int privilege,
        byte invalidVector = 13, bool external = false)
    {
        bool stack = destination == Segment.Ss;
        if (!stack && (selector & ~3) == 0)
            return new SegmentState(selector, 0, 0, 0);

        uint error = SelectorErrorCode(selector, external);
        if (!TryFindSegmentDescriptor(selector, globalOnly: false, out uint address))
            throw new CpuFault(invalidVector, error, "The data selector is invalid.");
        SegmentState segment = DecodeDescriptor(selector, ReadDescriptorValue(address));
        if ((segment.Attributes & 0x10) == 0)
            throw new CpuFault(invalidVector, error, "The data selector names a system descriptor.");

        int requestedPrivilege = selector & 3;
        int descriptorPrivilege = (segment.Attributes >> 5) & 3;
        bool code = (segment.Attributes & 8) != 0;
        bool writableOrReadable = (segment.Attributes & 2) != 0;
        bool conformingCode = code && (segment.Attributes & 4) != 0;
        if (destination == Segment.Ss)
        {
            if (code || !writableOrReadable || requestedPrivilege != privilege ||
                descriptorPrivilege != privilege)
                throw new CpuFault(invalidVector, error, "The stack segment's type or privilege is invalid.");
        }
        else if ((code && !writableOrReadable) ||
            (!conformingCode && Math.Max(privilege, requestedPrivilege) > descriptorPrivilege))
        {
            throw new CpuFault(invalidVector, error, "The data segment's type or privilege is invalid.");
        }
        if ((segment.Attributes & 0x80) == 0)
            throw new CpuFault(stack ? (byte)12 : (byte)11, error, "The segment is not present.");
        return MarkDescriptorAccessed(segment, address);
    }

    private SegmentState LoadProtectedCodeSegment(SegmentState segment, uint address, uint offset)
    {
        ushort selector = segment.Selector;
        uint error = SelectorErrorCode(selector, external: false);
        if ((segment.Attributes & 0x18) != 0x18)
            throw new CpuFault(13, error, "The far transfer does not name a code segment.");

        int descriptorPrivilege = (segment.Attributes >> 5) & 3;
        bool conforming = (segment.Attributes & 4) != 0;
        int privilege = CurrentPrivilegeLevel;
        if (conforming ? descriptorPrivilege > privilege : descriptorPrivilege != privilege || (selector & 3) > privilege)
            throw new CpuFault(13, error, "The far transfer's privilege is invalid.");
        if ((segment.Attributes & 0x80) == 0)
            throw new CpuFault(11, error, "The far transfer's code segment is not present.");
        RequireSegmentRange(segment.Limit, offset, 1);
        return MarkDescriptorAccessed(segment, address) with { Selector = (ushort)((selector & ~3) | privilege) };
    }

    private SegmentState ReadSegmentDescriptor(ushort selector, out uint address, bool globalOnly = false)
    {
        if (!TryFindSegmentDescriptor(selector, globalOnly, out address))
            throw new NotSupportedException("Delivery of a segment selector reference fault is not implemented.");

        return DecodeDescriptor(selector, ReadDescriptorValue(address));
    }

    private ulong ReadDescriptorValue(uint address) =>
        ReadLinearValue(address, 8, supervisor: true);

    private bool TryFindSegmentDescriptor(ushort selector, bool globalOnly, out uint address)
    {
        address = 0;
        uint offset = (uint)selector & 0xfff8;
        bool local = (selector & 4) != 0;
        uint tableBase;
        uint tableLimit;
        if (local)
        {
            if (globalOnly || (Ldtr.Selector & ~3) == 0 || (Ldtr.Attributes & 0x9f) != 0x82)
                return false;
            tableBase = Ldtr.Base;
            tableLimit = Ldtr.Limit;
        }
        else
        {
            if (offset == 0)
                return false;
            tableBase = Gdtr.Base;
            tableLimit = Gdtr.Limit;
        }

        if (offset + 7 > tableLimit)
            return false;
        address = unchecked(tableBase + offset);
        return true;
    }

    private SegmentState MarkDescriptorAccessed(SegmentState segment, uint address)
    {
        if ((segment.Attributes & 1) == 0)
            WriteLinear(unchecked(address + 5), 1, (byte)(segment.Attributes | 1), supervisor: true);
        return segment with { Attributes = (ushort)(segment.Attributes | 1) };
    }
}
