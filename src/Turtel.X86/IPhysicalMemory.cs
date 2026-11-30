namespace Turtel.X86;

/// <summary>Byte access to the physical bus after CPU address translation.</summary>
public interface IPhysicalMemory
{
    byte ReadByte(ulong address);
    void WriteByte(ulong address, byte value);
}
