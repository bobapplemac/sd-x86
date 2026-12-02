namespace Turtel.X86;

public sealed partial class Processor
{
    private uint instructionPage;
    private byte instructionPrivilege;
    private ulong instructionFrame;

    // The directed tests can examine the faulting state before vector delivery.
    internal void ExecuteInstruction()
    {
        if (Halted || WaitingForFloatingPoint)
            throw new InvalidOperationException("The processor is waiting for an interrupt or reset.");

        taskSwitched = false;
        bool singleStep = (EFlags & Trap) != 0;
        bool pendingDebugAccess = debugAccessMatches != 0;
        if (pendingString is PendingString started)
        {
            ContinueString(started);
            if (pendingString is null)
                EFlags &= ~Resume;
            RetireBoundary(singleStep, pendingDebugAccess);
            return;
        }

        if ((debugControl & 0xff) != 0)
            CheckInstructionBreakpoints();

        lockPrefix = false;
        // Keep EIP at the start of the instruction while this cursor consumes its encoding.
        uint next = Eip;
        bool default32 = (Cs.Attributes & DefaultOperandAndAddressSize32) != 0;
        int operandBytes = default32 ? 4 : 2;
        bool address32 = default32;
        RepeatPrefix repeat = RepeatPrefix.None;
        Segment segmentOverride = Segment.Default;
        byte opcode;
        while (true)
        {
            opcode = Fetch(ref next);
            switch (opcode)
            {
                case 0x66: operandBytes = default32 ? 2 : 4; continue;
                case 0x67: address32 = !default32; continue;
                case 0xf0: lockPrefix = true; continue;
                case 0xf2: repeat = RepeatPrefix.NotEqual; continue;
                case 0xf3: repeat = RepeatPrefix.Equal; continue;
                case 0x26: segmentOverride = Segment.Es; continue;
                case 0x2e: segmentOverride = Segment.Cs; continue;
                case 0x36: segmentOverride = Segment.Ss; continue;
                case 0x3e: segmentOverride = Segment.Ds; continue;
                case 0x64: segmentOverride = Segment.Fs; continue;
                case 0x65: segmentOverride = Segment.Gs; continue;
            }

            break;
        }

        if (lockPrefix && (repeat != RepeatPrefix.None || !CanDecodeLockedOpcode(opcode)))
            throw new CpuFault(6, null, "Invalid LOCK opcode.");

        switch (opcode)
        {
            case <= 0x3d when (opcode & 7) <= 5:
                ExecuteArithmetic(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x06 or 0x0e or 0x16 or 0x1e: // PUSH ES/CS/SS/DS
                Push(GetSegment((Segment)(1 + (opcode >> 3))).Selector, operandBytes);
                break;
            case 0x07 or 0x17 or 0x1f: // POP ES/SS/DS
                PopSegment((Segment)(1 + (opcode >> 3)), operandBytes);
                break;
            case 0x27 or 0x2f: // DAA / DAS
                AdjustPackedDecimal(subtract: opcode == 0x2f);
                break;
            case 0x37 or 0x3f: // AAA / AAS
                AdjustUnpackedDecimal(subtract: opcode == 0x3f);
                break;
            case >= 0x40 and <= 0x4f: // INC/DEC reg
                IncrementOrDecrement(new Operand(opcode & 7), operandBytes, decrement: opcode >= 0x48);
                break;
            case 0x0f:
                ExecuteTwoByteOpcode(operandBytes, address32, segmentOverride, ref next);
                break;
            case >= 0x50 and <= 0x57: // PUSH reg
                Push(ReadRegister(opcode & 7, operandBytes), operandBytes);
                break;
            case >= 0x58 and <= 0x5f: // POP reg
                WriteRegister(opcode & 7, operandBytes, Pop(operandBytes));
                break;
            case 0x60: // PUSHA / PUSHAD
                PushAllRegisters(operandBytes);
                break;
            case 0x61: // POPA / POPAD
                PopAllRegisters(operandBytes);
                break;
            case 0x62: // BOUND
                CheckBounds(operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x63: // ARPL
                AdjustRequestedPrivilege(address32, segmentOverride, ref next);
                break;
            case 0x69 or 0x6b: // IMUL r, r/m, imm
                ExecuteSignedMultiply(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x68 or 0x6a: // PUSH imm
                uint pushed = opcode == 0x6a
                    ? unchecked((uint)(sbyte)Fetch(ref next))
                    : FetchImmediate(ref next, operandBytes);
                Push(pushed, operandBytes);
                break;
            case >= 0x70 and <= 0x7f:
                ConditionalJump(opcode & 15, 1, operandBytes, ref next);
                break;
            case >= 0x80 and <= 0x83:
                ExecuteImmediateArithmetic(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x86 or 0x87: // XCHG r/m, r
                Exchange(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x84 or 0x85 or 0xa8 or 0xa9: // TEST
                ExecuteTest(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xf8: // CLC
                EFlags &= ~Carry;
                break;
            case 0xf9: // STC
                EFlags |= Carry;
                break;
            case 0xf5: // CMC
                EFlags ^= Carry;
                break;
            case >= 0x90 and <= 0x97: // XCHG accumulator, register; 90h is NOP.
                if (opcode != 0x90)
                {
                    uint accumulator = ReadRegister(EaxRegister, operandBytes);
                    WriteRegister(EaxRegister, operandBytes, ReadRegister(opcode & 7, operandBytes));
                    WriteRegister(opcode & 7, operandBytes, accumulator);
                }
                break;
            case >= 0xb0 and <= 0xbf: // MOV reg, immediate
                int bytes = opcode < 0xb8 ? 1 : operandBytes;
                WriteRegister(opcode & 7, bytes, FetchImmediate(ref next, bytes));
                break;
            case >= 0x88 and <= 0x8b: // MOV r/m, reg or MOV reg, r/m
                MoveRegisterOrMemory(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x8c: // MOV r/m, Sreg
                MoveFromSegment(operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x8d: // LEA
                byte modRm = Fetch(ref next);
                Operand address = DecodeOperand(modRm, address32, segmentOverride, ref next);
                if (address.IsRegister)
                    throw new CpuFault(6, null, "LEA requires a memory addressing form.");
                WriteRegister((modRm >> 3) & 7, operandBytes, address.EffectiveOffset);
                break;
            case 0x8e: // MOV Sreg, r/m16
                MoveToSegment(address32, segmentOverride, ref next);
                break;
            case 0x8f: // POP r/m
                PopOperand(operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x98: // CBW / CWDE
                WriteRegister(EaxRegister, operandBytes, unchecked((uint)SignExtend(ReadRegister(EaxRegister, operandBytes / 2), operandBytes / 2)));
                break;
            case 0x99: // CWD / CDQ
                uint highDividend = SignExtend(ReadRegister(EaxRegister, operandBytes), operandBytes) < 0 ? uint.MaxValue : 0;
                WriteRegister(EdxRegister, operandBytes, highDividend);
                break;
            case 0x9b: // FWAIT
                if (!WaitForFloatingPoint())
                    return;
                break;
            case 0x9c: // PUSHF
                CheckVirtual8086Iopl();
                Push(EFlags & ~(Virtual8086 | Resume), operandBytes);
                break;
            case 0x9d: // POPF
                PopFlags(operandBytes);
                break;
            case 0x9e: // SAHF
                const uint lowFlags = Sign | Zero | AuxiliaryCarry | Parity | Carry;
                EFlags = (EFlags & ~lowFlags) | ((registers[EaxRegister] >> 8) & lowFlags);
                break;
            case 0x9f: // LAHF
                WriteRegister(4, 1, EFlags & (Sign | Zero | AuxiliaryCarry | Parity | Carry | 2));
                break;
            case >= 0xa0 and <= 0xa3: // MOV accumulator, moffs or MOV moffs, accumulator
                MoveAccumulatorOffset(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xc4 or 0xc5: // LES / LDS
                LoadFarPointer(opcode == 0xc4 ? Segment.Es : Segment.Ds, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xc6 or 0xc7: // MOV r/m, immediate
                MoveImmediateToOperand(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case >= 0x6c and <= 0x6f or >= 0xa4 and <= 0xa7 or >= 0xaa and <= 0xaf: // String instructions
                if (repeat == RepeatPrefix.None)
                    ExecuteString(opcode, operandBytes, address32, segmentOverride, repeat, ref next);
                else
                {
                    ContinueString(new PendingString(opcode, operandBytes, address32, segmentOverride, repeat, next, EFlags));
                    next = Eip;
                }
                break;
            case 0xc0 or 0xc1 or >= 0xd0 and <= 0xd3:
                ExecuteShift(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xc8: // ENTER
                EnterStackFrame(operandBytes, ref next);
                break;
            case 0xc9: // LEAVE
                Leave(operandBytes);
                break;
            case 0xcc or 0xcd: // INT3 / INT imm8
                byte vector = opcode == 0xcc ? (byte)3 : Fetch(ref next);
                if (opcode == 0xcd)
                    CheckVirtual8086Iopl();
                next = EnterInterrupt(vector, next, InterruptSource.Software);
                singleStep = false;
                break;
            case 0xce: // INTO
                if ((EFlags & Overflow) != 0)
                {
                    next = EnterInterrupt(4, next, InterruptSource.Software);
                    singleStep = false;
                }
                break;
            case 0xcf: // IRET
                next = ReturnFromInterrupt(operandBytes, next);
                break;
            case 0xc2 or 0xc3: // RET near
                ReturnNear(opcode, operandBytes, ref next);
                break;
            case 0xca or 0xcb: // RET far
                uint parameterBytes = opcode == 0xca ? FetchImmediate(ref next, 2) : 0;
                next = ReturnFar(operandBytes, parameterBytes);
                break;
            case 0xd4 or 0xd5: // AAM / AAD
                AdjustDecimalBase(multiply: opcode == 0xd4, Fetch(ref next));
                break;
            case 0xd6: // SALC
                WriteRegister(EaxRegister, 1, (EFlags & Carry) != 0 ? 0xffu : 0u);
                break;
            case 0xd7: // XLAT
                TranslateByte(address32, segmentOverride);
                break;
            case >= 0xd8 and <= 0xdf:
                if (!ExecuteX87(opcode, operandBytes, address32, segmentOverride, ref next))
                    return;
                break;
            case >= 0xe0 and <= 0xe3: // LOOPcc and JCXZ/JECXZ
                ExecuteLoop(opcode, operandBytes, address32, ref next);
                break;
            case >= 0xe4 and <= 0xe7 or >= 0xec and <= 0xef: // IN/OUT
                ExecutePortIo(opcode, operandBytes, ref next);
                break;
            case 0xe8: // CALL relative
                uint target = RelativeTarget(ref next, operandBytes, operandBytes);
                Push(next, operandBytes);
                next = target;
                break;
            case 0xe9 or 0xeb: // JMP relative
                next = RelativeTarget(ref next, opcode == 0xeb ? 1 : operandBytes, operandBytes);
                break;
            case 0xf1: // INT1 raises a debug trap without the software interrupt DPL check.
                next = EnterInterrupt(1, next, InterruptSource.Trap, external: true);
                singleStep = false;
                break;
            case 0xf4: // HLT
                RequireRingZero();
                Halted = true;
                break;
            case 0xfa or 0xfb: // CLI/STI
                ChangeInterruptFlag(enable: opcode == 0xfb);
                break;
            case 0xfc: // CLD
                EFlags &= ~Direction;
                break;
            case 0xfd: // STD
                EFlags |= Direction;
                break;
            case 0xf6 or 0xf7:
                ExecuteUnaryArithmetic(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0xfe or 0xff:
                ExecuteIndirect(opcode, operandBytes, address32, segmentOverride, ref next);
                break;
            case 0x9a or 0xea: // CALL / JMP far immediate
                uint offset = FetchImmediate(ref next, operandBytes);
                ushort selector = (ushort)FetchImmediate(ref next, 2);
                next = TransferFar(opcode == 0x9a, selector, offset, operandBytes, next);
                break;
            default:
                throw new CpuFault(6, null, $"Invalid opcode {opcode:X2}.");
        }

        Eip = next;
        if (taskSwitched)
            return;
        if (opcode != 0xcf && pendingString is null)
            EFlags &= ~Resume;
        RetireBoundary(singleStep, pendingDebugAccess);
    }

    private void RetireBoundary(bool singleStep, bool pendingDebugAccess)
    {
        if ((singleStep || debugAccessMatches != 0) && stackSegmentInhibition != 2 && !WaitingForFloatingPoint)
        {
            // P6 reports data breakpoints on REP MOVS and STOS one iteration late.
            bool waitForStringIteration = !pendingDebugAccess && !singleStep &&
                pendingString is { Opcode: 0xa4 or 0xa5 or 0xaa or 0xab };
            if (!waitForStringIteration)
            {
                debugStatus = (debugStatus & ~0xfu) | debugAccessMatches | (singleStep ? DebugSingleStep : 0);
                debugAccessMatches = 0;
                Eip = EnterInterrupt(1, Eip, InterruptSource.Trap);
                Halted = false;
                pendingString = null;
            }
        }
        if (interruptInhibition != 0)
            interruptInhibition--;
        if (stackSegmentInhibition != 0)
            stackSegmentInhibition--;
    }

    private static bool CanDecodeLockedOpcode(byte opcode) =>
        opcode < 0x38 && (opcode & 7) <= 1 ||
        opcode is 0x0f or >= 0x80 and <= 0x83 or 0x86 or 0x87 or 0xf6 or 0xf7 or 0xfe or 0xff;

    private void MoveRegisterOrMemory(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        int bytes = (opcode & 1) == 0 ? 1 : operandBytes;
        byte modRm = Fetch(ref next);
        Operand register = new((modRm >> 3) & 7);
        Operand rm = DecodeOperand(modRm, address32, segmentOverride, ref next);
        if ((opcode & 2) == 0)
            WriteOperand(rm, bytes, ReadOperand(register, bytes));
        else
            WriteOperand(register, bytes, ReadOperand(rm, bytes));
    }

    private void MoveAccumulatorOffset(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        uint offset = FetchImmediate(ref next, address32 ? 4 : 2);
        Segment segment = segmentOverride == Segment.Default ? Segment.Ds : segmentOverride;
        Operand operand = new(-1, segment, offset);
        int bytes = (opcode & 1) == 0 ? 1 : operandBytes;
        if ((opcode & 2) == 0)
            WriteRegister(EaxRegister, bytes, ReadOperand(operand, bytes));
        else
            WriteOperand(operand, bytes, ReadRegister(EaxRegister, bytes));
    }

    private void MoveImmediateToOperand(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        if ((modRm & 0x38) != 0)
            throw new CpuFault(6, null, "Reserved immediate MOV encoding.");

        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        int bytes = opcode == 0xc6 ? 1 : operandBytes;
        uint value = FetchImmediate(ref next, bytes);
        WriteOperand(operand, bytes, value);
    }

    private byte Fetch(ref uint offset)
    {
        if (offset - Eip >= 15)
            throw new CpuFault(13, 0, "An instruction cannot exceed fifteen bytes.");

        RequireSegmentRange(Cs.Limit, offset, 1);
        uint linear = unchecked(Cs.Base + offset);
        ulong physical = (Cr0 & PagingEnable) == 0 ? linear :
            TranslatePagedInstructionByte(linear, firstByte: offset == Eip);
        byte value = memory.ReadByte(physical);
        offset++;
        return value;
    }

    private ulong TranslatePagedInstructionByte(uint linear, bool firstByte)
    {
        if (!hasStableInstructionReads)
            return WalkPages(linear, write: false).Address;

        uint page = linear & ~PageMask;
        // Later bytes can use the current frame. A fresh decode also needs the bus's
        // cross-instruction opt-in, the same privilege, and unchanged physical decoding.
        if (page != instructionPage || (firstByte && !CanReuseInstructionTranslation()))
        {
            ulong physical = TranslatePagedRead(linear);
            instructionPage = page;
            instructionPrivilege = (byte)CurrentPrivilegeLevel;
            instructionFrame = physical & ~(ulong)PageMask;
        }
        return instructionFrame | (linear & PageMask);
    }

    private bool CanReuseInstructionTranslation() =>
        readTranslations is not null &&
        instructionPrivilege == CurrentPrivilegeLevel &&
        memory.AddressMappingVersion == addressMappingVersion;

    private uint FetchImmediate(ref uint offset, int bytes)
    {
        uint immediate = 0;
        for (int i = 0; i < bytes; i++)
            immediate |= (uint)Fetch(ref offset) << (8 * i);
        return immediate;
    }

    private static void RequireSegmentRange(uint limit, uint offset, int bytes, byte vector = 13, uint errorCode = 0)
    {
        if ((ulong)offset + (uint)bytes - 1 > limit)
            throw new CpuFault(vector, errorCode, "The access exceeds the segment limit.");
    }
}
