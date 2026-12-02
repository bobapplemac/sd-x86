using SDx86.Machine;

namespace SDx86.Host;

internal sealed class RawDiskImage : IAtaDisk, IDisposable
{
    private readonly FileStream stream;

    private RawDiskImage(FileStream stream, uint sectors)
    {
        this.stream = stream;
        SectorCount = sectors;
    }

    public uint SectorCount { get; }

    public static RawDiskImage Open(string path)
    {
        string fullPath = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows() &&
            (fullPath.StartsWith(@"\\.\", StringComparison.Ordinal) ||
             fullPath.StartsWith(@"\\?\", StringComparison.Ordinal)))
            throw new ArgumentException("The disk image must be an ordinary file path.", nameof(path));

        var file = new FileInfo(fullPath);
        if (!file.Exists)
            throw new FileNotFoundException("The raw disk image was not found.", fullPath);
        if ((file.Attributes & (FileAttributes.Device | FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new ArgumentException("The disk image must be an ordinary file.", nameof(path));

        long length = file.Length;
        if (length <= 0 || length % IAtaDisk.SectorBytes != 0 ||
            length / IAtaDisk.SectorBytes > IAtaDisk.MaximumSectors)
            throw new ArgumentException("The raw image must contain a positive whole number of LBA28 sectors.", nameof(path));

        FileStream stream = file.Open(FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (!stream.CanSeek || stream.Length != length)
                throw new IOException("The raw image changed during open or is not seekable.");
            return new RawDiskImage(stream, (uint)(length / IAtaDisk.SectorBytes));
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public void ReadSector(uint lba, Span<byte> destination)
    {
        SeekToSector(lba, destination.Length);
        stream.ReadExactly(destination);
    }

    public void WriteSector(uint lba, ReadOnlySpan<byte> source)
    {
        SeekToSector(lba, source.Length);
        stream.Write(source);
    }

    public void Flush() => stream.Flush(flushToDisk: true);
    public void Dispose() => stream.Dispose();

    private void SeekToSector(uint lba, int length)
    {
        if (lba >= SectorCount || length != IAtaDisk.SectorBytes)
            throw new ArgumentOutOfRangeException(nameof(lba), "A complete in-range sector is required.");
        stream.Position = (long)lba * IAtaDisk.SectorBytes;
    }
}
