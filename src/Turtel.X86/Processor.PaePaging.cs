namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint PhysicalAddressExtension = 1 << 5;
    private const ulong PaeFrameMask = 0x0000_000f_ffff_f000;
    private const ulong PaeHighReservedBits = 0xffff_fff0_0000_0000;
    private const uint PaeLargePageMask = 0x001f_ffff;

    private readonly ulong[] directoryPointers = new ulong[4];

    private void LoadDirectoryPointers(uint cr3)
    {
        Span<ulong> entries = stackalloc ulong[directoryPointers.Length];
        ulong address = cr3 & ~31u;
        for (int index = 0; index < entries.Length; index++)
        {
            ulong entry = ReadPhysical(address + (uint)(index * 8), 8);
            if ((entry & Present) != 0 && (entry & (PaeHighReservedBits | 0x01e6)) != 0)
                throw new NotSupportedException("Delivery of a fault for reserved bits in a present PDPTE is not implemented.");
            entries[index] = entry;
        }

        // Leave the old CR value and all four old entries intact if any present entry was invalid.
        entries.CopyTo(directoryPointers);
    }

    private PageMapping WalkPaePages(uint address, bool write, bool user)
    {
        ulong pointer = directoryPointers[address >> 30];
        if ((pointer & Present) == 0)
            throw PageFault(address, write, user, present: false);

        ulong directoryAddress = (pointer & PaeFrameMask) + (((address >> 21) & 0x01ff) * 8);
        ulong directory = ReadPhysical(directoryAddress, 8);
        if ((directory & Present) == 0)
            throw PageFault(address, write, user, present: false);

        bool large = (directory & LargePage) != 0;
        ulong reserved = large ? PaeHighReservedBits | 0x001f_f000 : PaeHighReservedBits;
        if ((directory & reserved) != 0)
            throw PageFault(address, write, user, present: true, reserved: true);

        SetEntryBits(directoryAddress, directory, Accessed);
        if (large)
        {
            CheckPagePermissions(address, write, user, directory);
            ulong frame = directory & (PaeFrameMask & ~((ulong)PaeLargePageMask));
            return new PageMapping(frame | (address & PaeLargePageMask), directoryAddress, directory);
        }

        ulong tableAddress = (directory & PaeFrameMask) + (((address >> 12) & 0x01ff) * 8);
        ulong table = ReadPhysical(tableAddress, 8);
        if ((table & Present) == 0)
            throw PageFault(address, write, user, present: false);
        if ((table & (PaeHighReservedBits | LargePage)) != 0)
            throw PageFault(address, write, user, present: true, reserved: true);

        SetEntryBits(tableAddress, table, Accessed);
        CheckPagePermissions(address, write, user, directory & table);
        return new PageMapping((table & PaeFrameMask) | (address & PageMask), tableAddress, table);
    }
}
