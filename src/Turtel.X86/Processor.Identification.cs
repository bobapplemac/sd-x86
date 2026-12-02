namespace Turtel.X86;

public sealed partial class Processor
{
    private void IdentifyProcessor()
    {
        switch (registers[EaxRegister])
        {
            case 0:
                registers[EaxRegister] = 2;
                registers[EbxRegister] = 0x7472_7554; // EBX: Turt
                registers[EdxRegister] = 0x6e49_6c65; // EDX: elIn
                registers[EcxRegister] = 0x6564_6973; // ECX: side
                break;
            case 1:
                registers[EaxRegister] = Signature;
                registers[EbxRegister] = registers[EcxRegister] = 0;
                // CMOV, CX8, PAE, MSR, TSC, PSE, DE and x87.
                registers[EdxRegister] = (1u << 15) | (1u << 8) | (1u << 6) | (1u << 5) |
                    (1u << 4) | (1u << 3) | (1u << 2) | 1u;
                break;
            default:
                // Leaf 2 has one read and no cache or TLB descriptors. Out-of-range leaves use it too.
                registers[EaxRegister] = 1;
                registers[EbxRegister] = registers[EcxRegister] = registers[EdxRegister] = 0;
                break;
        }
    }
}
