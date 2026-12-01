namespace Turtel.X86;

/// <summary>Physical bus access after CPU address translation.</summary>
public interface IPhysicalMemory
{
    byte ReadByte(ulong address);
    void WriteByte(ulong address, byte value);

    /// <summary>Whether physical reads and address decoding are stable during one instruction fetch.</summary>
    /// <remarks>Opt in only when reads have no bus side effects and external changes occur between instructions.</remarks>
    bool HasStableInstructionReads => false;

    /// <summary>Whether page-table reads can be reused across instructions until CPU invalidation.</summary>
    /// <remarks>
    /// Paging-structure reads must have no bus side effects. Physical decoding changes must occur
    /// between instructions and change <see cref="AddressMappingVersion"/>.
    /// </remarks>
    bool SupportsReadTranslationCache => false;

    /// <summary>Whether a successful write translation and its dirty state can be reused until CPU invalidation.</summary>
    /// <remarks>Requires read translation caching. Repeating a paging-entry dirty-bit update must have no bus side effects.</remarks>
    bool SupportsWriteTranslationCache => false;

    /// <summary>Changes when physical address decoding changes, such as an A20 transition.</summary>
    /// <remarks>Ordinary writes to RAM, including paging structures, do not change this version.</remarks>
    ulong AddressMappingVersion => 0;

    /// <summary>Tries to read an aligned four- or eight-byte little-endian value from ordinary memory.</summary>
    /// <remarks>Return false without any bus effects when individual byte accesses are required.</remarks>
    bool TryReadAligned(ulong address, int bytes, out ulong value)
    {
        value = 0;
        return false;
    }

    /// <summary>Tries to write an aligned four- or eight-byte little-endian value to ordinary memory.</summary>
    /// <remarks>Return false without any bus effects when individual byte writes are required.</remarks>
    bool TryWriteAligned(ulong address, int bytes, ulong value) => false;
}
