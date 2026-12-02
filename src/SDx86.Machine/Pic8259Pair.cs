namespace SDx86.Machine;

/// <summary>Two 8259A controllers wired as an AT master and slave on IRQ2.</summary>
public sealed class Pic8259Pair
{
    private const int CascadeInput = 2;
    private readonly Pic8259 master = new(vectorBase: 0x08, cascade: 1 << CascadeInput, master: true);
    private readonly Pic8259 slave = new(vectorBase: 0x70, cascade: CascadeInput, master: false);

    public bool InterruptPending => master.PendingInput >= 0;

    public void SetIrq(int irq, bool asserted)
    {
        if ((uint)irq >= 16 || irq == CascadeInput)
            throw new ArgumentOutOfRangeException(nameof(irq), "Use IRQ 0–15 excluding the internal cascade input IRQ2.");

        if (irq < 8)
            master.SetInput(irq, asserted);
        else
            slave.SetInput(irq - 8, asserted);
        UpdateCascade();
    }

    public byte ReadPort(ushort port)
    {
        Pic8259 chip = SelectChip(port);
        byte value = chip.Read(dataPort: (port & 1) != 0);
        UpdateCascade();
        return value;
    }

    public void WritePort(ushort port, byte value)
    {
        Pic8259 chip = SelectChip(port);
        if ((port & 1) != 0)
            chip.WriteData(value);
        else
            chip.WriteCommand(value);
        UpdateCascade();
    }

    public byte Acknowledge()
    {
        int input = master.Acknowledge();
        if (input != CascadeInput || !master.UsesCascadeInput(CascadeInput) || !slave.HasCascadeId(CascadeInput))
            return master.VectorFor(input);

        // Acknowledge takes the slave INT output low before another request can assert it.
        master.SetInput(CascadeInput, false);
        int slaveInput = slave.Acknowledge();
        UpdateCascade();
        return slave.VectorFor(slaveInput);
    }

    private void UpdateCascade() => master.SetInput(CascadeInput, slave.PendingInput >= 0);

    private Pic8259 SelectChip(ushort port) => port switch
    {
        0x20 or 0x21 => master,
        0xa0 or 0xa1 => slave,
        _ => throw new ArgumentOutOfRangeException(nameof(port))
    };
}

internal sealed class Pic8259
{
    private readonly bool master;
    private byte vectorBase;
    private byte cascade;
    private byte mask = 0xff;
    private byte requests;
    private byte inService;
    private byte inputLevels;
    private int firstPriority;
    private int initializationWord;
    private bool single;
    private bool needsIcw4;
    private bool x86Mode = true;
    private bool levelTriggered;
    private bool autoEoi;
    private bool autoRotate;
    private bool specialMask;
    private bool specialFullyNested;
    private bool readInService;
    private bool poll;
    private int polledInput;

    public Pic8259(byte vectorBase, byte cascade, bool master)
    {
        this.vectorBase = vectorBase;
        this.cascade = cascade;
        this.master = master;
    }

    public int PendingInput
    {
        get
        {
            if (initializationWord != 0)
                return -1;

            int input = HighestPriority((byte)(requests & ~mask));
            if (input < 0)
                return -1;

            byte active = BlockingInService;
            if (master && specialFullyNested && UsesCascadeInput(input))
                active &= (byte)~(1 << input);

            int blockedBy = HighestPriority(active);
            if (blockedBy >= 0 && PriorityPosition(input) >= PriorityPosition(blockedBy))
                return -1;
            return input;
        }
    }

    private byte BlockingInService => specialMask ? (byte)(inService & ~mask) : inService;

    public bool UsesCascadeInput(int input) => !single && (cascade & (1 << input)) != 0;

    public bool HasCascadeId(int input) => !single && (cascade & 7) == input;

    public byte VectorFor(int input) => (byte)(vectorBase + input);

    public void SetInput(int input, bool asserted)
    {
        byte bit = (byte)(1 << input);
        bool rising = asserted && (inputLevels & bit) == 0;
        if (asserted)
            inputLevels |= bit;
        else
            inputLevels &= (byte)~bit;

        if (levelTriggered)
            requests = inputLevels;
        else if (rising)
            requests |= bit;
    }

    public int Acknowledge()
    {
        if (!x86Mode)
            throw new NotSupportedException("The board PIC supports the 8086 interrupt vector format.");

        int input = PendingInput;
        if (input < 0)
            return 7; // Spurious vector, with no ISR bit set.
        Accept(input);
        return input;
    }

    private void Accept(int input)
    {
        byte bit = (byte)(1 << input);
        if (!levelTriggered)
            requests &= (byte)~bit;
        if (!autoEoi)
            inService |= bit;
        else if (autoRotate)
            firstPriority = (input + 1) & 7;
    }

    public byte Read(bool dataPort)
    {
        if (poll)
        {
            poll = false;
            if (polledInput < 0)
                return 0;
            Accept(polledInput);
            return (byte)(0x80 | polledInput);
        }

        if (dataPort)
            return mask;
        return readInService ? inService : requests;
    }

    public void WriteData(byte value)
    {
        switch (initializationWord)
        {
            case 0: // OCW1
                mask = value;
                break;
            case 2: // ICW2
                vectorBase = (byte)(value & 0xf8);
                initializationWord = single ? (needsIcw4 ? 4 : 0) : 3;
                break;
            case 3: // ICW3
                cascade = value;
                initializationWord = needsIcw4 ? 4 : 0;
                break;
            case 4: // ICW4
                x86Mode = (value & 1) != 0;
                autoEoi = (value & 2) != 0;
                specialFullyNested = (value & 0x10) != 0;
                initializationWord = 0;
                break;
        }
    }

    public void WriteCommand(byte value)
    {
        if ((value & 0x10) != 0) // ICW1
        {
            BeginInitialization(value);
            return;
        }

        if ((value & 8) != 0) // OCW3
        {
            if ((value & 2) != 0)
                readInService = (value & 1) != 0;
            if ((value & 0x40) != 0)
                specialMask = (value & 0x20) != 0;
            if ((value & 4) != 0)
            {
                poll = true;
                polledInput = PendingInput;
            }
            return;
        }

        int input = value & 7; // OCW2
        switch (value >> 5)
        {
            case 0: autoRotate = false; break;
            case 1: EndService(HighestPriority(BlockingInService), rotate: false); break;
            case 2: break; // No operation.
            case 3: EndService(input, rotate: false); break;
            case 4: autoRotate = true; break;
            case 5: EndService(HighestPriority(BlockingInService), rotate: true); break;
            case 6: firstPriority = (input + 1) & 7; break;
            case 7: EndService(input, rotate: true); break;
        }
    }

    private void BeginInitialization(byte value)
    {
        initializationWord = 2;
        needsIcw4 = (value & 1) != 0;
        single = (value & 2) != 0;
        levelTriggered = (value & 8) != 0;
        requests = levelTriggered ? inputLevels : (byte)0;
        inService = mask = 0;
        firstPriority = 0;
        x86Mode = false;
        autoEoi = autoRotate = specialMask = specialFullyNested = readInService = poll = false;
    }

    private void EndService(int input, bool rotate)
    {
        if (input < 0)
            return;
        inService &= (byte)~(1 << input);
        if (rotate)
            firstPriority = (input + 1) & 7;
    }

    private int HighestPriority(byte bits)
    {
        if (bits == 0)
            return -1;

        for (int position = 0; position < 8; position++)
        {
            int input = (firstPriority + position) & 7;
            if ((bits & (1 << input)) != 0)
                return input;
        }

        return -1;
    }

    private int PriorityPosition(int input) => (input - firstPriority) & 7;
}
