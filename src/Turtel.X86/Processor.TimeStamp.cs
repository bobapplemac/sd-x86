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
            throw new NotSupportedException("Delivery of a timestamp-counter privilege fault is not implemented.");

        ReadTimeStampValue();
    }

    private void AccessModelSpecificRegister(bool write)
    {
        RequireRingZero();
        if (registers[1] != TimeStampMsr)
            throw new NotSupportedException($"Access to MSR {registers[1]:X8} is not implemented.");

        if (write)
            TimeStampCounter = registers[0] | ((ulong)registers[2] << 32);
        else
            ReadTimeStampValue();
    }

    private void ReadTimeStampValue()
    {
        registers[0] = (uint)TimeStampCounter;
        registers[2] = (uint)(TimeStampCounter >> 32);
    }
}
