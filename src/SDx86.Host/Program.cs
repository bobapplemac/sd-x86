using System.Globalization;
using System.Text;
using System.Threading.Channels;
using SDx86.Host;
using SDx86.Host.Boot;
using SDx86.Machine;
using Turtel.x86;

if (args is ["--help"] || args.Length == 0)
{
    Console.WriteLine("sd-x86 [--memory 256M] --kernel bzImage [--initrd rootfs.cpio.gz] [--append COMMAND_LINE]");
    Console.WriteLine("sd-x86 [--memory 256M] --bios rom.bin [--disk raw.img] [--network BACKEND]");
    Console.WriteLine("Network defaults to none. Use disconnected for an NE2000 without a host link.");
    Console.WriteLine("Network backends are tap:INTERFACE on Linux and tap-windows:GUID on Windows.");
    Console.WriteLine("Use --mac 02:00:00:00:00:01 or --mac-file PATH with a NIC. A new MAC file requires --clock realtime.");
    Console.WriteLine("Use loopback:LOCAL_PORT:PEER_PORT for an isolated Ethernet peer on this host.");
    Console.WriteLine("Use --clock deterministic (default) or --clock realtime.");
    Console.WriteLine("Use --steps N to bound interpreter execution. Press Ctrl+] to exit an interactive console.");
    return 0;
}

try
{
    LaunchOptions options = ParseArguments(args);
    byte[] rom = options.Bios is null ? [] : File.ReadAllBytes(options.Bios);
    using RawDiskImage? disk = options.Disk is null ? null : RawDiskImage.Open(options.Disk);
    await using HostEthernet? ethernet = options.Network is "none" or "disconnected" ? null : HostEthernet.Open(options.Network);
    byte[]? ethernetAddress = options.MacFile is null ? options.Mac : MachineMac.ReadOrCreate(options.MacFile, options.Realtime);
    RealtimeClock? clock = options.Realtime ? new RealtimeClock() : null;
    var machine = new AtMachine(options.MemoryMiB, rom, utcEpoch: clock?.UtcEpoch,
        disk: disk, enableEthernet: options.Network != "none", realtime: options.Realtime, ethernetAddress: ethernetAddress);
    if (options.Kernel is not null)
    {
        byte[] kernel = File.ReadAllBytes(options.Kernel);
        byte[] initrd = options.Initrd is null ? [] : File.ReadAllBytes(options.Initrd);
        LinuxBoot.Load(machine.Memory, kernel, initrd, options.CommandLine).Enter(machine.Processor);
    }

    return await RunSerialConsole(machine, options.Steps, ethernet, clock);
}
catch (Exception error) when (error is ArgumentException or IOException or InvalidOperationException
    or NotSupportedException or CpuPageFault or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"sd-x86: {error.Message}");
    return 1;
}

static LaunchOptions ParseArguments(string[] args)
{
    int memory = BoardMemory.DefaultRamMiB;
    string? kernel = null;
    string? initrd = null;
    string? bios = null;
    string? disk = null;
    string network = "none";
    byte[]? mac = null;
    string? macFile = null;
    string commandLine = "console=ttyS0,115200";
    ulong? steps = null;
    bool realtime = false;
    for (int i = 0; i < args.Length; i += 2)
    {
        string option = args[i];
        if (i + 1 == args.Length)
            throw new ArgumentException($"{option} requires a value.");
        string value = args[i + 1];
        switch (option)
        {
            case "--memory":
                if (!int.TryParse(value.TrimEnd('M', 'm'), NumberStyles.None, CultureInfo.InvariantCulture, out memory) || memory < 1)
                    throw new ArgumentException("Use a positive RAM size in MiB, such as 256M.");
                break;
            case "--kernel": kernel = value; break;
            case "--initrd": initrd = value; break;
            case "--bios": bios = value; break;
            case "--disk": disk = value; break;
            case "--network": network = value; break;
            case "--mac": mac = MachineMac.Parse(value); break;
            case "--mac-file": macFile = value; break;
            case "--append": commandLine = value; break;
            case "--clock":
                realtime = value switch
                {
                    "deterministic" => false,
                    "realtime" => true,
                    _ => throw new ArgumentException("Use --clock deterministic or --clock realtime."),
                };
                break;
            case "--steps":
                if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong maximum) || maximum == 0)
                    throw new ArgumentException("The step limit must be a positive integer.");
                steps = maximum;
                break;
            default:
                throw new ArgumentException($"Unknown option {option}.");
        }
    }

    if ((kernel is null) == (bios is null))
        throw new ArgumentException("Choose exactly one of --kernel and --bios.");
    if (initrd is not null && kernel is null)
        throw new ArgumentException("--initrd requires --kernel.");
    if (disk is not null && bios is null)
        throw new ArgumentException("--disk requires --bios.");
    if (mac is not null && macFile is not null)
        throw new ArgumentException("Choose either --mac or --mac-file.");
    if (network == "none" && (mac is not null || macFile is not null))
        throw new ArgumentException("--mac and --mac-file require a NIC.");
    return new LaunchOptions(memory, kernel, initrd, bios, disk, network, mac, macFile, commandLine, steps, realtime);
}

static async Task<int> RunSerialConsole(AtMachine machine, ulong? maximumSteps, HostEthernet? ethernet,
    RealtimeClock? clock)
{
    using var stop = new CancellationTokenSource();
    bool terminal = !Console.IsInputRedirected;
    bool originalControlC = terminal && Console.TreatControlCAsInput;
    if (terminal)
        Console.TreatControlCAsInput = true;
    ConsoleCancelEventHandler cancel = (_, args) =>
    {
        args.Cancel = true;
        stop.Cancel();
    };
    Console.CancelKeyPress += cancel;
    var incoming = Channel.CreateBounded<byte>(new BoundedChannelOptions(4096) { SingleWriter = true, SingleReader = true });
    ChannelReader<byte> serial = incoming.Reader;
    Task input = Task.Run(() => ReadInput(incoming.Writer, terminal, stop));
    using Stream output = Console.OpenStandardOutput();
    try
    {
        // Reuse one readiness task to avoid taking the channel lock on every CPU boundary.
        Task<bool> serialReadable = serial.WaitToReadAsync(stop.Token).AsTask();
        ulong steps = 0;
        while (!stop.IsCancellationRequested && (maximumSteps is null || steps < maximumSteps.Value))
        {
            // A failed host read matters even when the UART cannot accept another byte.
            if (input.IsFaulted)
                await input;
            if (clock is not null)
                machine.SynchronizeClock(clock.ElapsedTimeStampTicks);
            if (machine.Ports.SerialInputReady && serialReadable.IsCompletedSuccessfully && serialReadable.Result)
            {
                if (serial.TryRead(out byte received))
                    machine.Ports.ReceiveSerialByte(received);
                serialReadable = serial.WaitToReadAsync(stop.Token).AsTask();
            }
            if (ethernet is not null && ethernet.TryReadFrame(out byte[]? frame))
                machine.Ports.ReceiveEthernetFrame(frame);

            bool advanced = machine.Advance();
            if (advanced)
                steps++;

            bool transmitted = false;
            while (machine.Ports.TryReadSerialOutput(out byte sent))
            {
                output.WriteByte(sent);
                transmitted = true;
            }
            if (transmitted)
                output.Flush();
            if (ethernet is not null)
            {
                while (machine.Ports.TryReadEthernetFrame(out byte[]? sentFrame))
                    await ethernet.Send(sentFrame, stop.Token);
            }

            if (!advanced)
            {
                Task<bool>? serialWake = machine.Ports.SerialInputReady && !serial.Completion.IsCompleted
                    ? serialReadable : null;
                Task? inputWake = input.IsCompletedSuccessfully ? null : input;
                if (clock is not null && machine.Ports.NextWakeEvent is ulong deadline)
                {
                    await WaitForDeadlineOrInput(clock, deadline, ethernet?.FrameAvailable, serialWake, inputWake, stop.Token);
                    continue;
                }
                if (ethernet is not null)
                {
                    await WaitForHostEvent(ethernet.FrameAvailable, serialWake, inputWake, stop.Token);
                    continue;
                }
                if (!machine.Ports.SerialInputReady)
                {
                    if (!terminal)
                        break;
                    await (inputWake ?? Task.Delay(Timeout.Infinite, stop.Token)).WaitAsync(stop.Token);
                    continue;
                }
                if (!await serialReadable)
                    break;
            }
        }
        if (input.IsFaulted)
            await input;
        return 0;
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
        return 0;
    }
    catch (Exception error) when (error is NotSupportedException or CpuPageFault)
    {
        Console.Error.WriteLine($"sd-x86: stopped at {machine.Processor.Cs.Selector:X4}:{machine.Processor.Eip:X8}, tick {machine.Tick}.");
        Console.Error.WriteLine($"sd-x86: {error.Message}");
        return 2;
    }
    finally
    {
        stop.Cancel();
        Console.CancelKeyPress -= cancel;
        if (terminal)
            Console.TreatControlCAsInput = originalControlC;
    }
}

static async Task WaitForDeadlineOrInput(RealtimeClock clock, ulong deadline, Task<bool>? ethernetWake,
    Task<bool>? serialWake, Task? inputWake, CancellationToken cancellation)
{
    using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
    Task timer = clock.WaitUntil(deadline, waiting.Token);
    try
    {
        await WaitForHostEvent(ethernetWake, serialWake, inputWake, cancellation, timer);
    }
    finally
    {
        waiting.Cancel();
        // Let the native timer and its cancellation registration close before the next wait.
        await timer;
    }
}

// Readiness is a host event. The interpreter still decides whether the UART can receive a byte.
static async Task WaitForHostEvent(Task? ethernetWake, Task? serialWake, Task? inputWake,
    CancellationToken cancellation, Task? timer = null)
{
    var events = new List<Task>(4);
    if (timer is not null)
        events.Add(timer);
    if (ethernetWake is not null)
        events.Add(ethernetWake);
    if (serialWake is not null)
        events.Add(serialWake);
    if (inputWake is not null)
        events.Add(inputWake);
    Task ready = await Task.WhenAny(events).WaitAsync(cancellation);
    await ready.WaitAsync(cancellation);
}

static async Task ReadInput(ChannelWriter<byte> writer, bool terminal, CancellationTokenSource stop)
{
    try
    {
        if (terminal)
        {
            while (!stop.IsCancellationRequested)
            {
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                // A Linux terminal sends byte 1Dh for Ctrl+]. Console.ReadKey can report it as Ctrl+5.
                if (key.KeyChar == '\u001d' || (OperatingSystem.IsLinux() &&
                    key is { KeyChar: '\0', Key: ConsoleKey.D5, Modifiers: ConsoleModifiers.Control }))
                {
                    stop.Cancel();
                    break;
                }

                foreach (byte value in EncodeKey(key))
                    await writer.WriteAsync(value, stop.Token);
            }
        }
        else
        {
            using Stream input = Console.OpenStandardInput();
            byte[] buffer = new byte[256];
            while (true)
            {
                int count = await input.ReadAsync(buffer, stop.Token);
                if (count == 0)
                    break;
                for (int i = 0; i < count; i++)
                    await writer.WriteAsync(buffer[i], stop.Token);
            }
        }
        writer.TryComplete();
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
        writer.TryComplete();
    }
    catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
    {
        var inputError = new IOException($"Could not read serial input. {error.Message}", error);
        writer.TryComplete(inputError);
        throw inputError;
    }
}

static byte[] EncodeKey(ConsoleKeyInfo key) => key.Key switch
{
    ConsoleKey.Enter => [13],
    ConsoleKey.Backspace => [127],
    ConsoleKey.UpArrow => [27, 91, 65],
    ConsoleKey.DownArrow => [27, 91, 66],
    ConsoleKey.RightArrow => [27, 91, 67],
    ConsoleKey.LeftArrow => [27, 91, 68],
    ConsoleKey.Home => [27, 91, 72],
    ConsoleKey.End => [27, 91, 70],
    ConsoleKey.Delete => [27, 91, 51, 126],
    _ => key.KeyChar == 0 ? [] : Encoding.UTF8.GetBytes(key.KeyChar.ToString())
};

internal sealed record LaunchOptions(int MemoryMiB, string? Kernel, string? Initrd,
    string? Bios, string? Disk, string Network, byte[]? Mac, string? MacFile, string CommandLine, ulong? Steps, bool Realtime);
