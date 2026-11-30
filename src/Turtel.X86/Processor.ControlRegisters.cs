namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint Cr0ExtensionType = 1 << 4;
    private const uint Cr0NotWriteThrough = 1 << 29;
    private const uint Cr0CacheDisable = 1 << 30;
    private const uint Cr0WritableBits = 0xe005_003f;

    private void MoveControlRegister(byte opcode, ref uint next)
    {
        RequireRingZero();
        byte modRm = Fetch(ref next);
        int control = (modRm >> 3) & 7;
        int general = modRm & 7;
        if (opcode == 0x20)
        {
            registers[general] = control switch
            {
                0 => Cr0,
                2 => Cr2,
                3 => Cr3,
                4 => Cr4,
                _ => throw new NotSupportedException($"Reading CR{control} is not implemented.")
            };
            return;
        }

        uint value = registers[general];
        switch (control)
        {
            case 0:
                value &= Cr0WritableBits;
                if (((value & PagingEnable) != 0 && (value & ProtectionEnable) == 0) ||
                    ((value & Cr0NotWriteThrough) != 0 && (value & Cr0CacheDisable) == 0))
                    throw new NotSupportedException("Delivery of an invalid CR0 write fault is not implemented.");
                const uint pointerReloadBits = PagingEnable | Cr0CacheDisable | Cr0NotWriteThrough;
                if ((value & PagingEnable) != 0 && (Cr4 & PhysicalAddressExtension) != 0 &&
                    ((Cr0 ^ value) & pointerReloadBits) != 0)
                    LoadDirectoryPointers(Cr3);
                Cr0 = value | Cr0ExtensionType;
                break;
            case 2:
                Cr2 = value;
                break;
            case 3:
                if ((Cr0 & PagingEnable) != 0 && (Cr4 & PhysicalAddressExtension) != 0)
                    LoadDirectoryPointers(value);
                Cr3 = value;
                break;
            case 4:
                if ((value & ~(PageSizeExtensions | PhysicalAddressExtension | TimeStampDisable | DebugExtensions)) != 0)
                    throw new NotSupportedException($"CR4 value {value:X8} uses a feature that is not implemented.");
                if ((Cr0 & PagingEnable) != 0 && (value & PhysicalAddressExtension) != 0 &&
                    ((Cr4 ^ value) & (PhysicalAddressExtension | PageSizeExtensions)) != 0)
                    LoadDirectoryPointers(Cr3);
                Cr4 = value;
                break;
            default:
                throw new NotSupportedException($"Writing CR{control} is not implemented.");
        }
    }
}
