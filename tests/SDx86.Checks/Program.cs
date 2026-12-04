using SDx86.Machine;
using SDx86.Host.Boot;
using System.Buffers.Binary;
using Turtel.x86;
using System.Text.Json;

if (args is ["--benchmark-rom", string benchmarkPath, string warmupCount, string measuredCount] &&
    int.TryParse(warmupCount, out int warmup) && warmup >= 0 &&
    int.TryParse(measuredCount, out int measured) && measured > 0)
{
    RomBenchmark.Run(benchmarkPath, warmup, measured);
    return 0;
}

if (args is ["--rom", string path])
{
    PrintRomSnapshot(path);
    return 0;
}

if (args is ["--clock-rom", string clockRom])
{
    PrintRomSnapshot(clockRom, runBoardClock: true);
    return 0;
}

if (args is ["--nic-rom", string nicRom])
{
    PrintRomSnapshot(nicRom, enableEthernet: true);
    return 0;
}

if (args is ["--scalar-native", string scalarReference])
{
    ArithmeticChecks.CompareNativeScalar(scalarReference);
    return 0;
}

if (args is ["--x87-softfloat", string referenceVectors])
{
    X87Checks.CompareSoftFloat(referenceVectors);
    return 0;
}

if (args is ["--x87-transcendentals", string transcendentalReference])
{
    X87Checks.CompareMpfrTranscendentals(transcendentalReference);
    return 0;
}

if (args is ["--x87-constants", string constantReference])
{
    X87Checks.CompareHostConstants(constantReference);
    return 0;
}

if (args is ["--pic-snapshot", string picScript])
{
    Console.WriteLine(JsonSerializer.Serialize(PicChecks.RunPortScript(picScript)));
    return 0;
}

if (args is ["--bios-edd-partial", string biosPath, string serviceDiskPath])
{
    AtaChecks.BiosReportsPartialExtendedRead(biosPath, serviceDiskPath);
    return 0;
}

if (args is ["--realtime-scale", string clockCli])
{
    ClockChecks.CompareRealtimeScale(clockCli);
    return 0;
}

if (args is ["--probe-linux", string kernelPath, string initrdPath])
    return ProbeLinuxEntry(kernelPath, initrdPath, 1000);

if (args is ["--probe-linux", string serialKernel, string serialInitrd, string serialLimit, string commandLine] &&
    int.TryParse(serialLimit, out int parsedSerialLimit) && parsedSerialLimit > 0)
    return ProbeLinuxEntry(serialKernel, serialInitrd, parsedSerialLimit, commandLine);

if (args is ["--probe-linux", string detailedKernel, string detailedInitrd, string stepLimit] &&
    int.TryParse(stepLimit, out int parsedLimit) && parsedLimit > 0)
    return ProbeLinuxEntry(detailedKernel, detailedInitrd, parsedLimit);

(string Name, Action Run)[] checks =
[
    (nameof(ResetState), ResetState),
    (nameof(RomAliases), RomAliases),
    (nameof(PhysicalMap), PhysicalMap),
    (nameof(AlignedRamReads), AlignedRamReads),
    (nameof(AlignedRamWrites), AlignedRamWrites),
    (nameof(A20Mask), A20Mask),
    (nameof(ResetVectorExecution), ResetVectorExecution),
    (nameof(IncompleteInstruction), IncompleteInstruction),
    (nameof(InstructionTooLong), InstructionTooLong),
    (nameof(MemoryOperandLimit), MemoryOperandLimit),
    (nameof(ArithmeticChecks.ExhaustiveByteArithmetic), ArithmeticChecks.ExhaustiveByteArithmetic),
    (nameof(ArithmeticChecks.DivideFaultPreservesRegisters), ArithmeticChecks.DivideFaultPreservesRegisters),
    (nameof(ArithmeticChecks.ShiftAndRotateCountBoundaries), ArithmeticChecks.ShiftAndRotateCountBoundaries),
    (nameof(ReportsCurrentProcessorIdentity), ReportsCurrentProcessorIdentity),
    (nameof(SystemChecks.TimestampMsrRoundTripAndReservedIndex), SystemChecks.TimestampMsrRoundTripAndReservedIndex),
    (nameof(SystemChecks.InvalidAndUnavailableOpcodes), SystemChecks.InvalidAndUnavailableOpcodes),
    (nameof(LinuxBootLayout), LinuxBootLayout),
    (nameof(LinuxBootRejectsInvalidInputs), LinuxBootRejectsInvalidInputs),
    (nameof(LinuxBootValidatesRuntimePlacement), LinuxBootValidatesRuntimePlacement),
    (nameof(LinuxBootProtectedEntry), LinuxBootProtectedEntry),
    (nameof(ControlTransferChecks.RepeatedMovePreservesPartialProgress), ControlTransferChecks.RepeatedMovePreservesPartialProgress),
    (nameof(ControlTransferChecks.ReloadsProtectedModeGdtAndSegment), ControlTransferChecks.ReloadsProtectedModeGdtAndSegment),
    (nameof(ControlTransferChecks.CodeTransferChecksPrivilegeBeforePresence), ControlTransferChecks.CodeTransferChecksPrivilegeBeforePresence),
    (nameof(ControlTransferChecks.PrivilegeStackLimitFaultUsesNewSelector), ControlTransferChecks.PrivilegeStackLimitFaultUsesNewSelector),
    (nameof(PicChecks.EdgePriorityAndEndOfInterrupt), PicChecks.EdgePriorityAndEndOfInterrupt),
    (nameof(PicChecks.CascadeServiceAndSpuriousSlave), PicChecks.CascadeServiceAndSpuriousSlave),
    (nameof(PicChecks.LevelInputAndAutoEoiRotation), PicChecks.LevelInputAndAutoEoiRotation),
    (nameof(PicChecks.PollAndSpecialMask), PicChecks.PollAndSpecialMask),
    (nameof(PagingChecks.ClassicPagesTranslateAndSetAccessBits), PagingChecks.ClassicPagesTranslateAndSetAccessBits),
    (nameof(PagingChecks.WriteTranslationInvalidationRestoresDirtyTracking), PagingChecks.WriteTranslationInvalidationRestoresDirtyTracking),
    (nameof(PagingChecks.PageProtectionAndSplitStoreRestart), PagingChecks.PageProtectionAndSplitStoreRestart),
    (nameof(PagingChecks.SplitReadModifyWriteAfterWriteProtectChange), PagingChecks.SplitReadModifyWriteAfterWriteProtectChange),
    (nameof(PagingChecks.RepeatedPortInputRestartsAfterPageFault), PagingChecks.RepeatedPortInputRestartsAfterPageFault),
    (nameof(PagingChecks.InstructionFetchChecksEachPageAndInvalidation), PagingChecks.InstructionFetchChecksEachPageAndInvalidation),
    (nameof(PagingChecks.InstructionStableBusStillWalksBetweenInstructions), PagingChecks.InstructionStableBusStillWalksBetweenInstructions),
    (nameof(PagingChecks.AddressDecodingChangeInvalidatesReadTranslations), PagingChecks.AddressDecodingChangeInvalidatesReadTranslations),
    (nameof(PagingChecks.SupervisorReadTranslationCannotAuthorizeUserRead), PagingChecks.SupervisorReadTranslationCannotAuthorizeUserRead),
    (nameof(PagingChecks.SupervisorInstructionTranslationCannotAuthorizeUserFetch), PagingChecks.SupervisorInstructionTranslationCannotAuthorizeUserFetch),
    (nameof(PagingChecks.PseLargePageAndReservedBits), PagingChecks.PseLargePageAndReservedBits),
    (nameof(PagingChecks.PaeUsesCachedRootsAnd36BitFrames), PagingChecks.PaeUsesCachedRootsAnd36BitFrames),
    (nameof(InterruptChecks.PicInterruptWakesHaltedRealModeProcessor), InterruptChecks.PicInterruptWakesHaltedRealModeProcessor),
    (nameof(InterruptChecks.ProtectedInterruptAndTrapGateFrames), InterruptChecks.ProtectedInterruptAndTrapGateFrames),
    (nameof(InterruptChecks.DoubleFaultFrameAndShutdownReset), InterruptChecks.DoubleFaultFrameAndShutdownReset),
    (nameof(InterruptChecks.RepeatedStoreDataBreakpointHasOneIterationDelay), InterruptChecks.RepeatedStoreDataBreakpointHasOneIterationDelay),
    (nameof(InterruptChecks.GeneralDetectFaultRestartsDebugRegisterAccess), InterruptChecks.GeneralDetectFaultRestartsDebugRegisterAccess),
    (nameof(InterruptChecks.NmiMaskAndInterruptShadow), InterruptChecks.NmiMaskAndInterruptShadow),
    (nameof(InterruptChecks.ByteAndWidePortIo), InterruptChecks.ByteAndWidePortIo),
    (nameof(ControlTransferChecks.LoadsLocalAndTaskDescriptors), ControlTransferChecks.LoadsLocalAndTaskDescriptors),
    (nameof(UartChecks.DivisorAndTransmitTiming), UartChecks.DivisorAndTransmitTiming),
    (nameof(UartChecks.FifoTransmitInterruptTiming), UartChecks.FifoTransmitInterruptTiming),
    (nameof(UartChecks.ReceiveFifoAndTimeout), UartChecks.ReceiveFifoAndTimeout),
    (nameof(UartChecks.SerialLoopbackAndIrqRouting), UartChecks.SerialLoopbackAndIrqRouting),
    (nameof(UartChecks.ReceiveTimeoutRoutesThroughIrq4), UartChecks.ReceiveTimeoutRoutesThroughIrq4),
    (nameof(AtaChecks.ResetIdentifyAndIrqAcknowledgment), AtaChecks.ResetIdentifyAndIrqAcknowledgment),
    (nameof(AtaChecks.SectorTransfersAndChsRollover), AtaChecks.SectorTransfersAndChsRollover),
    (nameof(AtaChecks.InvalidAddressAndHostFailure), AtaChecks.InvalidAddressAndHostFailure),
    (nameof(AtaChecks.SecondSectorReadFailureKeepsTaskFile), AtaChecks.SecondSectorReadFailureKeepsTaskFile),
    (nameof(Ne2000Checks.StationPromAndRemoteDma), Ne2000Checks.StationPromAndRemoteDma),
    (nameof(Ne2000Checks.ConfiguredStationAddressSurvivesReset), Ne2000Checks.ConfiguredStationAddressSurvivesReset),
    (nameof(Ne2000Checks.RingWrapFilteringAndOverrun), Ne2000Checks.RingWrapFilteringAndOverrun),
    (nameof(Ne2000Checks.ReceivesAfterBoundaryWrap), Ne2000Checks.ReceivesAfterBoundaryWrap),
    (nameof(Ne2000Checks.TransmitAndInternalLoopback), Ne2000Checks.TransmitAndInternalLoopback),
    (nameof(ClockChecks.PitRateGeneratorCountLatchAndReadBack), ClockChecks.PitRateGeneratorCountLatchAndReadBack),
    (nameof(ClockChecks.PitOddSquareWaveAndBcdTerminalCount), ClockChecks.PitOddSquareWaveAndBcdTerminalCount),
    (nameof(ClockChecks.RtcPeriodicCalendarAlarmAndSetMode), ClockChecks.RtcPeriodicCalendarAlarmAndSetMode),
    (nameof(ClockChecks.RtcCalendarWrapPreservesAlarm), ClockChecks.RtcCalendarWrapPreservesAlarm),
    (nameof(ClockChecks.HaltFastForwardAndTimestampReplay), ClockChecks.HaltFastForwardAndTimestampReplay),
    (nameof(ClockChecks.RealtimeHaltAndGuestTimestampWrite), ClockChecks.RealtimeHaltAndGuestTimestampWrite),
    (nameof(ClockChecks.RealtimeOverdueEventsCoalesce), ClockChecks.RealtimeOverdueEventsCoalesce),
    (nameof(ClockChecks.RealtimePeripheralsShareDeadlines), ClockChecks.RealtimePeripheralsShareDeadlines),
    (nameof(ControlTransferChecks.RepeatedCompareRestoresFlagsOnFault), ControlTransferChecks.RepeatedCompareRestoresFlagsOnFault),
    (nameof(ControlTransferChecks.LockRejectsRegisterDestination), ControlTransferChecks.LockRejectsRegisterDestination),
    (nameof(X87Checks.ResetAndExtendedRegisterTransfer), X87Checks.ResetAndExtendedRegisterTransfer),
    (nameof(X87Checks.PrecisionAndDirectedRounding), X87Checks.PrecisionAndDirectedRounding),
    (nameof(X87Checks.QuietNaNTakesPrecedenceOverDenormal), X87Checks.QuietNaNTakesPrecedenceOverDenormal),
    (nameof(X87Checks.OrderedMemoryComparisonPrioritizesInvalid), X87Checks.OrderedMemoryComparisonPrioritizesInvalid),
    (nameof(X87Checks.UnmaskedInvalidDividePreservesStack), X87Checks.UnmaskedInvalidDividePreservesStack),
    (nameof(X87Checks.SavesAndRestoresX87Environment), X87Checks.SavesAndRestoresX87Environment),
    (nameof(X87Checks.CompareAndExamineX87Sign), X87Checks.CompareAndExamineX87Sign),
    (nameof(X87Checks.X87RemainderQuotient), X87Checks.X87RemainderQuotient),
    (nameof(X87Checks.X87ExtractAndScaleExceptions), X87Checks.X87ExtractAndScaleExceptions),
    (nameof(X87Checks.X87TrigonometryRangeAndStack), X87Checks.X87TrigonometryRangeAndStack),
    (nameof(X87Checks.X87LogarithmOfZero), X87Checks.X87LogarithmOfZero),
    (nameof(X87Checks.LegacyFloatingPointIrqResumesWait), X87Checks.LegacyFloatingPointIrqResumesWait),
    (nameof(X87Checks.ReservedX87EncodingRaisesInvalidOpcode), X87Checks.ReservedX87EncodingRaisesInvalidOpcode),
    (nameof(X87Checks.MaskedAndUnmaskedStackOverflow), X87Checks.MaskedAndUnmaskedStackOverflow)
];
int failures = 0;
foreach ((string name, Action run) in checks)
{
    try
    {
        run();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception error)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {name}: {error}");
    }
}

Console.WriteLine($"{checks.Length - failures} passed, {failures} failed");
return failures == 0 ? 0 : 1;

static void PrintRomSnapshot(string path, bool runBoardClock = false, bool enableEthernet = false)
{
    var machine = new AtMachine(16, File.ReadAllBytes(path), enableEthernet: enableEthernet);
    BoardMemory board = machine.Memory;
    Processor cpu = machine.Processor;
    int limit = runBoardClock ? 2_000_000 : 256;
    for (int steps = 0; cpu.InstructionLinearAddress != 0xf0800; steps++)
    {
        if (steps == limit || cpu.Shutdown)
            throw new InvalidOperationException($"The ROM stopped at {cpu.Cs.Selector:X4}:{cpu.Eip:X8} after {steps} steps (shutdown={cpu.Shutdown}).");
        if (!runBoardClock)
            cpu.Step();
        else if (!machine.Advance())
            throw new InvalidOperationException($"The board cannot advance from {cpu.Cs.Selector:X4}:{cpu.Eip:X8} at tick {machine.Tick}.");
    }

    string[] registerNames = ["EAX", "ECX", "EDX", "EBX", "ESP", "EBP", "ESI", "EDI"];
    var snapshot = new Dictionary<string, object>();
    for (int index = 0; index < registerNames.Length; index++)
        snapshot.Add(registerNames[index], cpu.GeneralRegisters[index]);
    int[] memory = new int[8];
    for (int index = 0; index < memory.Length; index++)
        memory[index] = board.ReadByte(0x200 + (ulong)index);
    snapshot.Add("EFLAGS", cpu.EFlags);
    snapshot.Add("memory", memory);
    Console.WriteLine(JsonSerializer.Serialize(snapshot));
}

static void ReportsCurrentProcessorIdentity()
{
    byte[] rom = new byte[65536];
    // MOV EAX,0; CPUID; MOV EAX,1; CPUID; MOV EAX,80000000h; CPUID.
    byte[] program = [0x66, 0xb8, 0, 0, 0, 0, 0x0f, 0xa2, 0x66, 0xb8, 1, 0, 0, 0, 0x0f, 0xa2,
        0x66, 0xb8, 0, 0, 0, 0x80, 0x0f, 0xa2];
    program.CopyTo(rom, 0);
    new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
    var cpu = new Processor(new BoardMemory(2, rom));
    cpu.Step();
    cpu.Step();
    cpu.Step();
    Equal(2u, cpu.GeneralRegisters[0]);
    Span<byte> vendor = stackalloc byte[12];
    BinaryPrimitives.WriteUInt32LittleEndian(vendor, cpu.GeneralRegisters[3]);
    BinaryPrimitives.WriteUInt32LittleEndian(vendor[4..], cpu.GeneralRegisters[2]);
    BinaryPrimitives.WriteUInt32LittleEndian(vendor[8..], cpu.GeneralRegisters[1]);
    Equal("TurtelInside", System.Text.Encoding.ASCII.GetString(vendor));

    cpu.Step();
    cpu.Step();
    Equal(0x610u, cpu.GeneralRegisters[0]);
    Equal(0x817du, cpu.GeneralRegisters[2]);
    Equal(0u, cpu.GeneralRegisters[1]);
    Equal(0u, cpu.GeneralRegisters[3]);

    cpu.Step();
    cpu.Step();
    Equal(1u, cpu.GeneralRegisters[0]);
    Equal(0u, cpu.GeneralRegisters[1]);
    Equal(0u, cpu.GeneralRegisters[2]);
    Equal(0u, cpu.GeneralRegisters[3]);
}

static void ResetState()
{
    var cpu = new Processor(new BoardMemory(2));
    Equal(0xffff_fff0u, cpu.InstructionLinearAddress);
    Equal(0xfff0u, cpu.Eip);
    Equal(2u, cpu.EFlags);
    Equal(0x6000_0010u, cpu.Cr0);
    Equal(0u, cpu.Cr2);
    Equal(0u, cpu.Cr3);
    Equal(0u, cpu.Cr4);
    Equal(new SegmentState(0xf000, 0xffff_0000, 0xffff, 0x93), cpu.Cs);
    var data = new SegmentState(0, 0, 0xffff, 0x93);
    foreach (SegmentState segment in new[] { cpu.Ss, cpu.Ds, cpu.Es, cpu.Fs, cpu.Gs })
        Equal(data, segment);
    Equal(new DescriptorTable(0, 0xffff), cpu.Gdtr);
    Equal(new DescriptorTable(0, 0xffff), cpu.Idtr);
    ReadOnlySpan<uint> expectedRegisters = [0, 0, 0x610, 0, 0, 0, 0, 0];
    for (int index = 0; index < expectedRegisters.Length; index++)
        Equal(expectedRegisters[index], cpu.GeneralRegisters[index]);
}

static void RomAliases()
{
    byte[] image = new byte[65536];
    image[0] = 0x73;
    image[0xfff0] = 0xea;
    image[0xffff] = 0xfa;
    var board = new BoardMemory(2, image);
    image[0xfff0] = 0;
    Equal((byte)0x73, board.ReadByte(0x000f_0000));
    Equal((byte)0x73, board.ReadByte(0xffff_0000));
    Equal((byte)0xea, board.ReadByte(0x000f_fff0));
    Equal((byte)0xea, board.ReadByte(0xffff_fff0));
    board.WriteByte(0x000f_fff0, 0);
    board.WriteByte(0xffff_fff0, 0);
    Equal((byte)0xea, board.ReadByte(0xffff_fff0));
    Equal((byte)0xfa, board.ReadByte(0xffff_ffff));
    Equal((byte)0xff, board.ReadByte(0x1_ffff_ffff));
    Throws<ArgumentException>(() => new BoardMemory(2, new byte[65535]));
}

static void PhysicalMap()
{
    var board = new BoardMemory(2);
    Equal(0x20_0000UL, board.RamEnd);
    foreach (ulong address in new ulong[] { 0, 0x9_ffff, 0x10_0000, 0x1f_ffff })
    {
        Equal((byte)0, board.ReadByte(address));
        board.WriteByte(address, 0x4a);
        Equal((byte)0x4a, board.ReadByte(address));
    }

    foreach (ulong address in new ulong[] { 0xa_0000, 0xe_ffff, 0xf_0000, 0xf_ffff, 0x20_0000, 0xffff_fff0, 0x1_0000_0000 })
    {
        board.WriteByte(address, 0);
        Equal((byte)0xff, board.ReadByte(address));
    }
}

static void AlignedRamReads()
{
    var memory = new BoardMemory(2, new byte[BoardMemory.SystemRomSize]);
    memory.LoadRam(0x0200, [0xef, 0xcd, 0xab, 0x89, 0x67, 0x45, 0x23, 0x01]);
    memory.LoadRam(0x0009_fffc, [0x78, 0x56, 0x34, 0x12]);
    Equal(true, memory.TryReadAligned(0x0200, 8, out ulong quadWord));
    Equal(0x0123_4567_89ab_cdefUL, quadWord);
    Equal(true, memory.TryReadAligned(0x0009_fffc, 4, out ulong lastDword));
    Equal(0x1234_5678UL, lastDword);
    Equal(false, memory.TryReadAligned(0x0201, 4, out _));
    Equal(false, memory.TryReadAligned(BoardMemory.ConventionalRamEnd, 8, out _));
    Equal(false, memory.TryReadAligned(BoardMemory.SystemRomBase, 4, out _));
    Equal(false, memory.TryReadAligned(BoardMemory.ResetRomBase, 8, out _));

    memory.A20Enabled = false;
    Equal(true, memory.TryReadAligned(0x0010_0200, 4, out ulong alias));
    Equal(0x89ab_cdefUL, alias);
}

static void AlignedRamWrites()
{
    var memory = new BoardMemory(2, new byte[BoardMemory.SystemRomSize]);
    Equal(true, memory.TryWriteAligned(0x0200, 8, 0x0123_4567_89ab_cdef));
    Equal(true, memory.TryWriteAligned(0x0009_fffc, 4, 0xfedc_ba98_7654_3210));
    byte[] expected = [0xef, 0xcd, 0xab, 0x89, 0x67, 0x45, 0x23, 0x01];
    for (int i = 0; i < expected.Length; i++)
        Equal(expected[i], memory.ReadByte(0x0200 + (uint)i));
    Equal((byte)0x10, memory.ReadByte(0x0009_fffc));
    Equal((byte)0x76, memory.ReadByte(0x0009_ffff));
    Equal(false, memory.TryWriteAligned(0x0201, 4, 0));
    Equal((byte)0xcd, memory.ReadByte(0x0201));
    Equal(false, memory.TryWriteAligned(BoardMemory.ConventionalRamEnd, 8, 0));
    Equal(false, memory.TryWriteAligned(BoardMemory.SystemRomBase, 4, uint.MaxValue));
    Equal((byte)0, memory.ReadByte(BoardMemory.SystemRomBase));
    Equal(false, memory.TryWriteAligned(BoardMemory.ResetRomBase, 8, ulong.MaxValue));
    Equal(false, memory.TryWriteAligned(memory.RamEnd, 4, 0));

    memory.A20Enabled = false;
    Equal(true, memory.TryWriteAligned(0x0010_0200, 4, 0x1234_5678));
    Equal((byte)0x78, memory.ReadByte(0x0200));
    Equal((byte)0x12, memory.ReadByte(0x0203));
    memory.A20Enabled = true;
    Equal((byte)0, memory.ReadByte(0x0010_0200));
}

static void A20Mask()
{
    var board = new BoardMemory(4);
    board.WriteByte(0x20_0001, 0x11);
    board.WriteByte(0x30_0001, 0x22);
    board.A20Enabled = false;
    Equal((byte)0x11, board.ReadByte(0x30_0001));
    board.WriteByte(0x30_0001, 0x33);
    board.A20Enabled = true;
    Equal((byte)0x33, board.ReadByte(0x20_0001));
    Equal((byte)0x22, board.ReadByte(0x30_0001));
}

static void ResetVectorExecution()
{
    byte[] rom = new byte[65536];
    // JMP F000:0400 from the high reset alias, then MOV AX,1234 and NOP from the low alias.
    new byte[] { 0xea, 0x00, 0x04, 0x00, 0xf0 }.CopyTo(rom, 0xfff0);
    new byte[] { 0xb8, 0x34, 0x12, 0x90 }.CopyTo(rom, 0x0400);
    var cpu = new Processor(new BoardMemory(2, rom));
    cpu.Step();
    Equal(0x000f_0400u, cpu.InstructionLinearAddress);
    Equal(0x000f_0000u, cpu.Cs.Base);
    cpu.Step();
    Equal(0x1234u, cpu.GeneralRegisters[0]);
    cpu.Step();
    Equal(0x0404u, cpu.Eip);
    cpu.Reset();
    Equal(0xffff_fff0u, cpu.InstructionLinearAddress);
    Equal(0u, cpu.GeneralRegisters[0]);
}

static void IncompleteInstruction()
{
    byte[] rom = new byte[65536];
    // Jump to the last byte of the ROM where the immediate cannot be fetched.
    new byte[] { 0xea, 0xff, 0xff, 0x00, 0xf0 }.CopyTo(rom, 0xfff0);
    rom[0xffff] = 0xb8;
    var cpu = new Processor(new BoardMemory(2, rom));
    cpu.Step();
    Throws<CpuFault>(cpu.ExecuteInstruction);
    Equal(0xffffu, cpu.Eip);
    Equal(0u, cpu.GeneralRegisters[0]);
}

static void InstructionTooLong()
{
    byte[] rom = new byte[65536];
    new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
    // Fourteen operand-size prefixes and an opcode fit. Fifteen prefixes and an opcode do not.
    Array.Fill(rom, (byte)0x66, 0, 14);
    rom[14] = 0x90;
    Array.Fill(rom, (byte)0x66, 15, 15);
    rom[30] = 0x90;
    var cpu = new Processor(new BoardMemory(2, rom));
    cpu.Step();
    cpu.Step();
    Equal(15u, cpu.Eip);
    Throws<CpuFault>(cpu.ExecuteInstruction);
    Equal(15u, cpu.Eip);
}

static void MemoryOperandLimit()
{
    byte[] rom = new byte[65536];
    new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
    // MOV AX,1234; MOV [FFFF],AX. The whole word must fit before writing the first byte.
    new byte[] { 0xb8, 0x34, 0x12, 0x89, 0x06, 0xff, 0xff }.CopyTo(rom, 0);
    var board = new BoardMemory(2, rom);
    var cpu = new Processor(board);
    cpu.Step();
    cpu.Step();
    Throws<CpuFault>(cpu.ExecuteInstruction);
    Equal(3u, cpu.Eip);
    Equal((byte)0, board.ReadByte(0xffff));
}

static int ProbeLinuxEntry(string kernelPath, string initrdPath, int limit, string? commandLine = null)
{
    var machine = new AtMachine();
    Processor cpu = machine.Processor;
    LinuxBootEntry entry = LinuxBoot.Load(machine.Memory, File.ReadAllBytes(kernelPath),
        File.ReadAllBytes(initrdPath), commandLine ?? "console=ttyS0,115200");
    entry.Enter(cpu);
    Console.WriteLine($"Entry EIP=0x{cpu.Eip:X8} CS=0x{cpu.Cs.Selector:X4} ESI=0x{cpu.GeneralRegisters[6]:X8}");
    using Stream serial = Console.OpenStandardOutput();
    for (int step = 0; step < limit; step++)
    {
        try
        {
            bool advanced = machine.Advance();
            if (commandLine is not null)
            {
                while (machine.Ports.TryReadSerialOutput(out byte value))
                    serial.WriteByte(value);
            }
            if (!advanced)
            {
                Console.WriteLine($"Processor is idle at EIP=0x{cpu.Eip:X8}, tick {machine.Tick}.");
                return 0;
            }
        }
        catch (Exception error) when (error is NotSupportedException or CpuPageFault)
        {
            Console.Error.WriteLine($"Stopped after {step} instructions at EIP=0x{cpu.Eip:X8}. {error.Message}");
            return 2;
        }
    }

    serial.Flush();
    Console.WriteLine($"Probe reached its {limit}-step limit at {cpu.Cs.Selector:X4}:{cpu.Eip:X8}, " +
        $"EFLAGS={cpu.EFlags:X8}, ESP={cpu.GeneralRegisters[4]:X8}, tick {machine.Tick}, TSC={cpu.TimeStampCounter}.");
    return 0;
}

static void LinuxBootLayout()
{
    var board = new BoardMemory(16);
    byte[] image = TestKernelImage();
    var result = LinuxBoot.Load(board, image, [0x33, 0x70, 0xcc], "quiet é");
    Equal(0x80_0000u, result.InstructionPointer);
    Equal(0x1_0000u, result.BootParamsAddress);
    Equal(0x1_0000u, result.StackPointer);
    Equal(0x8000u, result.GdtBase);
    Equal((ushort)31, result.GdtLimit);
    Equal(0x00cf_9b00_0000_ffffUL, ReadLittleEndian(board, 0x8010, 8));
    Equal(0x00cf_9300_0000_ffffUL, ReadLittleEndian(board, 0x8018, 8));
    Equal(0UL, ReadLittleEndian(board, 0x8000, 8));

    const uint zeroPage = 0x1_0000;
    Equal((byte)0, board.ReadByte(zeroPage + 0x1ef));
    Equal(3UL, ReadLittleEndian(board, zeroPage + 0x1e8, 1));
    Equal(0xffUL, ReadLittleEndian(board, zeroPage + 0x210, 1));
    Equal(0x80_0000UL, ReadLittleEndian(board, zeroPage + 0x214, 4));
    Equal(0xff_f000UL, ReadLittleEndian(board, zeroPage + 0x218, 4));
    Equal(3UL, ReadLittleEndian(board, zeroPage + 0x21c, 4));
    Equal(0x2_0000UL, ReadLittleEndian(board, zeroPage + 0x228, 4));
    Equal(0xa_0000UL, ReadLittleEndian(board, zeroPage + 0x2d8, 8));
    Equal(2UL, ReadLittleEndian(board, zeroPage + 0x2f4, 4));
    Equal(0x10_0000UL, ReadLittleEndian(board, zeroPage + 0x2f8, 8));
    Equal(0xf0_0000UL, ReadLittleEndian(board, zeroPage + 0x300, 8));
    Equal(1UL, ReadLittleEndian(board, zeroPage + 0x308, 4));
    Equal(0xa9c3_2074_6569_7571UL, ReadLittleEndian(board, 0x2_0000, 8));
    Equal((byte)0, board.ReadByte(0x2_0008));
    Equal(0xcc_7033UL, ReadLittleEndian(board, 0xff_f000, 3));
    Equal(0xefbe_addeUL, ReadLittleEndian(board, result.InstructionPointer, 4));

    var fallbackBoard = new BoardMemory(8);
    Throws<InvalidDataException>(() => LinuxBoot.Load(fallbackBoard, image, [], ""));

    image[0x234] = 0;
    result = LinuxBoot.Load(board, image, [], "");
    Equal(0x10_0000u, result.InstructionPointer);
}

static void LinuxBootProtectedEntry()
{
    var board = new BoardMemory(16) { A20Enabled = false };
    var processor = new Processor(board);
    var image = new byte[0xa20];
    TestKernelImage().CopyTo(image, 0);
    byte[] program =
    [
        0xb8, 0x78, 0x56, 0x34, 0x12,       // MOV EAX,12345678h
        0x66, 0xbb, 0x44, 0x33,             // MOV BX,3344h
        0x89, 0x05, 0, 0, 3, 0,            // MOV [30000h],EAX
        0x2e, 0x89, 0x05, 0, 0, 3, 0       // MOV CS:[30000h],EAX (invalid write)
    ];
    program.CopyTo(image, 0xa00);
    LinuxBootEntry entry = LinuxBoot.Load(board, image, [], "console=ttyS0");
    Equal(true, board.A20Enabled);
    entry.Enter(processor);
    Equal(new DescriptorTable(0x8000, 31), processor.Gdtr);
    Equal(new SegmentState(0x10, 0, uint.MaxValue, 0xc09b), processor.Cs);
    Equal(new SegmentState(0x18, 0, uint.MaxValue, 0xc093), processor.Ss);
    Equal(processor.Ss, processor.Ds);
    Equal(processor.Ds, processor.Es);
    Equal(2u, processor.EFlags);
    Equal(0x6000_0011u, processor.Cr0);
    ReadOnlySpan<uint> initialRegisters = [0, 0, 0, 0, entry.StackPointer, 0, entry.BootParamsAddress, 0];
    for (int index = 0; index < initialRegisters.Length; index++)
        Equal(initialRegisters[index], processor.GeneralRegisters[index]);

    processor.Step();
    processor.Step();
    processor.Step();
    Equal(0x1234_5678u, processor.GeneralRegisters[0]);
    Equal(0x3344u, processor.GeneralRegisters[3]);
    Equal(0x1234_5678UL, ReadLittleEndian(board, 0x30000, 4));
    Equal(entry.InstructionPointer + 15, processor.Eip);
    Throws<CpuFault>(processor.ExecuteInstruction);
    Equal(entry.InstructionPointer + 15, processor.Eip);
}

static void LinuxBootRejectsInvalidInputs()
{
    byte[] image = TestKernelImage();
    BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(0x258), 0x20_0000);
    var board = new BoardMemory(8);
    board.WriteByte(0x10000, 0x5a);
    Throws<InvalidDataException>(() => LinuxBoot.Load(board, image.AsSpan(0, 0x200), [], ""));
    Throws<InvalidDataException>(() => LinuxBoot.Load(board, image.AsSpan(0, 0xa00), [], ""));
    Throws<ArgumentException>(() => LinuxBoot.Load(board, image, [], new string('é', 9)));
    Throws<ArgumentException>(() => LinuxBoot.Load(board, image, [], "x\0y"));
    Throws<InvalidDataException>(() => LinuxBoot.Load(board, image, new byte[0x20_0001], ""));
    image[0x236] = 1;
    Throws<InvalidDataException>(() => LinuxBoot.Load(board, image, [], ""));
    Equal((byte)0x5a, board.ReadByte(0x10000));

    board.WriteByte(0x9ffff, 0x5a);
    Throws<ArgumentOutOfRangeException>(() => board.LoadRam(0x9ffff, [0x22, 0x33]));
    Equal((byte)0x5a, board.ReadByte(0x9ffff));
}

static void LinuxBootValidatesRuntimePlacement()
{
    byte[] image = TestKernelImage();
    var board = new BoardMemory(16) { A20Enabled = false };
    board.WriteByte(0x10000, 0x5a);
    BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0x260), 0xc0_0000);
    Throws<InvalidDataException>(() => LinuxBoot.Load(board, image, [], ""));
    Equal((byte)0x5a, board.ReadByte(0x10000));
    Equal(false, board.A20Enabled);

    // A preferred address above 8 MiB rounds up to 10 MiB. A 6 MiB footprint
    // then fits exactly, with no room for an initrd above it.
    BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(0x258), 0x80_0001);
    BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0x260), 0x60_0000);
    Throws<InvalidDataException>(() => LinuxBoot.Load(board, image, [0x70], ""));
    Equal((byte)0x5a, board.ReadByte(0x10000));
    Equal(false, board.A20Enabled);
    Equal(0x20_0000u, LinuxBoot.Load(board, image, [], "").InstructionPointer);

    BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(0x258), ulong.MaxValue);
    Throws<InvalidDataException>(() => LinuxBoot.Load(board, image, [], ""));
}

static byte[] TestKernelImage()
{
    var image = new byte[0xa04];
    image[0x1ef] = 0xff; // The on-disk sentinel must stay out of boot_params.
    image[0x200] = 0xeb;
    image[0x201] = 0x6a;
    image[0x211] = 1;
    image[0x234] = 1;
    BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(0x1fe), 0xaa55);
    BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0x202), 0x5372_6448);
    BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(0x206), 0x020f);
    BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0x22c), 0xff_ffff);
    BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0x230), 0x20_0000);
    BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0x238), 16);
    BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(0x258), 0x80_0000);
    BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0x260), 0x40_0000);
    BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0xa00), 0xefbe_adde);
    return image;
}

static ulong ReadLittleEndian(BoardMemory board, ulong address, int bytes)
{
    ulong result = 0;
    for (int index = 0; index < bytes; index++)
        result |= (ulong)board.ReadByte(address + (uint)index) << (index * 8);
    return result;
}

static void Equal<T>(T expected, T actual) where T : IEquatable<T>
{
    if (!expected.Equals(actual))
        throw new InvalidOperationException($"Expected {expected}, got {actual}.");
}

static void Throws<T>(Action action) where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}
