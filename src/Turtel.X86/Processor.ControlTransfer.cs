namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint InterruptEnable = 1 << 9;
    private const uint Direction = 1 << 10;
    private const uint Resume = 1 << 16;
    private const uint Virtual8086 = 1 << 17;

    private uint StackOffset => (Ss.Attributes & 0x4000) != 0 ? registers[4] : (ushort)registers[4];

    private void Push(uint value, int bytes)
    {
        uint offset = unchecked(StackOffset - (uint)bytes);
        if ((Ss.Attributes & 0x4000) == 0)
            offset = (ushort)offset;
        uint linear = ResolveSegmentAddress(Ss, offset, bytes, write: true, stack: true);
        WriteData(linear, bytes, value);
        SetStackOffset(offset);
    }

    private uint ReadStack(int bytes, uint displacement = 0)
    {
        uint offset = unchecked(StackOffset + displacement);
        if ((Ss.Attributes & 0x4000) == 0)
            offset = (ushort)offset;
        uint linear = ResolveSegmentAddress(Ss, offset, bytes, write: false, stack: true);
        return ReadData(linear, bytes);
    }

    private uint Pop(int bytes)
    {
        uint value = ReadStack(bytes);
        AdvanceStack((uint)bytes);
        return value;
    }

    private void PopOperand(int bytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        if ((modRm & 0x38) != 0)
            throw new CpuFault(6, null, "Reserved POP encoding.");

        uint stackDelta = (uint)bytes;
        if ((Ss.Attributes & 0x4000) == 0)
            stackDelta = unchecked((uint)((ushort)(StackOffset + (uint)bytes) - StackOffset));

        // An ESP-based destination sees the incremented pointer. A store fault preserves ESP.
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next, stackDelta);
        if (destination.IsRegister)
        {
            WriteRegister(destination.Register, bytes, Pop(bytes));
            return;
        }

        uint value = ReadStack(bytes);
        WriteOperand(destination, bytes, value);
        AdvanceStack((uint)bytes);
    }

    private void AdvanceStack(uint amount) => SetStackOffset(unchecked(StackOffset + amount));

    private void SetStackOffset(uint offset) => WriteRegister(4, (Ss.Attributes & 0x4000) != 0 ? 4 : 2, offset);

    private uint NearTarget(uint address, int operandBytes)
    {
        uint offset = operandBytes == 2 ? (ushort)address : address;
        RequireSegmentRange(Cs.Limit, offset, 1);
        return offset;
    }

    private uint RelativeTarget(ref uint next, int displacementBytes, int operandBytes)
    {
        int displacement = FetchRelativeDisplacement(ref next, displacementBytes);
        return NearTarget(unchecked(next + (uint)displacement), operandBytes);
    }

    private void ConditionalJump(int condition, int displacementBytes, int operandBytes, ref uint next)
    {
        // Read the entire displacement even if the branch is not taken.
        int displacement = FetchRelativeDisplacement(ref next, displacementBytes);
        if (BranchCondition(condition))
            next = NearTarget(unchecked(next + (uint)displacement), operandBytes);
    }

    private void ExecuteLoop(byte opcode, int operandBytes, bool address32, ref uint next)
    {
        int displacement = FetchRelativeDisplacement(ref next, 1);
        int countBytes = address32 ? 4 : 2;
        uint count = ReadRegister(1, countBytes);
        if (opcode == 0xe3)
        {
            if (count == 0)
                next = NearTarget(unchecked(next + (uint)displacement), operandBytes);
            return;
        }

        count = unchecked(count - 1);
        if (!address32)
            count = (ushort)count;
        bool zero = (EFlags & Zero) != 0;
        if (count != 0 && (opcode == 0xe2 || zero == (opcode == 0xe1)))
            next = NearTarget(unchecked(next + (uint)displacement), operandBytes);
        WriteRegister(1, countBytes, count);
    }

    private int FetchRelativeDisplacement(ref uint next, int bytes)
    {
        uint encoded = FetchImmediate(ref next, bytes);
        return bytes switch
        {
            1 => unchecked((sbyte)encoded),
            2 => unchecked((short)encoded),
            _ => unchecked((int)encoded)
        };
    }

    private bool BranchCondition(int condition)
    {
        bool carry = (EFlags & Carry) != 0;
        bool zero = (EFlags & Zero) != 0;
        bool sign = (EFlags & Sign) != 0;
        bool overflow = (EFlags & Overflow) != 0;
        bool matched = (condition >> 1) switch
        {
            0 => overflow,
            1 => carry,
            2 => zero,
            3 => carry || zero,
            4 => sign,
            5 => (EFlags & Parity) != 0,
            6 => sign != overflow,
            7 => zero || sign != overflow,
            _ => throw new ArgumentOutOfRangeException(nameof(condition))
        };
        return matched != ((condition & 1) != 0);
    }

    private void Leave(int operandBytes)
    {
        uint frame = (Ss.Attributes & 0x4000) != 0 ? registers[5] : (ushort)registers[5];
        uint previousFrame = ReadOperand(new Operand(-1, Segment.Ss, frame), operandBytes);
        SetStackOffset(unchecked(frame + (uint)operandBytes));
        WriteRegister(5, operandBytes, previousFrame);
    }

    private void ReturnNear(byte opcode, int operandBytes, ref uint next)
    {
        uint extra = opcode == 0xc2 ? FetchImmediate(ref next, 2) : 0;
        uint target = NearTarget(ReadStack(operandBytes), operandBytes);
        AdvanceStack((uint)operandBytes + extra);
        next = target;
    }

    private uint TransferFar(bool call, ushort selector, uint offset, int width, uint next)
    {
        SegmentState target;
        if ((Cr0 & ProtectionEnable) != 0 && !InVirtual8086Mode)
        {
            uint error = SelectorErrorCode(selector, external: false);
            if (!TryFindSegmentDescriptor(selector, globalOnly: false, out uint descriptorAddress))
                throw new CpuFault(13, error, "The far transfer's selector is invalid.");
            ulong descriptor = ReadDescriptorValue(descriptorAddress);
            target = DecodeDescriptor(selector, descriptor);
            int type = target.Attributes & 0x1f;
            if (type is 1 or 3 or 5 or 9 or 11)
            {
                if (Math.Max(CurrentPrivilegeLevel, selector & 3) > ((target.Attributes >> 5) & 3))
                    throw new CpuFault(13, error, "The task transfer's selector privilege is invalid.");
                if (type == 5)
                {
                    if ((target.Attributes & 0x80) == 0)
                        throw new CpuFault(11, error, "The task gate is not present.");
                    selector = (ushort)(descriptor >> 16);
                }
                return SwitchTask(selector, call ? TaskTransfer.Call : TaskTransfer.Jump, next, EFlags);
            }
            if (type is 4 or 12)
                return TransferThroughCallGate(call, target, descriptor, next);
            target = LoadProtectedCodeSegment(target, descriptorAddress, offset);
        }
        else
        {
            RequireSegmentRange(0xffff, offset, 1);
            target = InVirtual8086Mode ? Virtual8086Segment(selector)
                : new SegmentState(selector, (uint)selector << 4, 0xffff, 0x9b);
        }
        if (call)
            registers[4] = PushInterruptFrame(Ss, registers[4], width,
                supervisor: false, [Cs.Selector, next], observeData: true);
        Cs = target;
        return offset;
    }

    private void ExecuteIndirect(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int operation = (modRm >> 3) & 7;
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        RequireLockableMemory(operand, modifiesDestination: operation is 0 or 1);
        if (opcode == 0xfe && operation > 1)
            throw new CpuFault(6, null, "Reserved byte INC/DEC encoding.");

        switch (operation)
        {
            case 0 or 1: // INC/DEC r/m
                IncrementOrDecrement(operand, opcode == 0xfe ? 1 : operandBytes, decrement: operation == 1);
                break;
            case 2: // CALL r/m
                uint callTarget = NearTarget(ReadOperand(operand, operandBytes), operandBytes);
                Push(next, operandBytes);
                next = callTarget;
                break;
            case 4: // JMP r/m
                next = NearTarget(ReadOperand(operand, operandBytes), operandBytes);
                break;
            case 3 or 5: // CALL / JMP far through memory
                if (operand.IsRegister)
                    throw new CpuFault(6, null, "An indirect far transfer requires a memory pointer.");
                uint address = ResolveOperandAddress(operand, operandBytes + 2, write: false);
                CheckDataAlignment(address, operandBytes + 2, write: false, boundary: operandBytes);
                uint offset = ReadData(address, operandBytes);
                ushort selector = (ushort)ReadData(unchecked(address + (uint)operandBytes), 2);
                next = TransferFar(operation == 3, selector, offset, operandBytes, next);
                break;
            case 6: // PUSH r/m
                Push(ReadOperand(operand, operandBytes), operandBytes);
                break;
            default:
                throw new CpuFault(6, null, "Reserved FF group encoding.");
        }
    }

    private void PopFlags(int bytes)
    {
        CheckVirtual8086Iopl();
        uint value = ReadStack(bytes);


        AdvanceStack((uint)bytes);
        uint writable = bytes == 2 ? WritableFlags16 : WritableFlags32;
        if (CurrentPrivilegeLevel != 0)
            writable &= ~0x3000u;
        if (CurrentPrivilegeLevel > ((EFlags >> 12) & 3))
            writable &= ~InterruptEnable;
        EFlags = (EFlags & ~(writable | Resume)) | (value & writable);
    }
}
