namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint Cr0ExtensionType = 1 << 4;
    private const uint Cr0NotWriteThrough = 1 << 29;
    private const uint Cr0CacheDisable = 1 << 30;
    private const uint Cr0WritableBits = 0xe005_003f;

    private void MoveControlRegister(byte opcode, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int control = (modRm >> 3) & 7;
        if (control is not (0 or 2 or 3 or 4))
            throw new CpuFault(6, null, "The control-register number is reserved.");
        RequireRingZero();
        int general = modRm & 7;
        if (opcode == 0x20)
        {
            registers[general] = control switch
            {
                0 => Cr0,
                2 => Cr2,
                3 => Cr3,
                _ => Cr4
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
                    throw new CpuFault(13, 0, "The requested CR0 bit combination is invalid.");
                const uint pointerReloadBits = PagingEnable | Cr0CacheDisable | Cr0NotWriteThrough;
                uint changed = Cr0 ^ value;
                if ((value & PagingEnable) != 0 && (Cr4 & PhysicalAddressExtension) != 0 &&
                    (changed & pointerReloadBits) != 0)
                    LoadDirectoryPointers(Cr3);
                if ((changed & (pointerReloadBits | WriteProtect)) != 0)
                    ClearReadTranslations();
                Cr0 = value | Cr0ExtensionType;
                break;
            case 2:
                Cr2 = value;
                break;
            case 3:
                if ((Cr0 & PagingEnable) != 0 && (Cr4 & PhysicalAddressExtension) != 0)
                    LoadDirectoryPointers(value);
                ClearReadTranslations();
                Cr3 = value;
                break;
            case 4:
                if ((value & ~(PageSizeExtensions | PhysicalAddressExtension | TimeStampDisable | DebugExtensions)) != 0)
                    throw new CpuFault(13, 0, $"CR4 value {value:X8} sets reserved bits in this profile.");
                if ((Cr0 & PagingEnable) != 0 && (value & PhysicalAddressExtension) != 0 &&
                    ((Cr4 ^ value) & (PhysicalAddressExtension | PageSizeExtensions)) != 0)
                    LoadDirectoryPointers(Cr3);
                if (((Cr4 ^ value) & (PhysicalAddressExtension | PageSizeExtensions)) != 0)
                    ClearReadTranslations();
                Cr4 = value;
                break;
        }
    }
}
