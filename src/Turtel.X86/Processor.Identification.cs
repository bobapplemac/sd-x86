namespace Turtel.X86;

public sealed partial class Processor
{
    private void IdentifyProcessor()
    {
        switch (registers[0])
        {
            case 0:
                registers[0] = 2;
                registers[3] = 0x7472_7554; // EBX: Turt
                registers[2] = 0x6e49_6c65; // EDX: elIn
                registers[1] = 0x6564_6973; // ECX: side
                break;
            case 1:
                registers[0] = Signature;
                registers[3] = registers[1] = 0;
                // CMOV, CX8, PAE, MSR, TSC, PSE, DE and x87.
                registers[2] = (1u << 15) | (1u << 8) | (1u << 6) | (1u << 5) |
                    (1u << 4) | (1u << 3) | (1u << 2) | 1u;
                break;
            default:
                // Leaf 2 has one read and no cache or TLB descriptors. Out-of-range leaves use it too.
                registers[0] = 1;
                registers[3] = registers[1] = registers[2] = 0;
                break;
        }
    }
}
