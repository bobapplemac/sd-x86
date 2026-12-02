namespace Turtel.x86;

public sealed partial class Processor
{
    private enum InterruptSource { Software, Hardware, Fault, Trap, Abort }

    public bool Shutdown { get; private set; }

    /// <summary>Executes one instruction boundary, including delivery of an architectural fault.</summary>
    public void Step()
    {
        if (Shutdown)
            throw new InvalidOperationException("A processor in shutdown requires reset.");

        try
        {
            ExecuteInstruction();
            DispatchTaskDebugTrap();
        }
        catch (CpuFault fault)
        {
            DeliverFault(fault);
        }
    }

    private void DeliverFault(CpuFault fault, bool external = false)
    {
        pendingString = null;
        debugAccessMatches = 0;
        taskDebugTrap = false;
        Halted = false;
        for (;;)
        {
            try
            {
                InterruptSource source = fault.Vector == 8 ? InterruptSource.Abort : InterruptSource.Fault;
                Eip = EnterInterrupt(fault.Vector, Eip, source, fault.PushedErrorCode, external, fault.SetSavedResume);
                DispatchTaskDebugTrap();
                return;
            }
            catch (CpuFault duringDelivery)
            {
                if (fault.Vector == 8)
                {
                    Shutdown = true;
                    return;
                }

                bool bothContributory = IsContributory(fault.Vector) && IsContributory(duringDelivery.Vector);
                bool pageFaultFollowedByContributoryOrPageFault =
                    fault.Vector == 14 && (IsContributory(duringDelivery.Vector) || duringDelivery.Vector == 14);
                fault = bothContributory || pageFaultFollowedByContributoryOrPageFault
                    ? new CpuFault(8, 0, "Double fault.")
                    : duringDelivery;
            }
        }
    }

    private static bool IsContributory(byte vector) => vector is 0 or 10 or 11 or 12 or 13;
}

// The instruction decoder raises a typed fault before committing architectural destination state.
public class CpuFault : Exception
{
    internal CpuFault(byte vector, uint? errorCode, string message, bool setSavedResume = true) : base(message)
    {
        Vector = vector;
        PushedErrorCode = errorCode;
        SetSavedResume = setSavedResume;
    }

    public byte Vector { get; }
    internal uint? PushedErrorCode { get; }
    internal bool SetSavedResume { get; }
}
