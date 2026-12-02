namespace SDx86.Machine;

/// <summary>Sector storage supplied by the host to the primary ATA channel.</summary>
public interface IAtaDisk
{
    public const int SectorBytes = 512;
    public const uint MaximumSectors = 1u << 28;

    uint SectorCount { get; }
    void ReadSector(uint lba, Span<byte> destination);
    void WriteSector(uint lba, ReadOnlySpan<byte> source);
    void Flush();
}
