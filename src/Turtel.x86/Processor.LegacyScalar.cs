namespace Turtel.x86;

public sealed partial class Processor
{
    private void AdjustPackedDecimal(bool subtract)
    {
        int original = (byte)registers[EaxRegister];
        bool oldCarry = (EFlags & Carry) != 0;
        bool lowAdjust = (original & 15) > 9 || (EFlags & AuxiliaryCarry) != 0;
        bool highAdjust = original > 0x99 || oldCarry;
        int value = original;
        if (lowAdjust)
            value += subtract ? -6 : 6;
        if (highAdjust)
            value += subtract ? -0x60 : 0x60;

        uint result = unchecked((byte)value);
        uint flags = ResultFlags(result, 0x80);
        if (lowAdjust)
            flags |= AuxiliaryCarry;
        if (highAdjust || (subtract && lowAdjust && original < 6))
            flags |= Carry;
        WriteRegister(EaxRegister, 1, result);
        EFlags = (EFlags & ~ArithmeticFlags) | flags;
    }

    private void AdjustUnpackedDecimal(bool subtract)
    {
        uint value = (ushort)registers[EaxRegister];
        bool adjust = (value & 15) > 9 || (EFlags & AuxiliaryCarry) != 0;
        if (adjust)
            value = unchecked(subtract ? value - 0x106u : value + 0x106u);

        WriteRegister(EaxRegister, 2, value & 0xff0f);
        EFlags = (EFlags & ~ArithmeticFlags) | (adjust ? Carry | AuxiliaryCarry : 0);
    }

    private void AdjustDecimalBase(bool multiply, byte numberBase)
    {
        uint low = (byte)registers[EaxRegister];
        uint result;
        if (multiply)
        {
            if (numberBase == 0)
                throw new CpuFault(0, null, "AAM cannot divide by a zero base.");
            result = ((low / numberBase) << 8) | (low % numberBase);
        }
        else
        {
            uint high = (byte)(registers[EaxRegister] >> 8);
            result = (high * numberBase + low) & 0xff;
        }

        WriteRegister(EaxRegister, 2, result);
        EFlags = (EFlags & ~ArithmeticFlags) | ResultFlags(result & 0xff, 0x80);
    }

    private void TranslateByte(bool address32, Segment segmentOverride)
    {
        uint offset = unchecked(registers[EbxRegister] + (byte)registers[EaxRegister]);
        if (!address32)
            offset = (ushort)offset;
        Segment segment = segmentOverride == Segment.Default ? Segment.Ds : segmentOverride;
        WriteRegister(EaxRegister, 1, ReadOperand(new Operand(-1, segment, offset), 1));
    }

    private void CheckBounds(int width, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Operand source = DecodeOperand(modRm, address32, segmentOverride, ref next);
        if (source.IsRegister)
            throw new CpuFault(6, null, "BOUND requires bounds in memory.");

        uint address = ResolveOperandLinearAddress(source, width * 2, write: false);
        CheckDataAlignment(address, width * 2, write: false, boundary: width);
        long minimum = SignExtend(ReadData(address, width), width);
        long maximum = SignExtend(ReadData(unchecked(address + (uint)width), width), width);
        long value = SignExtend(ReadRegister((modRm >> 3) & 7, width), width);
        if (value < minimum || value > maximum)
            throw new CpuFault(5, null, "Array index outside BOUND limits.");
    }

    private void AdjustRequestedPrivilege(bool address32, Segment segmentOverride, ref uint next)
    {
        if ((Cr0 & ProtectionEnable) == 0 || InVirtual8086Mode)
            throw new CpuFault(6, null, "ARPL requires protected mode.");

        byte modRm = Fetch(ref next);
        Operand destination = DecodeOperand(modRm, address32, segmentOverride, ref next);
        uint selector = ReadOperand(destination, 2);
        uint requested = registers[(modRm >> 3) & 7] & 3;
        bool adjusted = (selector & 3) < requested;
        if (adjusted)
            WriteOperand(destination, 2, (selector & ~3u) | requested);
        EFlags = (EFlags & ~Zero) | (adjusted ? Zero : 0);
    }

    private void PushAllRegisters(int width)
    {
        registers[EspRegister] = PushInterruptFrame(Ss, registers[EspRegister], width, supervisor: false, registers, observeData: true);
    }

    private void PopAllRegisters(int width)
    {
        Span<uint> values = stackalloc uint[8];
        for (int index = 0; index < values.Length; index++)
        {
            int register = values.Length - 1 - index;
            if (register != 4)
                values[register] = ReadStack(width, (uint)(index * width));
        }
        for (int register = 0; register < values.Length; register++)
        {
            if (register != 4)
                WriteRegister(register, width, values[register]);
        }
        AdvanceStack((uint)(width * values.Length));
    }

    private void EnterStackFrame(int width, ref uint next)
    {
        uint allocation = FetchImmediate(ref next, 2);
        int nesting = Fetch(ref next) & 31;
        uint previousStack = registers[EspRegister];
        uint frame;
        try
        {
            Push(ReadRegister(EbpRegister, width), width);
            frame = registers[EspRegister];
            if (nesting != 0)
            {
                bool stack32 = (Ss.Attributes & 0x4000) != 0;
                uint parent = registers[EbpRegister];
                for (int depth = 1; depth < nesting; depth++)
                {
                    parent = unchecked(parent - (uint)width);
                    Push(ReadOperand(new Operand(-1, Segment.Ss, stack32 ? parent : (ushort)parent), width), width);
                }
                Push(frame, width);
            }
            AdvanceStack(unchecked(0u - allocation));
            uint end = ResolveOperandLinearAddress(new Operand(-1, Segment.Ss, StackOffset), 1, write: true);
            if ((Cr0 & PagingEnable) != 0)
                WalkPages(end, write: true, supervisor: false);
        }
        catch (CpuFault)
        {
            // A failed allocation retains the original frame and stack pointers.
            registers[EspRegister] = previousStack;
            throw;
        }
        WriteRegister(EbpRegister, width, frame);
    }
}
