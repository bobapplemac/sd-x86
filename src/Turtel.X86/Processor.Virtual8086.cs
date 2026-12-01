namespace Turtel.X86;

public sealed partial class Processor
{
    private bool InVirtual8086Mode => (EFlags & Virtual8086) != 0;

    private static SegmentState Virtual8086Segment(ushort selector) =>
        new(selector, (uint)selector << 4, 0xffff, 0xf3);

    private void CheckVirtual8086Iopl()
    {
        if (InVirtual8086Mode && (EFlags & 0x3000) != 0x3000)
            throw new CpuFault(13, 0, "This instruction requires IOPL 3 in virtual-8086 mode.");
    }

    private uint EnterVirtual8086FromIret(uint offset, ushort selector, uint flags)
    {
        RequireSegmentRange(0xffff, offset, 1);
        uint pointer = ReadStack(4, 12);
        ushort stack = (ushort)ReadStack(4, 16);
        ushort es = (ushort)ReadStack(4, 20);
        ushort ds = (ushort)ReadStack(4, 24);
        ushort fs = (ushort)ReadStack(4, 28);
        ushort gs = (ushort)ReadStack(4, 32);
        if ((flags & Trap) != 0)
            throw new NotSupportedException("Single-step traps are not implemented.");

        Cs = Virtual8086Segment(selector);
        Ss = Virtual8086Segment(stack);
        Es = Virtual8086Segment(es);
        Ds = Virtual8086Segment(ds);
        Fs = Virtual8086Segment(fs);
        Gs = Virtual8086Segment(gs);
        registers[4] = pointer;
        const uint writable = WritableFlags32 | Resume | Virtual8086;
        EFlags = (EFlags & ~writable) | (flags & writable);
        return offset;
    }
}
