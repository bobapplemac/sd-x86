using System.Text;
using SDx86.Machine;

namespace SDx86.Host;

internal static class MachineFiles
{
    public static bool TryRun(string[] args)
    {
        if (args[0] is not ("--create-machine" or "--inspect-config" or "--migrate-config"))
            return false;
        if (args.Length < 2 || args[1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"{args[0]} requires a path.");

        string path = Path.GetFullPath(args[1]);
        Dictionary<string, string> values = LaunchOptions.ReadArguments(args[2..]);
        switch (args[0])
        {
            case "--create-machine":
                string rom = RequiredOption(values, "--bios");
                string template = RequiredOption(values, "--disk");
                string? memory = LaunchOptions.Take(values, "--memory");
                string? clock = LaunchOptions.Take(values, "--clock");
                LaunchOptions.RejectRemaining(values, "when creating a machine");
                Create(path, rom, template, memory is null ? BoardMemory.DefaultRamMiB : LaunchOptions.ParseMemory(memory),
                    clock is null || LaunchOptions.ParseClock(clock));
                Console.WriteLine($"Created {path}");
                break;
            case "--inspect-config":
                LaunchOptions.RejectRemaining(values, "when inspecting a machine");
                Inspect(path);
                break;
            case "--migrate-config":
                string sourceRom = RequiredOption(values, "--bios");
                LaunchOptions.RejectRemaining(values, "when migrating a machine");
                Migrate(path, sourceRom);
                Console.WriteLine($"Migrated {path}. The original file is saved as {path}.phase6.");
                break;
        }
        return true;
    }

    private static string RequiredOption(Dictionary<string, string> values, string key) =>
        LaunchOptions.Take(values, key) ?? throw new ArgumentException($"Supply {key} PATH.");

    private static void Inspect(string path)
    {
        LaunchOptions options = MachineConfiguration.Read(path);
        Console.WriteLine($"Configuration: {path}");
        Console.WriteLine($"Memory: {options.MemoryMiB} MiB");
        Console.WriteLine($"Clock: {(options.Realtime ? "realtime" : "deterministic")}");
        if (options.Bios is not null)
        {
            Console.WriteLine($"BIOS ROM: {options.Bios}");
            Console.WriteLine($"Disk: {options.Disk}");
        }
        else
        {
            Console.WriteLine($"Linux kernel: {options.Kernel}");
            if (options.Initrd is not null)
                Console.WriteLine($"Initramfs: {options.Initrd}");
            Console.WriteLine($"Command line: {options.CommandLine}");
        }
        Console.WriteLine(options.Network == "none" ? "NE2000: absent" : $"NE2000: {options.Network}");
        if (options.Mac is not null)
            Console.WriteLine($"MAC: {MachineConfiguration.FormatMac(options.Mac)}");
    }

    private static void Create(string path, string rom, string template, int memory, bool realtime)
    {
        if (Path.Exists(path) || new FileInfo(path).LinkTarget is not null)
            throw new IOException($"Cannot create '{path}'. Choose a new machine name.");
        byte[] bios = ReadRom(rom);
        if (!File.Exists(template))
            throw new FileNotFoundException($"Missing template disk '{template}'. Extract the selected guest archive.", template);
        string parent = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(parent);
        string temporary = Path.Combine(parent, ".creating-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(temporary);
        else
            Directory.CreateDirectory(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string disk = Path.Combine(temporary, "disk.img");
        string biosPath = Path.Combine(temporary, "bios.bin");
        string config = Path.Combine(temporary, "machine.conf");
        try
        {
            File.Copy(template, disk);
            File.SetAttributes(disk, File.GetAttributes(disk) & ~FileAttributes.ReadOnly);
            // Check the copied image's format before publishing it.
            using (RawDiskImage.Open(disk)) { }
            File.WriteAllBytes(biosPath, bios);
            File.WriteAllText(config, MachineConfiguration.BiosMachine(memory, realtime, MachineMac.Generate()));
            // A published machine is a complete, nonempty directory. Concurrent creates cannot replace it.
            Directory.Move(temporary, path);
        }
        catch (IOException) when (Directory.Exists(path))
        {
            throw new IOException($"Cannot create '{path}'. Choose a new machine name.");
        }
        finally
        {
            if (Directory.Exists(temporary))
            {
                File.Delete(config);
                File.Delete(biosPath);
                File.Delete(disk);
                Directory.Delete(temporary);
            }
        }
    }

    private static void Migrate(string config, string rom)
    {
        string directory = Path.GetDirectoryName(config)!;
        RequireOrdinaryFile(config);
        // This is the legacy machine's disk. A cooperating emulator must be stopped before migration.
        using RawDiskImage disk = RawDiskImage.Open(Path.Combine(directory, "disk.img"));
        byte[] original = File.ReadAllBytes(config);
        string[] settings = File.ReadAllLines(config);
        if (settings.Length != 3 || settings[0] is not ("profile=busybox" or "profile=debian-stock" or
            "profile=debian" or "profile=debian-fast") || !settings[1].StartsWith("memory=", StringComparison.Ordinal) ||
            !settings[2].StartsWith("clock=", StringComparison.Ordinal))
            throw new ArgumentException($"{config}: Expected a legacy profile, memory and clock configuration.");

        int memory = LaunchOptions.ParseMemory(settings[1][7..]);
        bool realtime = LaunchOptions.ParseClock(settings[2][6..]);
        string oldMac = Path.Combine(directory, "machine.mac");
        byte[] mac = Path.Exists(oldMac) || new FileInfo(oldMac).LinkTarget is not null
            ? MachineMac.Parse(ReadOrdinaryText(oldMac).Trim()) : MachineMac.Generate();
        byte[] bios = ReadRom(rom);
        string biosPath = Path.Combine(directory, "bios.bin");
        string backup = config + ".phase6";
        KeepFile(biosPath, bios);
        KeepFile(backup, original);
        WriteFile(config, Encoding.UTF8.GetBytes(MachineConfiguration.BiosMachine(memory, realtime, mac)), overwrite: true);
    }

    private static void WriteFile(string path, byte[] bytes, bool overwrite)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew);
        try
        {
            using (stream)
                stream.Write(bytes);
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void KeepFile(string path, byte[] bytes)
    {
        if (!Path.Exists(path) && new FileInfo(path).LinkTarget is null)
            WriteFile(path, bytes, overwrite: false);
        else
        {
            RequireOrdinaryFile(path);
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                throw new IOException($"The existing migration file '{path}' differs from the input. Move it aside before retrying.");
        }
    }

    private static string ReadOrdinaryText(string path)
    {
        RequireOrdinaryFile(path);
        return File.ReadAllText(path);
    }

    private static void RequireOrdinaryFile(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) != 0)
            throw new ArgumentException($"'{path}' must be an ordinary file.");
    }

    private static byte[] ReadRom(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Missing BIOS ROM '{path}'. Extract the BIOS archive or supply a ROM path.", path);
        byte[] rom = File.ReadAllBytes(path);
        if (rom.Length != BoardMemory.SystemRomSize)
            throw new ArgumentException($"BIOS ROM '{path}' must be exactly 64 KiB.");
        return rom;
    }
}
