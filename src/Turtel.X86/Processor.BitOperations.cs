using System.Numerics;

namespace Turtel.X86;

public sealed partial class Processor
{
    private void ExecuteBitOperation(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int register = (modRm >> 3) & 7;
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        int operation = opcode switch
        {
            0xa3 => 4,
            0xab => 5,
            0xb3 => 6,
            0xbb => 7,
            _ => register
        };
        if (operation < 4)
            throw new CpuFault(6, null, "Reserved immediate bit-operation encoding.");
        RequireLockableMemory(operand, modifiesDestination: operation != 4);

        int width = operandBytes * 8;
        uint offset = opcode == 0xba ? Fetch(ref next) : ReadRegister(register, operandBytes);
        int bit = (int)(offset & (uint)(width - 1));
        if (!operand.IsRegister && opcode != 0xba)
        {
            int signedOffset = (int)SignExtend(offset, operandBytes);
            int element = signedOffset >> (operandBytes == 2 ? 4 : 5);
            uint addressOffset = unchecked(operand.EffectiveOffset + (uint)(element * operandBytes));
            operand = operand with { EffectiveOffset = address32 ? addressOffset : (ushort)addressOffset };
        }

        uint previous = ReadOperand(operand, operandBytes, writeIntent: operation != 4);
        uint selected = 1u << bit;
        if (operation != 4)
        {
            uint result = operation switch
            {
                5 => previous | selected,
                6 => previous & ~selected,
                _ => previous ^ selected
            };
            WriteOperand(operand, operandBytes, result);
        }
        EFlags = (EFlags & ~Carry) | ((previous & selected) != 0 ? Carry : 0);
    }

    private void ExecuteBitScan(byte opcode, int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        uint source = ReadOperand(operand, operandBytes);
        if (source == 0)
        {
            EFlags |= Zero;
            return; // The destination is undefined for a zero input.
        }

        int index = opcode == 0xbc ? BitOperations.TrailingZeroCount(source) : BitOperations.Log2(source);
        WriteRegister((modRm >> 3) & 7, operandBytes, (uint)index);
        EFlags &= ~Zero;
    }
}
