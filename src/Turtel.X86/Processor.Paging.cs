namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint WriteProtect = 1u << 16;
    private const uint PageSizeExtensions = 1u << 4;
    private const uint PageMask = 0x0fff;
    private const uint Present = 1 << 0;
    private const uint Writable = 1 << 1;
    private const uint User = 1 << 2;
    private const uint Accessed = 1 << 5;
    private const uint Dirty = 1 << 6;
    private const uint LargePage = 1 << 7;

    private readonly record struct PageMapping(ulong Address, ulong LeafEntryAddress, ulong LeafEntry);

    private ulong TranslateLinear(uint address, bool supervisor = false, bool writeIntent = false)
    {
        if ((Cr0 & PagingEnable) == 0)
            return address;
        return writeIntent ? WalkPages(address, write: true, supervisor).Address :
            TranslatePagedRead(address, supervisor);
    }

    private const int ReadTranslationCount = 256;
    private readonly record struct ReadTranslation(uint Tag, ulong Frame);
    private readonly ReadTranslation[]? readTranslations;
    private ulong addressMappingVersion;

    private void ClearReadTranslations()
    {
        if (readTranslations is not null)
            Array.Clear(readTranslations);
    }

    private ulong TranslatePagedRead(uint address, bool supervisor = false)
    {
        if (readTranslations is not { } entries)
            return WalkPages(address, write: false, supervisor).Address;

        ulong currentVersion = memory.AddressMappingVersion;
        if (currentVersion != addressMappingVersion)
        {
            ClearReadTranslations();
            addressMappingVersion = currentVersion;
        }

        // Zero is an empty tag. Successful supervisor and user reads have distinct tags.
        // Entries cover 4 KiB slices. Any invalidation clears them all, including every slice of a large page.
        uint tag = (address & ~PageMask) | 1;
        if (!supervisor && CurrentPrivilegeLevel == 3)
            tag |= 2;
        ref ReadTranslation entry = ref entries[(address >> 12) & (ReadTranslationCount - 1)];
        if (entry.Tag != tag)
        {
            ulong physical = WalkPages(address, write: false, supervisor).Address;
            entry = new ReadTranslation(tag, physical & ~(ulong)PageMask);
        }
        return entry.Frame | (address & PageMask);
    }

    private PageMapping WalkPages(uint address, bool write, bool supervisor = false)
    {
        bool user = !supervisor && CurrentPrivilegeLevel == 3;
        if ((Cr4 & PhysicalAddressExtension) != 0)
            return WalkPaePages(address, write, user);

        ulong directoryAddress = (Cr3 & ~PageMask) + ((address >> 22) * 4);
        uint directory = (uint)ReadPhysical(directoryAddress, 4);
        if ((directory & Present) == 0)
            throw PageFault(address, write, user, present: false);

        bool large = (Cr4 & PageSizeExtensions) != 0 && (directory & LargePage) != 0;
        if (large)
        {
            // This profile has neither PSE-36 nor PAT.
            if ((directory & 0x003f_f000) != 0)
                throw PageFault(address, write, user, present: true, reserved: true);

            SetEntryBits(directoryAddress, directory, Accessed);
            CheckPagePermissions(address, write, user, directory);
            return new PageMapping((directory & 0xffc0_0000) | (address & 0x003f_ffff), directoryAddress, directory);
        }

        SetEntryBits(directoryAddress, directory, Accessed);
        ulong tableAddress = (directory & ~PageMask) + (((address >> 12) & 0x03ff) * 4);
        uint table = (uint)ReadPhysical(tableAddress, 4);
        if ((table & Present) == 0)
            throw PageFault(address, write, user, present: false);
        if ((table & LargePage) != 0) // The PTE bit is reserved on a profile without PAT.
            throw PageFault(address, write, user, present: true, reserved: true);

        SetEntryBits(tableAddress, table, Accessed);
        CheckPagePermissions(address, write, user, directory & table);
        return new PageMapping((table & ~PageMask) | (address & PageMask), tableAddress, table);
    }

    private void CheckPagePermissions(uint address, bool write, bool user, ulong permissions)
    {
        if ((user && (permissions & User) == 0) ||
            (write && (user || (Cr0 & WriteProtect) != 0) && (permissions & Writable) == 0))
            throw PageFault(address, write, user, present: true);
    }

    private CpuPageFault PageFault(uint address, bool write, bool user, bool present, bool reserved = false)
    {
        ClearReadTranslations();
        Cr2 = address;
        uint error = present ? 1u : 0;
        if (write)
            error |= 2;
        if (user)
            error |= 4;
        if (reserved)
            error |= 8;
        return new CpuPageFault(address, error);
    }

    private void SetEntryBits(ulong entryAddress, ulong entry, uint bits)
    {
        if ((entry & bits) != bits)
            memory.WriteByte(entryAddress, (byte)(entry | bits));
    }

    private ulong ReadPhysical(ulong address, int bytes)
    {
        if (bytes is 4 or 8 && memory.TryReadAligned(address, bytes, out ulong aligned))
            return aligned;

        ulong value = 0;
        for (int index = 0; index < bytes; index++)
            value |= (ulong)memory.ReadByte(address + (uint)index) << (8 * index);
        return value;
    }

    private void WritePhysical(ulong address, int bytes, ulong value)
    {
        if (bytes is 4 or 8 && memory.TryWriteAligned(address, bytes, value))
            return;

        for (int i = 0; i < bytes; i++)
            memory.WriteByte(address + (uint)i, (byte)(value >> (8 * i)));
    }

    private uint ReadLinear(uint linear, int bytes, bool supervisor = false) => (uint)ReadLinearValue(linear, bytes, supervisor);

    // The callers probe an operand or frame entry that can span at most two pages.
    private void ProbeLinearRange(uint linear, int bytes, bool write, bool supervisor = false)
    {
        if ((Cr0 & PagingEnable) == 0)
            return;

        WalkPages(linear, write, supervisor);
        uint firstBytes = PageMask + 1 - (linear & PageMask);
        if ((uint)bytes > firstBytes)
            WalkPages(unchecked(linear + firstBytes), write, supervisor);
    }

    private ulong ReadLinearValue(uint linear, int bytes, bool supervisor = false, bool writeIntent = false)
    {
        int firstBytes = Math.Min(bytes, (int)(PageMask + 1 - (linear & PageMask)));
        ulong value = ReadPhysical(TranslateLinear(linear, supervisor, writeIntent), firstBytes);
        if (firstBytes == bytes)
            return value;

        uint secondLinear = unchecked(linear + (uint)firstBytes);
        ulong high = ReadPhysical(TranslateLinear(secondLinear, supervisor, writeIntent), bytes - firstBytes);
        return value | (high << (8 * firstBytes));
    }

    private void WriteLinear(uint linear, int bytes, ulong value, bool supervisor = false)
    {
        int firstBytes = Math.Min(bytes, (int)(PageMask + 1 - (linear & PageMask)));
        int secondBytes = bytes - firstBytes;
        uint secondLinear = unchecked(linear + (uint)firstBytes);
        if ((Cr0 & PagingEnable) == 0)
        {
            WritePhysical(linear, firstBytes, value);
            if (secondBytes != 0)
                WritePhysical(secondLinear, secondBytes, value >> (8 * firstBytes));
            return;
        }

        PageMapping first = WalkPages(linear, write: true, supervisor);
        PageMapping second = secondBytes != 0 ? WalkPages(secondLinear, write: true, supervisor) : default;
        // Validate both pages before committing any part of a split store.
        SetEntryBits(first.LeafEntryAddress, first.LeafEntry, Accessed | Dirty);
        if (secondBytes != 0)
            SetEntryBits(second.LeafEntryAddress, second.LeafEntry, Accessed | Dirty);

        WritePhysical(first.Address, firstBytes, value);
        if (secondBytes != 0)
            WritePhysical(second.Address, secondBytes, value >> (8 * firstBytes));
    }
}

/// <summary>Page-fault address and error code.</summary>
public sealed class CpuPageFault : CpuFault
{
    public CpuPageFault(uint address, uint errorCode)
        : base(14, errorCode, $"Page fault at linear address {address:X8}, error code {errorCode:X2}.")
    {
        Address = address;
    }

    public uint Address { get; }
    public uint ErrorCode => PushedErrorCode.GetValueOrDefault();
}
