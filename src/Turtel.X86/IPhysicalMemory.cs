namespace Turtel.X86;

/// <summary>Physical bus access after CPU address translation.</summary>
public interface IPhysicalMemory
{
    byte ReadByte(ulong address);
    void WriteByte(ulong address, byte value);

    /// <summary>Whether physical reads and address decoding are stable during one instruction fetch.</summary>
    /// <remarks>Opt in only when reads have no bus side effects and external changes occur between instructions.</remarks>
    bool HasStableInstructionReads => false;

    /// <summary>Tries to read an aligned four- or eight-byte little-endian value from ordinary memory.</summary>
    /// <remarks>Return false without any bus effects when individual byte accesses are required.</remarks>
    bool TryReadAligned(ulong address, int bytes, out ulong value)
    {
        value = 0;
        return false;
    }
}
