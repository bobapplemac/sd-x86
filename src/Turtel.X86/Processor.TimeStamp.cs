namespace Turtel.X86;

public sealed partial class Processor
{
    private const uint TimeStampDisable = 1 << 2;
    private const uint TimeStampMsr = 0x10;

    public ulong TimeStampCounter { get; private set; }

    /// <summary>Advances the timestamp counter by elapsed clocks supplied by the host scheduler.</summary>
    public void AdvanceTimeStampCounter(ulong clocks) => TimeStampCounter = unchecked(TimeStampCounter + clocks);

    private void ReadTimeStampCounter()
    {
        if ((Cr4 & TimeStampDisable) != 0 && CurrentPrivilegeLevel != 0)
            throw new CpuFault(13, 0, "CR4.TSD restricts RDTSC to ring zero.");

        ReadTimeStampValue();
    }

    private void AccessModelSpecificRegister(bool write)
    {
        RequireRingZero();
        if (registers[EcxRegister] != TimeStampMsr)
            throw new CpuFault(13, 0, $"MSR {registers[EcxRegister]:X8} is unavailable in this profile.");

        if (write)
            TimeStampCounter = registers[EaxRegister] | ((ulong)registers[EdxRegister] << 32);
        else
            ReadTimeStampValue();
    }

    private void ReadTimeStampValue()
    {
        registers[EaxRegister] = (uint)TimeStampCounter;
        registers[EdxRegister] = (uint)(TimeStampCounter >> 32);
    }
}
