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
parser.add_argument("--write-cache", action="store_true", help="Count write translation lookups in a revision with the write cache")
parser.add_argument("--realtime-counters", action="store_true",
                    help="Count host clock updates, idle boundaries and the board's IRQ0 path")
parser.add_argument("--instruction-paths", action="store_true",
                    help="Classify operand, segment and immediate paths at instruction boundaries")
parser.add_argument("--arithmetic-paths", action="store_true",
                    help="Count arithmetic operand forms and split reads with write intent")
parser.add_argument("--decoder-paths", action="store_true",
                    help="Count instruction prefixes, address encodings and MOV operand forms")
parser.add_argument("--code-page-reuse", action="store_true",
                    help="Estimate reusable paged instruction starts in the instruction-local fetch revision")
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
if args.code_page_reuse:
    cpu_fields += ("PagedCodeStarts", "ReusableCodeStarts")
if args.instruction_paths:
    cpu_fields += ("RegisterOperands", "MemoryOperands", "SegmentResolutions", "FlatWritableData",
                   "Immediate1", "Immediate2", "Immediate4", "SamePageImmediate2", "SamePageImmediate4",
                   "AlignedSamePageImmediate4", "DwordLinearReads", "AlignedDwordLinearReads")
if args.read_cache:
    cpu_fields += ("TlbHits", "TlbMisses")
if args.write_cache:
    cpu_fields += ("WriteTlbHits", "WriteTlbMisses")
if args.arithmetic_paths:
    cpu_fields += ("ArithmeticRegister", "ArithmeticMemoryReadOnly", "ArithmeticMemoryWrite",
                   "WriteIntentReads", "SplitWriteIntentReads")
if args.decoder_paths:
    cpu_fields += ("DecodedInstructions", "PrefixedInstructions", "PrefixBytes",
                   "Address16", "Address32", "Address32Sib", "Address32Direct", "Address32PlainBase",
                   "MovRegister", "MovMemoryLoad", "MovMemoryStore")
machine_fields = ("DeviceAdvances", "Irqs")
pic_fields = ("Irq0RisingEdges", "Irq0AlreadyPending", "Irq0Acknowledged") if args.realtime_counters else ()
if args.realtime_counters:
    machine_fields += ("ClockUpdates", "IdleBoundaries")
bus_fields = ("BusByteReads", "BusByteWrites", "BusAlignedReads")
fields = cpu_fields + machine_fields + bus_fields + pic_fields
insert = "    public ulong " + ", ".join("Profile" + f for f in cpu_fields) + ";"
edit("Turtel.X86/Processor.Paging.cs", "    private const uint WriteProtect",
     insert + "\n    public readonly ulong[] ProfileOpcodes = new ulong[256];\n\n    private const uint WriteProtect")
if args.code_page_reuse:
    edit("Turtel.X86/Processor.Paging.cs", "private void ClearTranslations()\n    {",
         "private void ClearTranslations()\n    {\n        profileCodeTag = 0;")
    edit("Turtel.X86/Processor.Execution.cs", "    private ulong instructionFrame;",
         "    private ulong instructionFrame;\n    private uint profileCodeTag;\n    private ulong profileCodeMappingVersion;")
    translate_code_page = "        if (firstByte || page != instructionPage)\n        {"
    edit("Turtel.X86/Processor.Execution.cs",
         translate_code_page + "\n            ulong physical = TranslatePagedRead(linear);",
         translate_code_page + """
            uint tag = TranslationTag(linear, supervisor: false);
            ulong version = memory.AddressMappingVersion;
            bool canReuse = readTranslations is not null;
            if (firstByte && canReuse)
            {
                ProfilePagedCodeStarts++;
                if (profileCodeTag == tag && profileCodeMappingVersion == version)
                    ProfileReusableCodeStarts++;
            }
            ulong physical = TranslatePagedRead(linear);
            if (canReuse)
            {
                profileCodeTag = tag;
                profileCodeMappingVersion = version;
            }""")
if args.read_cache:
    edit("Turtel.X86/Processor.Paging.cs", "        if (entry.Tag != tag)\n        {",
         "        if (entry.Tag != tag)\n        {\n            ProfileTlbMisses++;")
    edit("Turtel.X86/Processor.Paging.cs", "        return entry.Frame | (address & PageMask);",
         "        else\n        {\n            ProfileTlbHits++;\n        }\n"
         "        return entry.Frame | (address & PageMask);")
if args.write_cache:
    edit("Turtel.X86/Processor.Paging.cs", "                physical = entry.Frame | (address & PageMask);",
         "                ProfileWriteTlbHits++;\n                physical = entry.Frame | (address & PageMask);")
    edit("Turtel.X86/Processor.Paging.cs", "        physical = 0;\n        return false;",
         "        ProfileWriteTlbMisses++;\n        physical = 0;\n        return false;")
for file, signature, update in (
    ("Faults", "        if (Shutdown)", "        ProfileSteps++;\n        if ((Cr0 & PagingEnable) != 0) ProfilePagedSteps++;"),
    ("Faults", "            DeliverFault(fault);", "            ProfileFaults++;"),
    ("Paging", "        bool user = !supervisor", "        ProfileWalks++;"),
    ("PaePaging", "        ulong pointer = directoryPointers", "        ProfilePaeWalks++;"),
    ("Execution", "            ContinueString(started);", "            ProfileRepContinuation++;"),
    ("Execution", "        if (lockPrefix && (repeat", "        ProfileOpcodes[opcode]++;"),
    ("Execution", "        if (offset - Eip >= 15)", "        ProfileFetches++;\n        if (offset != Eip && (unchecked(Cs.Base + offset) >> 12) == (unchecked(Cs.Base + offset - 1) >> 12)) ProfileSamePageFetches++;"),
    ("Paging", "        ulong value = ReadPhysical(TranslateLinear(linear,", "        ProfileReads++;\n        ProfileReadBytes += (uint)bytes;"),
):
    edit(f"Turtel.X86/Processor.{file}.cs", signature, update + "\n" + signature)
if args.arithmetic_paths:
    edit("Turtel.X86/Processor.Arithmetic.cs", "        uint left = ReadOperand(destination, bytes, writeIntent: writesResult);", """
        if (destination.IsRegister)
            ProfileArithmeticRegister++;
        else if (writesResult)
            ProfileArithmeticMemoryWrite++;
        else
            ProfileArithmeticMemoryReadOnly++;
        uint left = ReadOperand(destination, bytes, writeIntent: writesResult);""")
    edit("Turtel.X86/Processor.Paging.cs",
         "        ulong value = ReadPhysical(TranslateLinear(linear, supervisor, writeIntent), firstBytes);",
         """        if (writeIntent)
        {
            ProfileWriteIntentReads++;
            if (firstBytes != bytes)
                ProfileSplitWriteIntentReads++;
        }
        ulong value = ReadPhysical(TranslateLinear(linear, supervisor, writeIntent), firstBytes);""")
if args.decoder_paths:
    edit("Turtel.X86/Processor.Execution.cs", "        if (lockPrefix && (repeat", """        uint prefixBytes = unchecked(next - Eip - 1);
        ProfileDecodedInstructions++;
        if (prefixBytes != 0)
        {
            ProfilePrefixedInstructions++;
            ProfilePrefixBytes += prefixBytes;
        }
        if (lockPrefix && (repeat""")
    edit("Turtel.X86/Processor.Operands.cs", "        (uint offset, Segment defaultSegment) = address32", """        if (address32)
        {
            ProfileAddress32++;
            if (rm == 4)
                ProfileAddress32Sib++;
            else if (mode == 0 && rm == 5)
                ProfileAddress32Direct++;
            else if (mode == 0)
                ProfileAddress32PlainBase++;
        }
        else
        {
            ProfileAddress16++;
        }
        (uint offset, Segment defaultSegment) = address32""")
    edit("Turtel.X86/Processor.Execution.cs",
         "        byte modRm = Fetch(ref next);\n        Operand register = new((modRm >> 3) & 7);",
         """        byte modRm = Fetch(ref next);
        if ((modRm & 0xc0) == 0xc0)
            ProfileMovRegister++;
        else if ((opcode & 2) != 0)
            ProfileMovMemoryLoad++;
        else
            ProfileMovMemoryStore++;
        Operand register = new((modRm >> 3) & 7);""")
edit("Turtel.X86/Processor.Faults.cs", "            DispatchTaskDebugTrap();\n        }\n        catch",
     "            if (pendingString is null && !WaitingForFloatingPoint) ProfileRetired++;\n            DispatchTaskDebugTrap();\n        }\n        catch")
for file, signature, field in (
    ("Operands", "private Operand DecodeOperand(byte modRm, bool address32, Segment segmentOverride, ref uint next, uint stackBaseDelta = 0)", "OperandDecodes"),
    ("ControlTransfer", "private void Push(uint value, int bytes)", "Pushes"),
    ("ControlTransfer", "private uint Pop(int bytes)", "Pops"),
):
    mark = signature + "\n    {"
    edit(f"Turtel.X86/Processor.{file}.cs", mark, mark + f"\n        Profile{field}++;")
if args.instruction_paths:
    edit("Turtel.X86/Processor.Operands.cs",
         "        if (mode == 3)\n            return new Operand(rm);",
         """        if (mode == 3)
        {
            ProfileRegisterOperands++;
            return new Operand(rm);
        }
        ProfileMemoryOperands++;""")
    segment_resolution = "private uint ResolveSegmentAddress(SegmentState segment, uint offset, int bytes, bool write, bool stack)\n    {"
    edit("Turtel.X86/Processor.Operands.cs", segment_resolution, segment_resolution + """
        ProfileSegmentResolutions++;
        if ((Cr0 & ProtectionEnable) != 0 && segment.Base == 0 && segment.Limit == uint.MaxValue &&
            (segment.Attributes & 0x8e) == 0x82)
            ProfileFlatWritableData++;""")
    fetch_immediate = "private uint FetchImmediate(ref uint offset, int bytes)\n    {"
    edit("Turtel.X86/Processor.Execution.cs", fetch_immediate, fetch_immediate + """
        uint linear = unchecked(Cs.Base + offset);
        bool samePage = hasStableInstructionReads && offset - Eip <= 15U - (uint)bytes &&
            (ulong)offset + (uint)bytes - 1 <= Cs.Limit &&
            (linear & PageMask) <= PageMask + 1 - (uint)bytes;
        switch (bytes)
        {
            case 1: ProfileImmediate1++; break;
            case 2: ProfileImmediate2++; if (samePage) ProfileSamePageImmediate2++; break;
            case 4:
                ProfileImmediate4++;
                if (samePage)
                {
                    ProfileSamePageImmediate4++;
                    if ((linear & 3) == 0) ProfileAlignedSamePageImmediate4++;
                }
                break;
        }""")
    read_linear = "private ulong ReadLinearValue(uint linear, int bytes, bool supervisor = false, bool writeIntent = false)\n    {"
    edit("Turtel.X86/Processor.Paging.cs", read_linear, read_linear + """
        if (bytes == 4)
        {
            ProfileDwordLinearReads++;
            if ((linear & 3) == 0) ProfileAlignedDwordLinearReads++;
        }""")
write_linear = "    private void WriteLinear(uint linear, int bytes, ulong value, bool supervisor = false)\n    {"
edit("Turtel.X86/Processor.Paging.cs", write_linear,
     write_linear + "\n        ProfileWrites++;\n        ProfileWriteBytes += (uint)bytes;")
edit("SDX86.Core/AtMachine.cs", "    private readonly bool realtime;",
     "    public ulong ProfileDeviceAdvances, ProfileIrqs;\n    private readonly bool realtime;")
edit("SDX86.Core/AtMachine.cs", "            Processor.DeliverMaskableInterrupt(",
     "            ProfileIrqs++;\n            Processor.DeliverMaskableInterrupt(")
edit("SDX86.Core/AtMachine.cs", "        Tick = next;", "        ProfileDeviceAdvances++;\n        Tick = next;")
if args.realtime_counters:
    edit("SDX86.Core/AtMachine.cs", "    private readonly bool realtime;",
         "    public ulong ProfileClockUpdates, ProfileIdleBoundaries;\n    private readonly bool realtime;")
    edit("SDX86.Core/AtMachine.cs", "        Processor.AdvanceTimeStampCounter(elapsed - elapsedTimeStampTicks);",
         "        ProfileClockUpdates++;\n        Processor.AdvanceTimeStampCounter(elapsed - elapsedTimeStampTicks);")
    edit("SDX86.Core/AtMachine.cs", "            if (realtime || Ports.NextEvent is not ulong deadline)\n                return false;",
         "            if (realtime || Ports.NextEvent is not ulong deadline)\n"
         "            {\n                ProfileIdleBoundaries++;\n                return false;\n            }")
    edit("SDX86.Core/Pic8259Pair.cs", "    public bool InterruptPending",
         "    public ulong ProfileIrq0RisingEdges => master.ProfileIrq0RisingEdges;\n"
         "    public ulong ProfileIrq0AlreadyPending => master.ProfileIrq0AlreadyPending;\n"
         "    public ulong ProfileIrq0Acknowledged { get; private set; }\n\n"
         "    public bool InterruptPending")
    edit("SDX86.Core/Pic8259Pair.cs", "        int input = master.Acknowledge();",
         "        int input = master.Acknowledge();\n        if (input == 0) ProfileIrq0Acknowledged++;")
    edit("SDX86.Core/Pic8259Pair.cs", "    private readonly bool master;",
         "    public ulong ProfileIrq0RisingEdges, ProfileIrq0AlreadyPending;\n    private readonly bool master;")
    edit("SDX86.Core/Pic8259Pair.cs", "        bool rising = asserted && (inputLevels & bit) == 0;",
         "        bool rising = asserted && (inputLevels & bit) == 0;\n"
         "        if (master && input == 0 && rising)\n"
         "        {\n            ProfileIrq0RisingEdges++;\n"
         "            if ((requests & bit) != 0) ProfileIrq0AlreadyPending++;\n        }")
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
                     (("cpu", cpu_fields), ("machine", machine_fields), ("machine.Memory", bus_fields),
                      ("machine.Ports.Pic", pic_fields))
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
                        elapsed = profileClock.Elapsed.TotalSeconds, steps, boardTick = machine.Tick,
                        guestTsc = cpu.TimeStampCounter,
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
