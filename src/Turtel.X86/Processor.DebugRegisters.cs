namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint DebugExtensions = 1 << 3;
    private const uint DebugStatusReserved = 0xffff_0ff0;
    private const uint DebugControlReserved = 1 << 10;
    private const uint DebugRegisterAccess = 1 << 13;

    private readonly uint[] breakpointAddresses = new uint[4];
    private uint debugStatus;
    private uint debugControl;

    private void ResetDebugRegisters()
    {
        Array.Clear(breakpointAddresses);
        debugStatus = DebugStatusReserved;
        debugControl = DebugControlReserved;
    }

    private void MoveDebugRegister(byte opcode, ref uint next)
    {
        byte modRm = Fetch(ref next);
        int debug = (modRm >> 3) & 7;
        if (debug is 4 or 5)
        {
            if ((Cr4 & DebugExtensions) != 0)
                throw new CpuFault(6, null, "DR4 and DR5 are unavailable with CR4.DE set.");
            debug += 2;
        }
        RequireRingZero();
        if ((debugControl & DebugRegisterAccess) != 0)
        {
            debugStatus |= DebugRegisterAccess;
            debugControl &= ~DebugRegisterAccess;
            throw new CpuFault(1, null, "General-detect debug-register fault.");
        }

        int general = modRm & 7;
        if (opcode == 0x21)
        {
            registers[general] = debug switch
            {
                6 => debugStatus,
                7 => debugControl,
                _ => breakpointAddresses[debug]
            };
            return;
        }

        uint value = registers[general];
        switch (debug)
        {
            case 6:
                debugStatus = (value & 0x0000_e00f) | DebugStatusReserved;
                break;
            case 7:
                if ((value & 0xff) != 0)
                    throw new NotSupportedException("Active debug address breakpoints are not implemented.");
                debugControl = (value & 0xffff_23ff) | DebugControlReserved;
                break;
            default:
                breakpointAddresses[debug] = value;
                break;
        }
    }
}
