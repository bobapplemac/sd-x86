using System.Buffers.Binary;

namespace SDx86.Machine;

/// <summary>Single-disk primary ATA channel with a PIO task file and sector buffer.</summary>
internal sealed class AtaPioChannel
{
    private const byte Busy = 0x80;
    private const byte Ready = 0x40;
    private const byte SeekComplete = 0x10;
    private const byte DataRequest = 0x08;
    private const byte Error = 0x01;
    private const byte IdleStatus = Ready | SeekComplete;
    private const byte Abort = 0x04;
    private const byte AddressNotFound = 0x10;
    private const byte Uncorrectable = 0x40;
    private const byte InterruptDisable = 0x02;
    private const byte SoftwareReset = 0x04;
    private const int DefaultHeads = 16;
    private const int DefaultSectors = 63;

    private enum ActionAtDeadline { Reset, Command, NextRead, NextWrite }
    private enum Transfer { None, Identify, Read, Write }

    private readonly IAtaDisk disk;
    private readonly Action<bool> interruptLine;
    private readonly byte[] buffer = new byte[IAtaDisk.SectorBytes];
    private byte features;
    private byte error;
    private byte sectorCount;
    private byte sectorNumber;
    private byte cylinderLow;
    private byte cylinderHigh;
    private byte device;
    private byte control;
    private byte command;
    private byte status;
    private bool interruptPending;
    private bool interruptAsserted;
    private ulong now;
    private ActionAtDeadline nextAction;
    private Transfer transfer;
    private int bufferOffset;
    private uint currentLba;
    private int remaining;
    private int heads = DefaultHeads;
    private int sectorsPerTrack = DefaultSectors;

    public AtaPioChannel(IAtaDisk disk, Action<bool> interruptLine)
    {
        if (disk.SectorCount is 0 or > IAtaDisk.MaximumSectors)
            throw new ArgumentOutOfRangeException(nameof(disk), "ATA requires a positive LBA28 sector count.");

        this.disk = disk;
        this.interruptLine = interruptLine;
        ResetTaskFile();
    }

    public ulong? NextEvent { get; private set; }
    private bool SlaveSelected => (device & 0x10) != 0;
    private bool LbaMode => (device & 0x40) != 0;

    public void AdvanceTo(ulong tick)
    {
        if (NextEvent is ulong deadline && deadline <= tick)
        {
            now = deadline;
            NextEvent = null;
            switch (nextAction)
            {
                case ActionAtDeadline.Reset:
                    ResetTaskFile();
                    break;
                case ActionAtDeadline.Command:
                    ExecuteCommand();
                    break;
                case ActionAtDeadline.NextRead:
                    PrepareReadSector();
                    break;
                case ActionAtDeadline.NextWrite:
                    PrepareWriteSector();
                    break;
            }
        }
        now = tick;
    }

    public uint Read(ushort port, int bytes)
    {
        if (port == 0x1f0 && bytes is 2 or 4)
        {
            uint low = ReadWord();
            return bytes == 2 ? low : low | ((uint)ReadWord() << 16);
        }
        if (bytes != 1)
            return bytes == 2 ? ushort.MaxValue : uint.MaxValue;
        if (SlaveSelected)
            return 0;
        if (port == 0x1f7)
            SetInterrupt(false);
        return port switch
        {
            0x1f1 => error,
            0x1f2 => sectorCount,
            0x1f3 => sectorNumber,
            0x1f4 => cylinderLow,
            0x1f5 => cylinderHigh,
            0x1f6 => device,
            0x1f7 or 0x3f6 => status,
            _ => byte.MaxValue,
        };
    }

    public void Write(ushort port, int bytes, uint value)
    {
        if (port == 0x1f0 && bytes is 2 or 4)
        {
            WriteWord((ushort)value);
            if (bytes == 4)
                WriteWord((ushort)(value >> 16));
            return;
        }
        if (bytes != 1)
            return;

        byte data = (byte)value;
        if (port == 0x3f6)
        {
            WriteControl(data);
            return;
        }
        if ((status & (Busy | DataRequest)) != 0)
            return;
        if (port == 0x1f6)
        {
            device = (byte)(0xa0 | (data & 0x5f));
            return;
        }
        if (SlaveSelected)
            return;
        switch (port)
        {
            case 0x1f1: features = data; break;
            case 0x1f2: sectorCount = data; break;
            case 0x1f3: sectorNumber = data; break;
            case 0x1f4: cylinderLow = data; break;
            case 0x1f5: cylinderHigh = data; break;
            case 0x1f7:
                command = data;
                SetInterrupt(false);
                Schedule(ActionAtDeadline.Command);
                break;
        }
    }

    private void WriteControl(byte value)
    {
        bool wasReset = (control & SoftwareReset) != 0;
        control = (byte)(value & (SoftwareReset | InterruptDisable));
        if ((control & SoftwareReset) != 0)
        {
            NextEvent = null;
            transfer = Transfer.None;
            status = Busy;
            SetInterrupt(false);
        }
        else if (wasReset)
        {
            Schedule(ActionAtDeadline.Reset);
        }
        UpdateInterruptLine();
    }

    private void ResetTaskFile()
    {
        features = 0;
        error = 1; // Successful diagnostics.
        sectorCount = sectorNumber = 1;
        cylinderLow = cylinderHigh = 0; // ATA rather than packet signature.
        device = 0xa0;
        heads = DefaultHeads;
        sectorsPerTrack = DefaultSectors;
        transfer = Transfer.None;
        status = IdleStatus;
        SetInterrupt(false);
    }

    private void Schedule(ActionAtDeadline action)
    {
        status = Busy;
        nextAction = action;
        NextEvent = checked(now + 1);
    }

    private void ExecuteCommand()
    {
        error = 0;
        switch (command)
        {
            case 0xec: // IDENTIFY DEVICE
                PrepareIdentify();
                break;
            case 0x20 or 0x30: // READ / WRITE SECTORS
                BeginSectorTransfer(read: command == 0x20);
                break;
            case 0x90: // EXECUTE DEVICE DIAGNOSTIC
                ResetTaskFile();
                SetInterrupt(true);
                break;
            case 0x91: // INITIALIZE DEVICE PARAMETERS
                if (sectorCount == 0)
                {
                    Fail(Abort);
                    break;
                }
                heads = (device & 15) + 1;
                sectorsPerTrack = sectorCount;
                Complete(interrupt: true);
                break;
            case 0xe7: // FLUSH CACHE
                try
                {
                    disk.Flush();
                    Complete(interrupt: true);
                }
                catch (IOException)
                {
                    Fail(Abort);
                }
                break;
            case 0xef: // SET FEATURES, PIO transfer mode
                if (features == 3 && sectorCount is 0 or 1 or >= 0x08 and <= 0x0c)
                    Complete(interrupt: true);
                else
                    Fail(Abort);
                break;
            default:
                Fail(Abort);
                break;
        }
    }

    private void BeginSectorTransfer(bool read)
    {
        if (LbaMode)
        {
            currentLba = ((uint)(device & 15) << 24) | ((uint)cylinderHigh << 16) |
                         ((uint)cylinderLow << 8) | sectorNumber;
        }
        else
        {
            int head = device & 15;
            int cylinder = (cylinderHigh << 8) | cylinderLow;
            if (head >= heads || sectorNumber == 0 || sectorNumber > sectorsPerTrack)
            {
                Fail(AddressNotFound);
                return;
            }
            currentLba = (uint)((cylinder * heads + head) * sectorsPerTrack + sectorNumber - 1);
        }

        remaining = sectorCount == 0 ? 256 : sectorCount;
        transfer = read ? Transfer.Read : Transfer.Write;
        if (read)
            PrepareReadSector();
        else
            PrepareWriteSector(interrupt: false);
    }

    private void PrepareReadSector()
    {
        if (currentLba >= disk.SectorCount)
        {
            Fail(AddressNotFound);
            return;
        }
        try
        {
            disk.ReadSector(currentLba, buffer);
            StartDataRequest(interrupt: true);
        }
        catch (IOException)
        {
            Fail(Uncorrectable);
        }
    }

    private void PrepareWriteSector(bool interrupt = true)
    {
        if (currentLba >= disk.SectorCount)
            Fail(AddressNotFound);
        else
            StartDataRequest(interrupt);
    }

    private void StartDataRequest(bool interrupt)
    {
        bufferOffset = 0;
        status = IdleStatus | DataRequest;
        if (interrupt)
            SetInterrupt(true);
    }

    private ushort ReadWord()
    {
        if (SlaveSelected || (status & DataRequest) == 0 || transfer is not (Transfer.Identify or Transfer.Read))
            return ushort.MaxValue;

        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(bufferOffset));
        bufferOffset += 2;
        if (bufferOffset == buffer.Length)
        {
            if (transfer == Transfer.Identify)
                Complete(interrupt: false);
            else
                FinishSector(read: true);
        }
        return value;
    }

    private void WriteWord(ushort value)
    {
        if (SlaveSelected || (status & DataRequest) == 0 || transfer != Transfer.Write)
            return;

        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(bufferOffset), value);
        bufferOffset += 2;
        if (bufferOffset != buffer.Length)
            return;

        try
        {
            disk.WriteSector(currentLba, buffer);
            FinishSector(read: false);
        }
        catch (IOException)
        {
            Fail(Abort);
        }
    }

    private void FinishSector(bool read)
    {
        remaining--;
        sectorCount = (byte)remaining;
        if (remaining == 0)
        {
            Complete(interrupt: !read);
            return;
        }

        currentLba++;
        if (LbaMode)
        {
            device = (byte)(((uint)device & 0xf0) | ((currentLba >> 24) & 15));
            cylinderHigh = (byte)(currentLba >> 16);
            cylinderLow = (byte)(currentLba >> 8);
            sectorNumber = (byte)currentLba;
        }
        else
        {
            uint track = currentLba / (uint)sectorsPerTrack;
            uint cylinder = track / (uint)heads;
            device = (byte)(((uint)device & 0xf0) | (track % (uint)heads));
            cylinderHigh = (byte)(cylinder >> 8);
            cylinderLow = (byte)cylinder;
            sectorNumber = (byte)(currentLba % (uint)sectorsPerTrack + 1);
        }
        Schedule(read ? ActionAtDeadline.NextRead : ActionAtDeadline.NextWrite);
    }

    private void PrepareIdentify()
    {
        Array.Clear(buffer);
        int cylinders = CylinderCount(DefaultHeads, DefaultSectors);
        int currentCylinders = CylinderCount(heads, sectorsPerTrack);
        uint currentCapacity = (uint)(currentCylinders * heads * sectorsPerTrack);
        SetIdentifyWord(0, 0x0040); // Fixed disk.
        SetIdentifyWord(1, (ushort)cylinders);
        SetIdentifyWord(3, DefaultHeads);
        SetIdentifyWord(6, DefaultSectors);
        SetIdentifyString(10, 10, "SDX860001");
        SetIdentifyString(23, 4, "1.0");
        SetIdentifyString(27, 20, "SD-X86 ATA PIO Disk");
        SetIdentifyWord(49, 0x0a00); // LBA and IORDY.
        SetIdentifyWord(53, 3); // CHS and advanced PIO timing fields are valid.
        SetIdentifyWord(54, (ushort)currentCylinders);
        SetIdentifyWord(55, (ushort)heads);
        SetIdentifyWord(56, (ushort)sectorsPerTrack);
        SetIdentifyWord(57, (ushort)currentCapacity);
        SetIdentifyWord(58, (ushort)(currentCapacity >> 16));
        SetIdentifyWord(60, (ushort)disk.SectorCount);
        SetIdentifyWord(61, (ushort)(disk.SectorCount >> 16));
        SetIdentifyWord(64, 3);
        SetIdentifyWord(67, 240);
        SetIdentifyWord(68, 120);
        SetIdentifyWord(80, 1 << 6);
        SetIdentifyWord(83, 0x5000); // Valid, FLUSH CACHE.
        SetIdentifyWord(84, 0x4000);
        SetIdentifyWord(86, 0x1000);
        SetIdentifyWord(87, 0x4000);
        transfer = Transfer.Identify;
        StartDataRequest(interrupt: true);
    }

    private int CylinderCount(int headCount, int trackSectors) =>
        (int)Math.Clamp(disk.SectorCount / (uint)(headCount * trackSectors), 1, 16_383);

    private void SetIdentifyWord(int index, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(index * 2), value);

    private void SetIdentifyString(int firstWord, int words, string value)
    {
        for (int index = 0; index < words * 2; index++)
            buffer[(firstWord * 2 + index) ^ 1] = index < value.Length ? (byte)value[index] : (byte)' ';
    }

    private void Complete(bool interrupt)
    {
        transfer = Transfer.None;
        status = IdleStatus;
        if (interrupt)
            SetInterrupt(true);
    }

    private void Fail(byte reason)
    {
        error = reason;
        transfer = Transfer.None;
        status = IdleStatus | Error;
        SetInterrupt(true);
    }

    private void SetInterrupt(bool pending)
    {
        interruptPending = pending;
        UpdateInterruptLine();
    }

    private void UpdateInterruptLine()
    {
        bool asserted = interruptPending && (control & InterruptDisable) == 0;
        if (interruptAsserted != asserted)
        {
            interruptAsserted = asserted;
            interruptLine(asserted);
        }
    }
}
