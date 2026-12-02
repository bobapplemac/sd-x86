using System.Buffers.Binary;
using System.Text;
using SDx86.Machine;

internal static class AtaChecks
{
    public static void ResetIdentifyAndIrqAcknowledgment()
    {
        var disk = new MemoryDisk(4096);
        var machine = new AtMachine(2, disk: disk);
        AtPortBus ports = machine.Ports;
        InitializePic(ports);

        ports.Write(0x1f6, 1, 0xb0);
        Equal(0, ports.Read(0x1f7, 1));
        ports.Write(0x3f6, 1, 6); // SRST and nIEN
        ports.AdvanceTo(1);
        ports.Write(0x3f6, 1, 2);
        ports.AdvanceTo(2);
        Equal(1, ports.Read(0x1f1, 1));
        Equal(1, ports.Read(0x1f2, 1));
        Equal(1, ports.Read(0x1f3, 1));
        Equal(0, ports.Read(0x1f4, 1));
        Equal(0, ports.Read(0x1f5, 1));
        Equal(0xa0, ports.Read(0x1f6, 1));

        ports.Write(0x1f7, 1, 0xec);
        Equal(0x80, ports.Read(0x3f6, 1));
        ports.AdvanceTo(3);
        Equal(0x58, ports.Read(0x3f6, 1));
        Require(!ports.Pic.InterruptPending, "nIEN must hold the disk interrupt off.");
        ports.Write(0x3f6, 1, 0);
        Require(ports.Pic.InterruptPending, "Alternate status must leave the disk interrupt pending.");
        AcknowledgeDiskInterrupt(ports);
        Equal(0x58, ports.Read(0x1f7, 1));
        ports.Write(0x3f6, 1, 2);
        ports.Write(0x3f6, 1, 0);
        Require(!ports.Pic.InterruptPending, "Reading status must clear the disk's interrupt latch.");

        Span<ushort> identify = stackalloc ushort[256];
        for (int word = 0; word < identify.Length; word++)
            identify[word] = (ushort)ports.Read(0x1f0, 2);
        Equal(0x0040, identify[0]);
        Equal(16, identify[3]);
        Equal(63, identify[6]);
        Equal(0x0200, (uint)(identify[49] & 0x0300)); // LBA present, DMA absent
        Equal(disk.SectorCount, (uint)identify[60] | ((uint)identify[61] << 16));
        Equal(0x1000, (uint)(identify[83] & 0x3000)); // FLUSH CACHE present, LBA48 absent
        Equal(0x50, ports.Read(0x1f7, 1));
        Equal(0xffff, ports.Read(0x1f0, 2));
    }

    public static void SectorTransfersAndChsRollover()
    {
        var disk = new MemoryDisk(256);
        var ports = new AtPortBus(new BoardMemory(2), disk: disk);
        InitializePic(ports);
        SelectLba(ports, 62, 2);
        ports.Write(0x1f7, 1, 0x30);
        ports.AdvanceTo(1);
        Equal(0x58, ports.Read(0x3f6, 1));
        Require(!ports.Pic.InterruptPending, "The first write buffer is available without raising IRQ14.");
        for (uint word = 0; word < 128; word++)
            ports.Write(0x1f0, 4, 0x12340000 | word);
        Equal(0x80, ports.Read(0x3f6, 1));
        ports.AdvanceTo(2);
        AcknowledgeDiskInterrupt(ports);
        Equal(0x58, ports.Read(0x1f7, 1));
        Equal(1, ports.Read(0x1f2, 1));
        Equal(63, ports.Read(0x1f3, 1));
        for (uint word = 0; word < 256; word++)
            ports.Write(0x1f0, 2, 0x2000 | word);
        AcknowledgeDiskInterrupt(ports);
        Equal(0x50, ports.Read(0x1f7, 1));
        Equal(0, ports.Read(0x1f2, 1));

        ports.Write(0x1f7, 1, 0xe7);
        ports.AdvanceTo(3);
        Equal(1, disk.FlushCount);
        AcknowledgeDiskInterrupt(ports);
        ports.Read(0x1f7, 1);

        // CHS sector 63 of head 0 is LBA 62. The next sector is head 1, sector 1.
        ports.Write(0x1f6, 1, 0xa0);
        ports.Write(0x1f2, 1, 2);
        ports.Write(0x1f3, 1, 63);
        ports.Write(0x1f7, 1, 0x20);
        ports.AdvanceTo(4);
        AcknowledgeDiskInterrupt(ports);
        Equal(0x58, ports.Read(0x1f7, 1));
        for (uint word = 0; word < 128; word++)
            Equal(0x12340000 | word, ports.Read(0x1f0, 4));
        ports.AdvanceTo(5);
        AcknowledgeDiskInterrupt(ports);
        Equal(0x58, ports.Read(0x1f7, 1));
        Equal(1, ports.Read(0x1f3, 1));
        Equal(0xa1, ports.Read(0x1f6, 1));
        for (uint word = 0; word < 256; word++)
            Equal(0x2000 | word, ports.Read(0x1f0, 2));
        Equal(0x50, ports.Read(0x1f7, 1));
        Require(!ports.Pic.InterruptPending, "The final read data word must not raise a second interrupt.");
    }

    public static void InvalidAddressAndHostFailure()
    {
        var disk = new MemoryDisk(4);
        var ports = new AtPortBus(new BoardMemory(2), disk: disk);
        SelectLba(ports, 4, 1);
        ports.Write(0x1f7, 1, 0x20);
        ports.AdvanceTo(1);
        Equal(0x51, ports.Read(0x1f7, 1));
        Equal(0x10, ports.Read(0x1f1, 1));
        Equal(0xffff, ports.Read(0x1f0, 2));

        disk.FailRead = true;
        SelectLba(ports, 0, 1);
        ports.Write(0x1f7, 1, 0x20);
        ports.AdvanceTo(2);
        Equal(0x51, ports.Read(0x1f7, 1));
        Equal(0x40, ports.Read(0x1f1, 1));
        disk.FailRead = false;
        ports.Write(0x1f7, 1, 0xc8); // Unadvertised DMA command
        ports.AdvanceTo(3);
        Equal(0x51, ports.Read(0x1f7, 1));
        Equal(4, ports.Read(0x1f1, 1));

        SelectLba(ports, 0, 1);
        ports.Write(0x1f7, 1, 0x30);
        ports.AdvanceTo(4);
        ports.Write(0x1f0, 2, 0x1122);
        ports.Write(0x3f6, 1, 4);
        ports.Write(0x3f6, 1, 0);
        ports.AdvanceTo(5);
        Equal(0x50, ports.Read(0x1f7, 1));
        Span<byte> sector = stackalloc byte[512];
        disk.ReadSector(0, sector);
        Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(sector));
    }

    public static void SecondSectorReadFailureKeepsTaskFile()
    {
        var disk = new MemoryDisk(4);
        var ports = new AtPortBus(new BoardMemory(2), disk: disk);
        InitializePic(ports);
        SelectLba(ports, 1, 2);
        ports.Write(0x1f7, 1, 0x20);
        ports.AdvanceTo(1);
        AcknowledgeDiskInterrupt(ports);
        Equal(0x58, ports.Read(0x1f7, 1));
        disk.FailRead = true;
        for (int word = 0; word < 256; word++)
            Equal(0, ports.Read(0x1f0, 2));
        Equal(0x80, ports.Read(0x3f6, 1));
        ports.AdvanceTo(2);
        Equal(0x51, ports.Read(0x3f6, 1));
        Require(ports.Pic.InterruptPending, "Alternate Status must preserve the error interrupt.");
        Equal(1, ports.Read(0x1f2, 1)); // One untransferred sector.
        Equal(2, ports.Read(0x1f3, 1)); // The failing LBA.
        Equal(0x40, ports.Read(0x1f1, 1));
        AcknowledgeDiskInterrupt(ports);
        Equal(0x51, ports.Read(0x1f7, 1));
        ports.Write(0x3f6, 1, 2);
        ports.Write(0x3f6, 1, 0);
        Require(!ports.Pic.InterruptPending, "Status must retire the error interrupt latch.");
    }

    public static void BiosReportsPartialExtendedRead(string biosPath, string diskPath)
    {
        byte[] image = File.ReadAllBytes(diskPath);
        const int sectorBytes = IAtaDisk.SectorBytes;
        Require(image.Length == 8 * sectorBytes, "The BIOS service fixture must contain eight sectors.");
        var disk = new MemoryDisk(8) { ReadErrorLba = 7, SuccessfulReadsBeforeError = 2 };
        for (uint sector = 0; sector < disk.SectorCount; sector++)
            disk.WriteSector(sector, image.AsSpan((int)sector * sectorBytes, sectorBytes));

        var machine = new AtMachine(48, File.ReadAllBytes(biosPath), disk: disk);
        var line = new StringBuilder();
        for (int step = 0; step < 5_000_000 && machine.Advance(); step++)
        {
            while (machine.Ports.TryReadSerialOutput(out byte output))
            {
                if (output != '\n')
                {
                    line.Append((char)output);
                    continue;
                }

                string message = line.ToString().TrimEnd('\r');
                Require(!message.StartsWith("FAIL BIOS service", StringComparison.Ordinal), message);
                if (message == "PASS BIOS partial EDD read")
                {
                    Require(disk.InjectedReadErrors == 1, "The BIOS fixture must exercise the injected sector error.");
                    Console.WriteLine(message);
                    return;
                }
                line.Clear();
            }
        }
        throw new InvalidOperationException("The BIOS partial-read fixture did not reach its serial result.");
    }

    private static void SelectLba(AtPortBus ports, uint lba, byte count)
    {
        ports.Write(0x1f6, 1, 0xe0 | (lba >> 24));
        ports.Write(0x1f2, 1, count);
        ports.Write(0x1f3, 1, (byte)lba);
        ports.Write(0x1f4, 1, (byte)(lba >> 8));
        ports.Write(0x1f5, 1, (byte)(lba >> 16));
    }

    private static void InitializePic(AtPortBus ports)
    {
        ports.Write(0x20, 1, 0x11);
        ports.Write(0xa0, 1, 0x11);
        ports.Write(0x21, 1, 0x20);
        ports.Write(0xa1, 1, 0x28);
        ports.Write(0x21, 1, 4);
        ports.Write(0xa1, 1, 2);
        ports.Write(0x21, 1, 1);
        ports.Write(0xa1, 1, 1);
        ports.Write(0x21, 1, 0xfb);
        ports.Write(0xa1, 1, 0xbf);
    }

    private static void AcknowledgeDiskInterrupt(AtPortBus ports)
    {
        Equal(0x2e, ports.Pic.Acknowledge());
        ports.Write(0xa0, 1, 0x20);
        ports.Write(0x20, 1, 0x20);
    }

    private static void Equal(uint expected, uint actual) =>
        Require(actual == expected, $"Expected {expected:X}, observed {actual:X}.");

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class MemoryDisk(uint sectors) : IAtaDisk
    {
        private readonly byte[] bytes = new byte[sectors * IAtaDisk.SectorBytes];
        public uint SectorCount => sectors;
        public uint FlushCount { get; private set; }
        public bool FailRead { get; set; }
        public uint? ReadErrorLba { get; init; }
        public int SuccessfulReadsBeforeError { get; set; }
        public int InjectedReadErrors { get; private set; }

        public void ReadSector(uint lba, Span<byte> destination)
        {
            if (FailRead)
                throw new IOException("Injected sector read error.");
            if (lba == ReadErrorLba && SuccessfulReadsBeforeError-- == 0)
            {
                InjectedReadErrors++;
                throw new IOException("Injected read failure after successful transfers.");
            }
            bytes.AsSpan((int)lba * IAtaDisk.SectorBytes, IAtaDisk.SectorBytes).CopyTo(destination);
        }

        public void WriteSector(uint lba, ReadOnlySpan<byte> source) =>
            source.CopyTo(bytes.AsSpan((int)lba * IAtaDisk.SectorBytes, IAtaDisk.SectorBytes));

        public void Flush() => FlushCount++;
    }
}
