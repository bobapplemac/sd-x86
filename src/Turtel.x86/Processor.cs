namespace Turtel.x86;

public sealed partial class Processor
{
    private const uint Signature = 0x0610;

    // General-register encodings are shared by opcode and ModR/M register fields.
    private const int EaxRegister = 0;
    private const int EcxRegister = 1;
    private const int EdxRegister = 2;
    private const int EbxRegister = 3;
    private const int EspRegister = 4;
    private const int EbpRegister = 5;
    private const int EsiRegister = 6;
    private const int EdiRegister = 7;
    private const ushort DefaultOperandAndAddressSize32 = 1 << 14; // CS.D

    private readonly IPhysicalMemory memory;
    private readonly bool hasStableInstructionReads;
    private readonly IPortBus? ports;
    private readonly uint[] registers = new uint[8];

    public Processor(IPhysicalMemory memory, IPortBus? ports = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        this.memory = memory;
        hasStableInstructionReads = memory.HasStableInstructionReads;
        if (memory.SupportsReadTranslationCache)
        {
            readTranslations = new PageTranslation[TranslationCount];
            if (memory.SupportsWriteTranslationCache)
                writeTranslations = new PageTranslation[TranslationCount];
        }
        this.ports = ports;
        Reset();
    }

    public ReadOnlySpan<uint> GeneralRegisters => registers;
    public uint Eip { get; private set; }
    public uint EFlags { get; private set; }
    public uint Cr0 { get; private set; }
    public uint Cr2 { get; private set; }
    public uint Cr3 { get; private set; }
    public uint Cr4 { get; private set; }
    public SegmentState Cs { get; private set; }
    public SegmentState Ss { get; private set; }
    public SegmentState Ds { get; private set; }
    public SegmentState Es { get; private set; }
    public SegmentState Fs { get; private set; }
    public SegmentState Gs { get; private set; }
    public DescriptorTable Gdtr { get; private set; }
    public DescriptorTable Idtr { get; private set; }
    public uint InstructionLinearAddress => unchecked(Cs.Base + Eip);

    public void Reset()
    {
        Array.Clear(registers);
        registers[EdxRegister] = Signature;
        Eip = 0xfff0;
        EFlags = 2;
        Halted = false;
        Shutdown = false;
        pendingString = null;
        TimeStampCounter = 0;
        ResetInterruptState();
        ResetTaskRegisters();
        ResetDebugRegisters();
        ResetFloatingPoint();
        Array.Clear(directoryPointers);
        ClearTranslations();
        Cr0 = 0x6000_0010;
        Cr2 = Cr3 = Cr4 = 0;

        Cs = new SegmentState(0xf000, 0xffff_0000, 0xffff, 0x93);
        Ss = Ds = Es = Fs = Gs = new SegmentState(0, 0, 0xffff, 0x93);
        Gdtr = Idtr = new DescriptorTable(0, 0xffff);
    }
}

/// <summary>A segment selector and the cached base, expanded byte limit, and descriptor attributes.</summary>
public readonly record struct SegmentState(ushort Selector, uint Base, uint Limit, ushort Attributes);

public readonly record struct DescriptorTable(uint Base, ushort Limit);
