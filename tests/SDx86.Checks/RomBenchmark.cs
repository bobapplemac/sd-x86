using System.Diagnostics;
using System.Text.Json;
using SDx86.Machine;

internal static class RomBenchmark
{
    public static void Run(string path, int warmup, int boundaries)
    {
        var machine = new AtMachine(8, File.ReadAllBytes(path));
        Advance(machine, warmup);
        long start = Stopwatch.GetTimestamp();
        Advance(machine, boundaries);
        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);

        var cpu = machine.Processor;
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            seconds = elapsed.TotalSeconds,
            warmup,
            boundaries,
            state = new
            {
                cpu.InstructionLinearAddress,
                cpu.EFlags,
                cpu.Cr0,
                cpu.Cr3,
                cpu.Cr4,
                cpu.TimeStampCounter,
                machine.Tick,
                registers = cpu.GeneralRegisters.ToArray(),
                memory = Enumerable.Range(0x200, 8).Select(address => (int)machine.Memory.ReadByte((uint)address))
            }
        }));
    }

    private static void Advance(AtMachine machine, int boundaries)
    {
        for (int i = 0; i < boundaries; i++)
        {
            if (!machine.Advance())
                throw new InvalidOperationException($"The ROM stopped before its {boundaries}-boundary window finished.");
        }
        if (machine.Processor.Halted || machine.Processor.Shutdown)
            throw new InvalidOperationException("The benchmark window must end with the ROM still running.");
    }
}
