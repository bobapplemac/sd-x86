using System.Runtime.CompilerServices;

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
        return writeIntent ? TranslateWriteIntent(address, supervisor) :
            TranslatePagedRead(address, supervisor);
    }

    private const int TranslationCount = 256;
    private readonly record struct PageTranslation(uint Tag, ulong Frame);
    private readonly PageTranslation[]? readTranslations;
    // A write entry records permission and a completed dirty-bit update.
    private readonly PageTranslation[]? writeTranslations;
    private ulong addressMappingVersion;

    private void ClearTranslations()
    {
        instructionPrivilege = byte.MaxValue;
        if (readTranslations is not null)
            Array.Clear(readTranslations);
        if (writeTranslations is not null)
            Array.Clear(writeTranslations);
    }

    private ulong TranslatePagedRead(uint address, bool supervisor = false)
    {
        if (readTranslations is not { } entries)
            return WalkPages(address, write: false, supervisor).Address;

        RefreshTranslationCache();

        // Zero is an empty tag. Successful supervisor and user reads have distinct tags.
        // Entries cover 4 KiB slices. Any invalidation clears them all, including every slice of a large page.
        uint tag = TranslationTag(address, supervisor);
        ref PageTranslation entry = ref entries[TranslationIndex(address)];
        if (entry.Tag != tag)
        {
            ulong physical = WalkPages(address, write: false, supervisor).Address;
            entry = new PageTranslation(tag, physical & ~(ulong)PageMask);
        }
        return entry.Frame | (address & PageMask);
    }

    private void RefreshTranslationCache()
    {
        ulong currentVersion = memory.AddressMappingVersion;
        if (currentVersion != addressMappingVersion)
        {
            ClearTranslations();
            addressMappingVersion = currentVersion;
        }
    }

    private uint TranslationTag(uint address, bool supervisor) =>
        (address & ~PageMask) | (!supervisor && CurrentPrivilegeLevel == 3 ? 3u : 1u);

    private static uint TranslationIndex(uint address) => (address >> 12) & (TranslationCount - 1);

    private bool TryTranslateWrite(uint address, bool supervisor, out ulong physical)
    {
        if (writeTranslations is { } entries)
        {
            RefreshTranslationCache();
            ref PageTranslation entry = ref entries[TranslationIndex(address)];
            if (entry.Tag == TranslationTag(address, supervisor))
            {
                physical = entry.Frame | (address & PageMask);
                return true;
            }
        }

        physical = 0;
        return false;
    }

    private ulong TranslateWriteIntent(uint address, bool supervisor) =>
        TryTranslateWrite(address, supervisor, out ulong physical) ? physical :
            WalkPages(address, write: true, supervisor).Address;

    private void CommitWriteTranslation(uint address, bool supervisor, PageMapping mapping)
    {
        // Probes only check permission. Fill the cache after the whole store has been validated.
        SetEntryBits(mapping.LeafEntryAddress, mapping.LeafEntry, Accessed | Dirty);
        if (writeTranslations is { } entries)
        {
            uint tag = TranslationTag(address, supervisor);
            entries[TranslationIndex(address)] = new PageTranslation(tag, mapping.Address & ~(ulong)PageMask);
        }
    }

    private PageMapping WalkPages(uint address, bool write, bool supervisor = false)
    {
        bool user = !supervisor && CurrentPrivilegeLevel == 3;
        if ((Cr4 & PhysicalAddressExtension) != 0)
            return WalkPaePages(address, write, user);

        // Classic paging splits the linear address into 10 directory bits, 10 table bits, and 12 offset bits.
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
        ClearTranslations();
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

        uint firstBytes = PageMask + 1 - (linear & PageMask);
        ProbePage(linear, write, supervisor);
        if ((uint)bytes > firstBytes)
            ProbePage(unchecked(linear + firstBytes), write, supervisor);
    }

    private void ProbePage(uint address, bool write, bool supervisor)
    {
        if (!write || !TryTranslateWrite(address, supervisor, out _))
            WalkPages(address, write, supervisor);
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
        int pageBytes = (int)(PageMask + 1 - (linear & PageMask));
        if (bytes > pageBytes)
        {
            WriteSplitLinear(linear, pageBytes, bytes - pageBytes, value, supervisor);
            return;
        }

        if ((Cr0 & PagingEnable) == 0)
            WritePhysical(linear, bytes, value);
        else
            WritePagedStore(linear, bytes, value, supervisor);
    }

    // Keep the paged lookup's address temporary out of the unpaged store path.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WritePagedStore(uint linear, int bytes, ulong value, bool supervisor)
    {
        if (!TryTranslateWrite(linear, supervisor, out ulong physical))
            physical = TranslateAndMarkDirty(linear, supervisor);
        WritePhysical(physical, bytes, value);
    }

    private ulong TranslateAndMarkDirty(uint linear, bool supervisor)
    {
        PageMapping mapping = WalkPages(linear, write: true, supervisor);
        CommitWriteTranslation(linear, supervisor, mapping);
        return mapping.Address;
    }

    private void WriteSplitLinear(uint linear, int firstBytes, int secondBytes, ulong value, bool supervisor)
    {
        uint secondLinear = unchecked(linear + (uint)firstBytes);
        if ((Cr0 & PagingEnable) == 0)
        {
            WritePhysical(linear, firstBytes, value);
            WritePhysical(secondLinear, secondBytes, value >> (8 * firstBytes));
            return;
        }

        bool firstCached = TryTranslateWrite(linear, supervisor, out ulong firstPhysical);
        PageMapping first = firstCached ? default : WalkPages(linear, write: true, supervisor);
        bool secondCached = TryTranslateWrite(secondLinear, supervisor, out ulong secondPhysical);
        PageMapping second = secondCached ? default : WalkPages(secondLinear, write: true, supervisor);
        // Validate both pages before committing any part of a split store.
        if (!firstCached)
            CommitWriteTranslation(linear, supervisor, first);
        if (!secondCached)
            CommitWriteTranslation(secondLinear, supervisor, second);

        WritePhysical(firstCached ? firstPhysical : first.Address, firstBytes, value);
        WritePhysical(secondCached ? secondPhysical : second.Address, secondBytes, value >> (8 * firstBytes));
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
