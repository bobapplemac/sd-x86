using System.Globalization;

namespace SDx86.Host;

internal static class MachineConfiguration
{
    public static LaunchOptions Read(string path)
    {
        path = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(path)!;
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        var sections = new HashSet<string>(StringComparer.Ordinal);
        string section = "";
        int lineNumber = 0;
        foreach (string text in File.ReadLines(path))
        {
            lineNumber++;
            string line = text.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
                continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                section = line[1..^1];
                if (section is not ("machine" or "boot" or "ethernet"))
                    throw new ArgumentException($"{path}:{lineNumber}: Unknown section [{section}].");
                if (!sections.Add(section))
                    throw new ArgumentException($"{path}:{lineNumber}: Repeated section [{section}].");
                continue;
            }

            int equals = line.IndexOf('=');
            if (equals < 1)
                throw new ArgumentException($"{path}:{lineNumber}: Expected a section or key=value.");
            string key = $"{section}.{line[..equals].Trim()}";
            if (key is not ("machine.memory" or "machine.clock" or "boot.method" or "boot.rom" or "boot.disk" or
                "boot.kernel" or "boot.initramfs" or "boot.command-line" or "ethernet.present" or "ethernet.mac" or
                "ethernet.connected" or "ethernet.backend" or "ethernet.interface"))
            {
                if (section.Length == 0 && key == ".profile")
                    throw new ArgumentException($"{path}: This is a legacy machine. Use --migrate-config or the launcher's migrate command.");
                throw new ArgumentException($"{path}:{lineNumber}: Unknown setting '{key}'.");
            }
            if (!settings.TryAdd(key, line[(equals + 1)..].Trim()))
                throw new ArgumentException($"{path}:{lineNumber}: Repeated setting '{key}'.");
        }

        string Required(string key) => settings.TryGetValue(key, out string? value) && value.Length != 0
            ? value : throw new ArgumentException($"{key} needs a value.");
        string RequiredPath(string key) => Path.GetFullPath(Required(key), directory);
        void Exclude(params string[] keys)
        {
            foreach (string key in keys)
                if (settings.ContainsKey(key))
                    throw new ArgumentException($"{key} is incompatible with the selected boot method or Ethernet state.");
        }

        try
        {
            int memory = LaunchOptions.ParseMemory(Required("machine.memory"));
            bool realtime = LaunchOptions.ParseClock(Required("machine.clock"));
            string? bios = null, disk = null, kernel = null, initrd = null;
            string commandLine = LaunchOptions.SerialCommandLine;
            switch (Required("boot.method"))
            {
                case "bios":
                    Exclude("boot.kernel", "boot.initramfs", "boot.command-line");
                    bios = RequiredPath("boot.rom");
                    disk = RequiredPath("boot.disk");
                    break;
                case "linux":
                    Exclude("boot.rom", "boot.disk");
                    kernel = RequiredPath("boot.kernel");
                    if (settings.ContainsKey("boot.initramfs"))
                        initrd = RequiredPath("boot.initramfs");
                    if (settings.TryGetValue("boot.command-line", out string? append))
                        commandLine = append;
                    break;
                default:
                    throw new ArgumentException("boot.method must be bios or linux.");
            }

            bool present = ParseBoolean("ethernet.present", Required("ethernet.present"));
            bool connected = ParseBoolean("ethernet.connected", Required("ethernet.connected"));
            byte[]? mac = present || settings.ContainsKey("ethernet.mac") ? MachineMac.Parse(Required("ethernet.mac")) : null;
            if (connected && !present)
                throw new ArgumentException("ethernet.connected requires ethernet.present=true.");

            string network = present ? "disconnected" : "none";
            if (connected)
                network = ParseTap(Required("ethernet.backend"), Required("ethernet.interface"));
            else
                Exclude("ethernet.backend", "ethernet.interface");
            return new LaunchOptions(memory, realtime, bios, disk, kernel, initrd, commandLine, network, mac);
        }
        catch (ArgumentException error)
        {
            throw new ArgumentException($"{path}: {error.Message}", error);
        }
    }

    public static string BiosMachine(int memory, bool realtime, byte[] mac) => $"""
        [machine]
        memory={memory.ToString(CultureInfo.InvariantCulture)}
        clock={(realtime ? "realtime" : "deterministic")}

        [boot]
        method=bios
        rom=bios.bin
        disk=disk.img

        [ethernet]
        present=false
        mac={FormatMac(mac)}
        connected=false

        """;

    public static string FormatMac(byte[] mac) => string.Join(':', mac.Select(value => value.ToString("x2", CultureInfo.InvariantCulture)));

    private static bool ParseBoolean(string key, string value) => value switch
    {
        "true" => true,
        "false" => false,
        _ => throw new ArgumentException($"{key} must be true or false."),
    };

    private static string ParseTap(string backend, string name)
    {
        switch (backend)
        {
            case "tap":
                LinuxTap.ValidateName(name);
                return $"tap:{name}";
            case "tap-windows":
                if (!Guid.TryParse(name, out Guid id) || id == Guid.Empty)
                    throw new ArgumentException("ethernet.interface must be a TAP-Windows adapter GUID.");
                return $"tap-windows:{id:D}";
            default:
                throw new ArgumentException("ethernet.backend must be tap or tap-windows.");
        }
    }
}
