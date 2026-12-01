namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint ProtectionEnable = 1 << 0;
    private const uint PagingEnable = 1u << 31;

    /// <summary>Starts a host-loaded program in flat, unpaged 32-bit ring 0.</summary>
    /// <remarks>The GDT must already contain accessed code and data descriptors for the two selectors.</remarks>
    public void InitializeFlatProtectedMode(
        DescriptorTable gdt, ushort codeSelector, ushort dataSelector,
        uint instructionPointer, ReadOnlySpan<uint> initialRegisters)
    {
        if (initialRegisters.Length != registers.Length)
            throw new ArgumentException("Supply all eight general registers in encoding order.", nameof(initialRegisters));

        SegmentState code = ReadBootDescriptor(gdt, codeSelector, forCode: true);
        SegmentState data = ReadBootDescriptor(gdt, dataSelector, forCode: false);
        initialRegisters.CopyTo(registers);
        Eip = instructionPointer;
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
        ClearReadTranslations();
        Cr0 = 0x6000_0010 | ProtectionEnable;
        Cr2 = Cr3 = Cr4 = 0;
        Gdtr = gdt;
        Idtr = new DescriptorTable(0, 0xffff);
        Cs = code;
        Ss = Ds = Es = Fs = Gs = data;
    }

    private SegmentState ReadBootDescriptor(DescriptorTable gdt, ushort selector, bool forCode)
    {
        if (selector == 0 || (selector & 7) != 0 || (uint)selector + 7 > gdt.Limit)
            throw new ArgumentException("The bootstrap selector must name a ring-0 descriptor in the GDT.", nameof(selector));

        uint address = unchecked(gdt.Base + selector);
        ulong descriptor = 0;
        for (int i = 0; i < 8; i++)
            descriptor |= (ulong)memory.ReadByte(unchecked(address + (uint)i)) << (8 * i);

        SegmentState segment = DecodeDescriptor(selector, descriptor);
        ushort expected = forCode ? (ushort)0xc09b : (ushort)0xc093;
        if (segment.Base != 0 || segment.Limit != uint.MaxValue || segment.Attributes != expected)
            throw new ArgumentException("The bootstrap descriptor must be a flat 32-bit ring-0 segment.", nameof(selector));
        return segment;
    }

    private static SegmentState DecodeDescriptor(ushort selector, ulong descriptor)
    {
        uint segmentBase = (uint)((descriptor >> 16) & 0x00ff_ffff) | (uint)((descriptor >> 32) & 0xff00_0000);
        uint limit = (uint)(descriptor & 0xffff) | (uint)((descriptor >> 32) & 0x000f_0000);
        ushort attributes = (ushort)((descriptor >> 40) & 0xf0ff);
        if ((attributes & 0x8000) != 0)
            limit = (limit << 12) | 0x0fff;

        return new SegmentState(selector, segmentBase, limit, attributes);
    }
}
