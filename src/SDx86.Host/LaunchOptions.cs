using System.Globalization;
using SDx86.Machine;

namespace SDx86.Host;

internal sealed record LaunchOptions(int MemoryMiB, bool Realtime, string? Bios, string? Disk,
    string? Kernel, string? Initrd, string CommandLine, string Network, byte[]? Mac,
    string? MacFile = null, ulong? Steps = null)
{
    public const string SerialCommandLine = "console=ttyS0,115200";

    public static LaunchOptions Parse(string[] args)
    {
        Dictionary<string, string> values = ReadArguments(args);
        string? config = Take(values, "--config");
        string? memory = Take(values, "--memory");
        string? clock = Take(values, "--clock");
        string? network = Take(values, "--network");
        bool acknowledged = values.Remove("--acknowledge-exposure");
        string? limit = Take(values, "--steps");
        ulong? steps = limit is null ? null : ParseSteps(limit);

        LaunchOptions options;
        if (config is not null)
        {
            RejectRemaining(values, "with --config");
            LaunchOptions saved = MachineConfiguration.Read(config);
            options = saved with
            {
                MemoryMiB = memory is null ? saved.MemoryMiB : ParseMemory(memory),
                Realtime = clock is null ? saved.Realtime : ParseClock(clock),
                Network = network ?? saved.Network,
                Steps = steps,
            };
            if (options.Network != "none" && options.Mac is null)
                throw new ArgumentException("Set ethernet.mac in machine.conf before using the NIC.");
        }
        else
        {
            string? bios = Take(values, "--bios");
            string? disk = Take(values, "--disk");
            string? kernel = Take(values, "--kernel");
            string? initrd = Take(values, "--initrd");
            string commandLine = Take(values, "--append") ?? SerialCommandLine;
            string? mac = Take(values, "--mac");
            string? macFile = Take(values, "--mac-file");
            RejectRemaining(values, "for launch");

            if ((kernel is null) == (bios is null))
                throw new ArgumentException("Choose exactly one of --kernel and --bios, or use --config.");
            if (initrd is not null && kernel is null)
                throw new ArgumentException("--initrd requires --kernel.");
            if (disk is not null && bios is null)
                throw new ArgumentException("--disk requires --bios.");
            if (mac is not null && macFile is not null)
                throw new ArgumentException("Choose either --mac or --mac-file.");
            if ((network is null or "none") && (mac is not null || macFile is not null))
                throw new ArgumentException("--mac and --mac-file require a NIC.");

            options = new LaunchOptions(memory is null ? BoardMemory.DefaultRamMiB : ParseMemory(memory),
                clock is not null && ParseClock(clock), bios, disk, kernel, initrd, commandLine,
                network ?? "none", mac is null ? null : MachineMac.Parse(mac), macFile, steps);
        }

        // Only the operator knows where a TAP leads. A saved file cannot acknowledge exposure.
        if (HostEthernet.IsTap(options.Network) && !acknowledged)
            throw new ArgumentException("TAP attachment requires --acknowledge-exposure on this launch. Verify the host link is safe for this guest.");
        return options;
    }

    public static Dictionary<string, string> ReadArguments(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string option = args[i];
            if (!option.StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Expected an option, got '{option}'.");
            if (option != "--acknowledge-exposure" && i + 1 == args.Length)
                throw new ArgumentException($"{option} requires a value.");
            string value = option == "--acknowledge-exposure" ? "" : args[++i];
            if (!values.TryAdd(option, value))
                throw new ArgumentException($"Duplicate option {option}.");
        }
        return values;
    }

    public static string? Take(Dictionary<string, string> values, string key) =>
        values.Remove(key, out string? value) ? value : null;

    public static void RejectRemaining(Dictionary<string, string> values, string context)
    {
        if (values.Count != 0)
            throw new ArgumentException($"Unexpected option {values.Keys.First()} {context}.");
    }

    public static int ParseMemory(string value)
    {
        string number = value.EndsWith('M') || value.EndsWith('m') ? value[..^1] : value;
        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int memory) ||
            memory < 1 || memory > Array.MaxLength / (1024 * 1024))
            throw new ArgumentException("Memory must be a whole number from 1 to 2047 MiB.");
        return memory;
    }

    public static bool ParseClock(string value) => value switch
    {
        "deterministic" => false,
        "realtime" => true,
        _ => throw new ArgumentException("Clock must be realtime or deterministic."),
    };

    private static ulong ParseSteps(string value)
    {
        if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong steps) || steps == 0)
            throw new ArgumentException("The step limit must be a positive integer.");
        return steps;
    }
}
