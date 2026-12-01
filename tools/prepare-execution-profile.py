"""Create an instrumented source archive for stock Debian execution profiling."""

import argparse
from io import BytesIO
from pathlib import Path
import subprocess
import zipfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("output", type=Path, help="New directory for the instrumented source tree")
parser.add_argument("--revision", default="8c430fe3202f6a9bd6157a031bf3fb353ce79e05")
parser.add_argument("--read-cache", action="store_true", help="Count hits and misses in a revision with the read cache")
args = parser.parse_args()
tree = args.output
if tree.exists():
    parser.error("the output directory already exists")
archive = subprocess.check_output(["git", "archive", "--format=zip", args.revision])
with zipfile.ZipFile(BytesIO(archive)) as source:
    source.extractall(tree)


def edit(file, before, after):
    path = tree / "src" / file
    code = path.read_text(encoding="utf-8")
    if code.count(before) != 1:
        raise ValueError((file, before))
    path.write_text(code.replace(before, after), encoding="utf-8")


cpu_fields = ("Steps", "Retired", "PagedSteps", "Faults", "Fetches", "SamePageFetches",
              "Walks", "PaeWalks", "Reads", "Writes", "ReadBytes", "WriteBytes",
              "OperandDecodes", "Pushes", "Pops", "RepContinuation")
if args.read_cache:
    cpu_fields += ("TlbHits", "TlbMisses")
machine_fields = ("DeviceAdvances", "Irqs")
bus_fields = ("BusByteReads", "BusByteWrites", "BusAlignedReads")
fields = cpu_fields + machine_fields + bus_fields
insert = "    public ulong " + ", ".join("Profile" + f for f in cpu_fields) + ";"
edit("Turtel.X86/Processor.Paging.cs", "    private const uint WriteProtect",
     insert + "\n    public readonly ulong[] ProfileOpcodes = new ulong[256];\n\n    private const uint WriteProtect")
if args.read_cache:
    edit("Turtel.X86/Processor.Paging.cs", "        if (entry.Tag != tag)\n        {",
         "        if (entry.Tag != tag)\n        {\n            ProfileTlbMisses++;")
    edit("Turtel.X86/Processor.Paging.cs", "        return entry.Frame | (address & PageMask);",
         "        else\n        {\n            ProfileTlbHits++;\n        }\n"
         "        return entry.Frame | (address & PageMask);")
for file, signature, update in (
    ("Faults", "        if (Shutdown)", "        ProfileSteps++;\n        if ((Cr0 & PagingEnable) != 0) ProfilePagedSteps++;"),
    ("Faults", "            DeliverFault(fault);", "            ProfileFaults++;"),
    ("Paging", "        bool user = !supervisor", "        ProfileWalks++;"),
    ("PaePaging", "        ulong pointer = directoryPointers", "        ProfilePaeWalks++;"),
    ("Execution", "            ContinueString(started);", "            ProfileRepContinuation++;"),
    ("Execution", "        if (lockPrefix && (repeat", "        ProfileOpcodes[opcode]++;"),
    ("Execution", "        if (offset - Eip >= 15)", "        ProfileFetches++;\n        if (offset != Eip && (unchecked(Cs.Base + offset) >> 12) == (unchecked(Cs.Base + offset - 1) >> 12)) ProfileSamePageFetches++;"),
    ("Paging", "        ulong value = ReadPhysical(TranslateLinear(linear,", "        ProfileReads++;\n        ProfileReadBytes += (uint)bytes;"),
    ("Paging", "        int secondBytes = bytes - firstBytes;", "        ProfileWrites++;\n        ProfileWriteBytes += (uint)bytes;"),
):
    edit(f"Turtel.X86/Processor.{file}.cs", signature, update + "\n" + signature)
edit("Turtel.X86/Processor.Faults.cs", "            DispatchTaskDebugTrap();\n        }\n        catch",
     "            if (pendingString is null && !WaitingForFloatingPoint) ProfileRetired++;\n            DispatchTaskDebugTrap();\n        }\n        catch")
for file, signature, field in (
    ("Operands", "private Operand DecodeOperand(byte modRm, bool address32, Segment segmentOverride, ref uint next, uint stackBaseDelta = 0)", "OperandDecodes"),
    ("ControlTransfer", "private void Push(uint value, int bytes)", "Pushes"),
    ("ControlTransfer", "private uint Pop(int bytes)", "Pops"),
):
    mark = signature + "\n    {"
    edit(f"Turtel.X86/Processor.{file}.cs", mark, mark + f"\n        Profile{field}++;")
edit("SDX86.Core/AtMachine.cs", "    private readonly bool realtime;",
     "    public ulong ProfileDeviceAdvances, ProfileIrqs;\n    private readonly bool realtime;")
edit("SDX86.Core/AtMachine.cs", "            Processor.DeliverMaskableInterrupt(",
     "            ProfileIrqs++;\n            Processor.DeliverMaskableInterrupt(")
edit("SDX86.Core/AtMachine.cs", "        Tick = next;", "        ProfileDeviceAdvances++;\n        Tick = next;")
edit("SDX86.Core/BoardMemory.cs", "    public ulong RamEnd", "    public ulong ProfileBusByteReads, ProfileBusByteWrites, ProfileBusAlignedReads;\n    public ulong RamEnd")
for signature, field in (("public byte ReadByte(ulong address)", "BusByteReads"),
                         ("public void WriteByte(ulong address, byte value)", "BusByteWrites"),
                         ("public bool TryReadAligned(ulong address, int bytes, out ulong value)", "BusAlignedReads")):
    mark = signature + "\n    {"
    edit("SDX86.Core/BoardMemory.cs", mark, mark + f"\n        Profile{field}++;")

edit("SDX86.Cli/Program.cs", "        ulong steps = 0;", """        using var profile = File.CreateText(Environment.GetEnvironmentVariable("SDX86_LOCAL_PROFILE")!);
        var samples = new Dictionary<uint, int>();
        var profileClock = System.Diagnostics.Stopwatch.StartNew();
        var host = System.Diagnostics.Process.GetCurrentProcess();
        ulong nextSample = 65536;
        ulong steps = 0;""")
counters = ", ".join(f"{obj}.Profile{field}" for obj, group in
                     (("cpu", cpu_fields), ("machine", machine_fields), ("machine.Memory", bus_fields))
                     for field in group)
names = ", ".join('"' + field + '"' for field in fields)
edit("SDX86.Cli/Program.cs", "            bool transmitted = false;", """            if (steps >= nextSample)
            {
                nextSample += 65536;
                var cpu = machine.Processor;
                uint pc = unchecked(cpu.Cs.Base + cpu.Eip);
                samples[pc] = samples.GetValueOrDefault(pc) + 1;
                if (steps % (64UL * 1024 * 1024) == 0)
                {
                    host.Refresh();
                    profile.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
                    {
                        utc = DateTime.UtcNow,
                        elapsed = profileClock.Elapsed.TotalSeconds, steps,
                        cpu = host.TotalProcessorTime.TotalSeconds, rss = host.WorkingSet64,
                        allocated = GC.GetTotalAllocatedBytes(false),
                        gc = new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) },
                        fields = new[] { """ + names + """ },
                        counters = new[] { """ + counters + """ },
                        opcodes = cpu.ProfileOpcodes,
                        pcs = samples,
                    }));
                    profile.Flush();
                    samples.Clear();
                }
            }

            bool transmitted = false;""")
