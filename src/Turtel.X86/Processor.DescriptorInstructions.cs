namespace Turtel.X86;

public sealed partial class Processor
{
    private void ExecuteDescriptorInstruction(int operandBytes, bool address32, Segment segmentOverride, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int operation = (modRm >> 3) & 7;
        Operand operand = DecodeOperand(modRm, address32, segmentOverride, ref next);
        switch (operation)
        {
            case 0 or 1: // SGDT / SIDT
                if (operand.IsRegister)
                    throw new CpuFault(6, null, "Descriptor table stores require a memory operand.");
                DescriptorTable table = operation == 0 ? Gdtr : Idtr;
                uint destination = ResolveOperandAddress(operand, 6, write: true);
                // The base field is a dword following the two-byte limit.
                CheckDataAlignment(destination, 6, write: true, boundary: 4, fieldOffset: 2);
                uint storedBase = operandBytes == 2 ? table.Base & 0x00ff_ffff : table.Base;
                WriteData(destination, 6, ((ulong)storedBase << 16) | table.Limit);
                break;
            case 2 or 3: // LGDT / LIDT
                if (operand.IsRegister)
                    throw new CpuFault(6, null, "Descriptor table loads require a memory operand.");
                RequireRingZero();
                uint source = ResolveOperandAddress(operand, 6, write: false);
                ulong image = ReadDataValue(source, 6);
                uint tableBase = (uint)(image >> 16);
                if (operandBytes == 2)
                    tableBase &= 0x00ff_ffff;
                var loaded = new DescriptorTable(tableBase, (ushort)image);
                if (operation == 2)
                    Gdtr = loaded;
                else
                    Idtr = loaded;
                break;
            case 4: // SMSW. Preserve the defined low word, with zero above it.
                WriteOperand(operand, operand.IsRegister ? operandBytes : 2, (ushort)Cr0);
                break;
            case 6: // LMSW never clears PE.
                RequireRingZero();
                uint status = ReadOperand(operand, 2) & 15;
                Cr0 = (Cr0 & ~0x0eu) | status;
                break;
            case 7: // INVLPG
                if (operand.IsRegister)
                    throw new CpuFault(6, null, "INVLPG requires a memory operand.");
                RequireRingZero();
                ResolveOperandAddress(operand, 1, write: false);
                // The core keeps no translation cache.
                break;
            default:
                throw new CpuFault(6, null, "Reserved descriptor instruction encoding.");
        }
    }
}
