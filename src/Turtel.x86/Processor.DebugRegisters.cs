namespace Turtel.x86;

public sealed partial class Processor
{
    private const uint DebugExtensions = 1 << 3;
    private const uint DebugStatusReserved = 0xffff_0ff0;
    private const uint DebugControlReserved = 1 << 10;
    private const uint DebugRegisterAccess = 1 << 13;
    private const uint DebugSingleStep = 1 << 14;

    private readonly uint[] breakpointAddresses = new uint[4];
    private uint debugStatus;
    private uint debugControl;
    private uint debugAccessMatches;
    private bool debugAccessEnabled;

    private void ResetDebugRegisters()
    {
        Array.Clear(breakpointAddresses);
        debugStatus = DebugStatusReserved;
        debugAccessMatches = 0;
        SetDebugControl(DebugControlReserved);
    }

    private void CheckInstructionBreakpoints()
    {
        if ((EFlags & Resume) != 0 || stackSegmentInhibition != 0)
            return;

        uint matches = 0;
        for (int index = 0; index < breakpointAddresses.Length; index++)
        {
            uint enable = (debugControl >> (index * 2)) & 3;
            uint condition = (debugControl >> (16 + index * 4)) & 3;
            if (enable != 0 && condition == 0 && breakpointAddresses[index] == InstructionLinearAddress)
                matches |= 1u << index;
        }

        if (matches != 0)
        {
            debugStatus = (debugStatus & ~0xfu) | matches;
            throw new CpuFault(1, null, "Instruction breakpoint.", setSavedResume: false);
        }
    }

    private void SetDebugControl(uint value)
    {
        debugControl = (value & 0xffff_23ff) | DebugControlReserved;
        debugAccessEnabled = false;
        for (int index = 0; index < breakpointAddresses.Length; index++)
        {
            uint enable = (debugControl >> (index * 2)) & 3;
            uint condition = (debugControl >> (16 + index * 4)) & 3;
            debugAccessEnabled |= enable != 0 && condition != 0;
        }
    }

    private void CheckAccessBreakpoints(uint address, int bytes, bool write, bool io = false)
    {
        for (int index = 0; index < breakpointAddresses.Length; index++)
        {
            uint enable = (debugControl >> (index * 2)) & 3;
            uint extent = (debugControl >> (16 + index * 4)) & 0xf;
            uint condition = extent & 3;
            if (enable == 0 || condition == 0)
                continue;
            if (io ? condition != 2 || (Cr4 & DebugExtensions) == 0 : condition == 2 || (condition == 1 && !write))
                continue;

            uint length = (extent >> 2) switch { 0 => 1u, 1 => 2u, 3 => 4u, _ => 0u };
            if (length == 0)
                continue;
            uint start = breakpointAddresses[index] & ~(length - 1);
            if (io)
                start &= 0xffff;
            // Either range can start inside the other. Mask subtraction to the address width.
            uint mask = io ? 0xffff : uint.MaxValue;
            if (((address - start) & mask) < length || ((start - address) & mask) < bytes)
                debugAccessMatches |= 1u << index;
        }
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
                SetDebugControl(value);
                break;
            default:
                breakpointAddresses[debug] = value;
                break;
        }
    }
}
