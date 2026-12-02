using System.Buffers.Binary;
using System.Globalization;
using SDx86.Machine;
using Turtel.x86;

internal static class X87Checks
{
    public static void ResetAndExtendedRegisterTransfer()
    {
        byte[] code =
        [
            0xdb, 0xe3,             // FNINIT
            0xdb, 0x2e, 0, 0x02,    // FLD tword [200h]
            0xdb, 0x3e, 0x10, 0x02  // FSTP tword [210h]
        ];
        (BoardMemory board, Processor cpu) = Prepare(code);
        Require(cpu.FpuControlWord == 0x40 && cpu.FpuStatusWord == 0 && cpu.FpuTagWord == 0x5555,
            "Hardware reset must preserve the documented x87 reset words.");
        foreach (Extended80 value in cpu.FpuRegisters)
            Require(value == default, "Hardware reset must set every physical register to positive zero.");

        cpu.Step();
        Require(cpu.FpuControlWord == 0x037f && cpu.FpuTagWord == 0xffff, "FNINIT must set the default control and empty tags.");
        var original = new Extended80(0x8000_0000_0000_0001, 0x3fff);
        WriteExtended(board, 0x200, original);
        cpu.Step();
        Require(cpu.FpuRegisters[7] == original && cpu.FpuStatusWord == 0x3800 && cpu.FpuTagWord == 0x3fff,
            "FLD must retain the 64th significand bit and set the physical stack tag.");
        cpu.Step();
        Require(ReadExtended(board, 0x210) == original && cpu.FpuTagWord == 0xffff && cpu.FpuStatusWord == 0,
            "FSTP must preserve all 80 bits before popping the stack.");
    }

    public static void PrecisionAndDirectedRounding()
    {
        var one = new Extended80(0x8000_0000_0000_0000, 0x3fff);
        var oneUlpAtExtendedPrecision = new Extended80(0x8000_0000_0000_0000, 0x3fc0);
        var exact = Evaluate(0, 0x037f, one, oneUlpAtExtendedPrecision);
        Require(exact == (new Extended80(0x8000_0000_0000_0001, 0x3fff), (ushort)0),
            "The full extended calculation must retain the low significand bit.");
        var rounded53 = Evaluate(0, 0x027f, one, oneUlpAtExtendedPrecision);
        Require(rounded53 == (one, (ushort)0x20), "At 53-bit precision the addition must round to 1 and set PE.");
        var rounded24Up = Evaluate(0, 0x087f, one, oneUlpAtExtendedPrecision);
        Require(rounded24Up == (new Extended80(0x8000_0100_0000_0000, 0x3fff), (ushort)0x20),
            "Round toward positive infinity at 24-bit precision must set the next single-precision bit.");

        var three = new Extended80(0xc000_0000_0000_0000, 0x4000);
        var division = Evaluate(3, 0x037f, one, three);
        Require(division == (new Extended80(0xaaaa_aaaa_aaaa_aaab, 0x3ffd), (ushort)0x20),
            "Division must round the exact rational 1/3 to the nearest extended significand.");
    }

    public static void QuietNaNTakesPrecedenceOverDenormal()
    {
        var quietNaN = new Extended80(0xc000_0000_0000_0123, 0x7fff);
        var denormal = new Extended80(1, 0);
        foreach (ushort control in new ushort[] { 0x037f, 0x037d })
        {
            foreach (bool nanOnTop in new[] { false, true })
            {
                CheckAdd([0xd8, 0xc1], nanOnTop, memorySource: false, control);
                CheckAdd([0xd8, 0x06, 0x30, 2], nanOnTop, memorySource: true, control);
            }
        }

        void CheckAdd(byte[] instruction, bool nanOnTop, bool memorySource, ushort control)
        {
            byte[] code =
            [
                0xdb, 0xe3,             // FNINIT
                0xdb, 0x2e, 0x10, 2,    // FLD tword [210h]
                0xdb, 0x2e, 0x20, 2,    // FLD tword [220h]
                0xdb, 0xe2,             // FNCLEX discards any flags from loading the operands.
                0xd9, 0x2e, 0, 2,       // FLDCW [200h]
                .. instruction,
                0x9b                    // FWAIT
            ];
            (BoardMemory board, Processor cpu) = Prepare(code);
            board.LoadRam(0x200, [(byte)control, (byte)(control >> 8)]);
            Extended80 source = nanOnTop ? denormal : quietNaN;
            WriteExtended(board, 0x210, source);
            WriteExtended(board, 0x220, nanOnTop ? quietNaN : denormal);
            board.LoadRam(0x230, nanOnTop ? [1, 0, 0, 0] : [1, 0, 0xc0, 0x7f]);

            for (int step = 0; step < 5; step++)
                cpu.Step();
            ushort tags = cpu.FpuTagWord;
            cpu.Step();
            cpu.Step();

            var expected = memorySource && !nanOnTop
                ? new Extended80(0xc000_0100_0000_0000, 0x7fff)
                : quietNaN;
            Require(cpu.FpuRegisters[6] == expected && cpu.FpuRegisters[7] == source,
                "FADD must propagate the quiet NaN and preserve the other stack register.");
            Require(cpu.FpuStatusWord == 0x3000 && cpu.FpuTagWord == tags && !cpu.WaitingForFloatingPoint,
                "The denormal must leave no exception flags or pending error. TOP and tags must be unchanged.");
        }
    }

    public static void OrderedMemoryComparisonPrioritizesInvalid()
    {
        var quietNaN = new Extended80(0xc000_0000_0000_0123, 0x7fff);
        foreach (bool invalidMasked in new[] { false, true })
        {
            (BoardMemory board, Processor cpu) = Prepare(
            [
                0xdb, 0xe3,            // FNINIT
                0xdb, 0x2e, 0x10, 2,   // FLD tword [210h], a quiet NaN
                0xd9, 0x2e, 0, 2,      // FLDCW [200h]
                0xd8, 0x1e, 0x30, 2    // FCOMP dword [230h], an IEEE denormal
            ]);
            WriteExtended(board, 0x210, quietNaN);
            board.LoadRam(0x200, [invalidMasked ? (byte)0x7d : (byte)0x7c, 3]);
            board.LoadRam(0x230, [1, 0, 0, 0]);
            for (int step = 0; step < 4; step++)
                cpu.Step();

            Require((cpu.FpuStatusWord & 0x3f) == 1, "FCOMP must signal invalid and suppress the denormal flag.");
            if (invalidMasked)
                Require(cpu.FpuStatusWord == 0x4501 && cpu.FpuTagWord == 0xffff,
                    "A masked invalid comparison sets unordered and pops ST(0).");
            else
                Require((cpu.FpuStatusWord & 0x3880) == 0x3880 && cpu.FpuTagWord == 0xbfff &&
                    cpu.FpuRegisters[7] == quietNaN, "An unmasked invalid comparison leaves ST(0) and TOP intact.");
        }
    }

    public static void MaskedAndUnmaskedStackOverflow()
    {
        byte[] code = [0xdb, 0xe3, 0xd9, 0x2e, 0, 2, .. Enumerable.Repeat(new byte[] { 0xd9, 0xe8 }, 9).SelectMany(x => x), 0x9b];
        (BoardMemory board, Processor cpu) = Prepare(code);
        board.LoadRam(0x200, [0x7f, 0x03]);
        for (int i = 0; i < 11; i++)
            cpu.Step();
        Require(cpu.FpuStatusWord == 0x3a41 && cpu.FpuRegisters[7] == new Extended80(0xc000_0000_0000_0000, 0xffff),
            "Masked stack overflow must write the indefinite value and record IE, SF and C1.");

        (board, cpu) = Prepare(code);
        board.LoadRam(0x200, [0x7e, 0x03]);
        for (int i = 0; i < 11; i++)
            cpu.Step();
        Require(cpu.FpuStatusWord == 0x82c1 && cpu.FpuTagWord == 0,
            "Unmasked stack overflow must retain the full stack and set the pending exception.");
        uint waiting = cpu.Eip;
        cpu.Step();
        Require(cpu.WaitingForFloatingPoint && cpu.LegacyFloatingPointError && cpu.Eip == waiting,
            "A legacy pending x87 exception must block FWAIT at its restart address.");
    }

    public static void UnmaskedInvalidDividePreservesStack()
    {
        byte[] code =
        [
            0xdb, 0xe3,            // FNINIT
            0xd9, 0x2e, 0, 2,      // FLDCW [200h]
            0xd9, 0xee,            // FLDZ
            0xd9, 0xee,            // FLDZ
            0xde, 0xf9             // FDIVP ST(1),ST(0)
        ];
        (BoardMemory board, Processor cpu) = Prepare(code);
        board.LoadRam(0x200, [0x7e, 0x03]);
        for (int i = 0; i < 5; i++)
            cpu.Step();

        Require(cpu.FpuStatusWord == 0xb081 && cpu.FpuTagWord == 0x5fff,
            "Unmasked invalid division must record IE and preserve TOP and tags.");
        Require(cpu.FpuRegisters[6] == default && cpu.FpuRegisters[7] == default,
            "Unmasked invalid division must preserve both source operands.");
    }

    public static void SavesAndRestoresX87Environment()
    {
        foreach (int stride in new[] { 2, 4 })
        {
            byte[] prefix = stride == 4 ? [0x66] : [];
            byte[] code =
            [
                0xdb, 0xe3,                           // FNINIT
                0xd9, 0xe8,                           // FLD1
                0xdb, 0x2e, 0, 3,                     // FLD tword [300h]
                .. prefix, 0xd9, 0x36, 0, 4,           // FNSTENV [400h]
                .. prefix, 0xdd, 0x36, 0x20, 4,        // FNSAVE [420h]
                .. prefix, 0xdd, 0x26, 0x20, 4,        // FRSTOR [420h]
                0xdb, 0x3e, 0x10, 3,                  // FSTP tword [310h]
                0xdb, 0x3e, 0x20, 3,                  // FSTP tword [320h]
                .. prefix, 0xd9, 0x26, 0, 4            // FLDENV [400h]
            ];
            (BoardMemory board, Processor cpu) = Prepare(code);
            var negativeZero = new Extended80(0, 0x8000);
            WriteExtended(board, 0x300, negativeZero);
            for (int i = 0; i < 4; i++)
                cpu.Step();

            Require(ReadWord(board, 0x400) == 0x037f && ReadWord(board, 0x400 + (uint)stride) == 0x3000 &&
                ReadWord(board, 0x400 + (uint)(stride * 2)) == 0x1fff, "FNSTENV must save the control words and physical tags.");
            Require(ReadWord(board, 0x400 + (uint)(stride * 3)) == 4 &&
                ReadWord(board, 0x400 + (uint)(stride * 4)) == 0xf32e &&
                ReadWord(board, 0x400 + (uint)(stride * 5)) == 0x300,
                "The real-mode environment must encode the last IP, opcode and data pointer.");

            cpu.Step(); // FNSAVE
            uint savedRegisters = 0x420 + (uint)(stride * 7);
            Require(ReadExtended(board, savedRegisters) == negativeZero &&
                ReadExtended(board, savedRegisters + 10) == new Extended80(1ul << 63, 0x3fff),
                "FNSAVE must store registers in logical stack order.");
            Require(cpu.FpuStatusWord == 0 && cpu.FpuTagWord == 0xffff, "FNSAVE must reinitialize the live state.");
            cpu.Step(); // FRSTOR
            Require(cpu.FpuStatusWord == 0x3000 && cpu.FpuTagWord == 0x1fff, "FRSTOR must reload TOP and reconstruct tags.");
            cpu.Step();
            cpu.Step();
            Require(ReadExtended(board, 0x310) == negativeZero &&
                ReadExtended(board, 0x320) == new Extended80(1ul << 63, 0x3fff), "The restored stack values must round-trip.");

            // Claim both occupied registers hold normal numbers. The actual negative zero still classifies as zero.
            board.LoadRam(0x400 + (uint)(stride * 2), [0xff, 0x0f]);
            cpu.Step();
            Require(cpu.FpuTagWord == 0x1fff && cpu.FpuStatusWord == 0x3000,
                "FLDENV must reclassify the actual non-empty values without replacing the register payloads.");
        }
    }

    private static ushort ReadWord(BoardMemory board, uint address) =>
        (ushort)(board.ReadByte(address) | (board.ReadByte(address + 1) << 8));

    public static void CompareAndExamineX87Sign()
    {
        byte[] code = [0xdb, 0xe3, 0xd9, 0xe8, 0xd9, 0xe0, 0xd9, 0xe5, 0xd9, 0xe4];
        (_, Processor cpu) = Prepare(code);
        for (int step = 0; step < 4; step++)
            cpu.Step();
        Require((cpu.FpuStatusWord & 0x4700) == 0x0600, "FXAM must set C1 for a negative normal and classify it in C2.");
        cpu.Step();
        Require((cpu.FpuStatusWord & 0x4700) == 0x0100, "FTST must clear C1 and indicate a negative result in C0.");
    }

    public static void X87RemainderQuotient()
    {
        byte[] code =
        [
            0xdb, 0xe3,          // FNINIT
            0xdf, 0x06, 0, 2,   // FILD word [200h]
            0xd9, 0x06, 0x10, 2, // FLD dword [210h]
            0xd9, 0xf5           // FPREM1
        ];
        (BoardMemory board, Processor cpu) = Prepare(code);
        board.LoadRam(0x200, [3, 0]);
        board.LoadRam(0x210, [0, 0, 0xf0, 0x40]);
        for (int step = 0; step < 4; step++)
            cpu.Step();
        Require(cpu.FpuStatusWord == 0x7000 && cpu.FpuRegisters[6] == new Extended80(0xc000_0000_0000_0000, 0x3fff),
            "7.5 divided by 3 ties between quotients 2 and 3. FPREM1 must choose even and signal quotient 2 in C3.");
    }

    public static void X87ExtractAndScaleExceptions()
    {
        byte[] extract = [0xdb, 0xe3, .. Enumerable.Repeat(new byte[] { 0xd9, 0xe8 }, 8).SelectMany(x => x), 0xd9, 0xf4];
        (_, Processor full) = Prepare(extract);
        for (int step = 0; step < 10; step++)
            full.Step();
        var indefinite = new Extended80(0xc000_0000_0000_0000, 0xffff);
        Require(full.FpuStatusWord == 0x3a41 && full.FpuRegisters[7] == indefinite &&
            full.FpuRegisters[0] == indefinite, "Masked FXTRACT overflow must report a stack fault and replace both results.");

        foreach (int shift in new[] { 100000, -100000 })
        {
            byte[] scale =
            [
                0xdb, 0xe3,             // FNINIT
                0xd9, 0x2e, 0, 2,       // FLDCW [200h]
                0xdb, 0x06, 0x10, 2,    // FILD dword [210h]
                0xd9, 0xe8,             // FLD1
                0xd9, 0xe0,             // FCHS
                0xd9, 0xfd              // FSCALE
            ];
            (BoardMemory board, Processor cpu) = Prepare(scale);
            board.LoadRam(0x200, [shift > 0 ? (byte)0x77 : (byte)0x6f, 3]);
            byte[] scaleWord = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(scaleWord, shift);
            board.LoadRam(0x210, scaleWord);
            for (int step = 0; step < 6; step++)
                cpu.Step();
            Extended80 expected = shift > 0 ? new Extended80(1UL << 63, 0xffff) : new Extended80(0, 0x8000);
            ushort exception = shift > 0 ? (ushort)8 : (ushort)16;
            Require(cpu.FpuRegisters[6] == expected && (cpu.FpuStatusWord & 0x00bf) == (0x80 | exception),
                "An unrepresentable bias-adjusted FSCALE result must preserve the original sign.");
        }
    }

    public static void X87TrigonometryRangeAndStack()
    {
        byte[] code = [0xdb, 0xe3, 0xdb, 0x2e, 0, 2, 0xd9, 0xfb]; // FNINIT; FLD [200h]; FSINCOS
        (BoardMemory board, Processor cpu) = Prepare(code);
        var outside = new Extended80(1UL << 63, 0x403e);
        WriteExtended(board, 0x200, outside);
        for (int step = 0; step < 3; step++)
            cpu.Step();
        Require(cpu.FpuStatusWord == 0x3c00 && cpu.FpuTagWord == 0x3fff && cpu.FpuRegisters[7] == outside,
            "FSINCOS at 2^63 must set C2 and preserve the input and stack depth.");

        (board, cpu) = Prepare(code);
        var negativeZero = new Extended80(0, 0x8000);
        WriteExtended(board, 0x200, negativeZero);
        for (int step = 0; step < 3; step++)
            cpu.Step();
        Require(cpu.FpuStatusWord == 0x3000 && cpu.FpuRegisters[6] == new Extended80(1UL << 63, 0x3fff) &&
            cpu.FpuRegisters[7] == negativeZero, "FSINCOS of negative zero must push one above the signed sine.");
    }

    public static void LegacyFloatingPointIrqResumesWait()
    {
        byte[] rom = new byte[65_536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        byte[] program =
        [
            0xbc, 0, 0x90,         // MOV SP,9000h
            0xdb, 0xe3,           // FNINIT
            0xd9, 0x2e, 0, 2,     // FLDCW [200h]
            0xd9, 0xee, 0xd9, 0xee,
            0xde, 0xf9,           // Unmasked invalid divide
            0xfb, 0x90,           // STI; NOP
            0x9b,                 // FWAIT
            0x43, 0xfa, 0xf4       // INC BX; CLI; HLT
        ];
        byte[] handler =
        [
            0x30, 0xc0, 0xe6, 0xf0, // Clear the board latch and allow the handler to wait.
            0x9b, 0xdb, 0xe2,       // FWAIT; FNCLEX
            0xb0, 0x20, 0xe6, 0xa0, 0xe6, 0x20, 0xcf
        ];
        program.CopyTo(rom, 0);
        handler.CopyTo(rom, 0x100);
        var machine = new AtMachine(2, rom);
        machine.Memory.LoadRam(0x200, [0x7e, 3]);
        machine.Memory.LoadRam(0x75 * 4, [0, 1, 0, 0xf0]);
        Processor cpu = machine.Processor;
        var trace = new List<string>();
        for (int i = 0; i < 10; i++)
        {
            machine.Advance();
            trace.Add($"{cpu.Eip:X4}/{cpu.FpuStatusWord:X4}/{cpu.FpuControlWord:X4}/{cpu.FpuTagWord:X4}");
        }
        Require(cpu.WaitingForFloatingPoint && cpu.Eip == 0x11 && !machine.Ports.Pic.InterruptPending,
            $"FWAIT must stop while IRQ13 is masked. EIP={cpu.Eip:X8}, SW={cpu.FpuStatusWord:X4}, waiting={cpu.WaitingForFloatingPoint}, IRQ={machine.Ports.Pic.InterruptPending}, trace={string.Join(", ", trace)}.");

        machine.Ports.Write(0x21, 1, 0xfb);
        machine.Ports.Write(0xa1, 1, 0xdf);
        machine.Advance();
        Require(cpu.Eip == 0x100 && !cpu.WaitingForFloatingPoint, "The cascaded IRQ13 must enter its real-mode handler.");
        for (int i = 0; i < 14 && !cpu.Halted; i++)
            machine.Advance();
        Require(cpu.Halted && cpu.GeneralRegisters[3] == 1 && (cpu.FpuStatusWord & 0xbf) == 0,
            "Port F0, FNCLEX, EOI and IRET must release the blocked FWAIT and let the original code retire.");
        Require(!machine.Ports.Pic.InterruptPending && !cpu.LegacyFloatingPointError,
            "The board and FPU must release their error requests after acknowledgement.");
    }

    public static void ReservedX87EncodingRaisesInvalidOpcode()
    {
        (_, Processor cpu) = Prepare([0xdb, 0x0e, 0, 2]); // FISTTP dword [200h] requires SSE3.
        try
        {
            cpu.ExecuteInstruction();
        }
        catch (CpuFault fault) when (fault.Vector == 6)
        {
            Require(cpu.Eip == 0 && cpu.FpuTagWord == 0x5555, "A reserved x87 encoding must preserve the prior state.");
            return;
        }
        throw new InvalidOperationException("The FISTTP encoding must raise #UD on the P6 profile.");
    }

    public static void X87LogarithmOfZero()
    {
        byte[] code = [0xdb, 0xe3, 0xd9, 0x2e, 0, 2, 0xd9, 0xe8, 0xd9, 0xee, 0xd9, 0xf1];
        foreach (bool masked in new[] { true, false })
        {
            (BoardMemory board, Processor cpu) = Prepare(code);
            board.LoadRam(0x200, [masked ? (byte)0x7f : (byte)0x7b, 3]);
            for (int step = 0; step < 5; step++)
                cpu.Step();

            if (masked)
            {
                Require(cpu.FpuStatusWord == 0x3804 && cpu.FpuRegisters[7] == new Extended80(1UL << 63, 0xffff),
                    "Masked log2(0) times one must produce negative infinity, set ZE and pop.");
            }
            else
            {
                Require(cpu.FpuStatusWord == 0xb084 && cpu.FpuRegisters[6] == default &&
                    cpu.FpuRegisters[7] == new Extended80(1UL << 63, 0x3fff),
                    "Unmasked log2(0) must leave both inputs and TOP intact with a pending exception.");
            }
        }
    }

    public static void CompareMpfrTranscendentals(string path)
    {
        byte[] operations = [0xfe, 0xff, 0xfb, 0xf2, 0xf0, 0xf3, 0xf1, 0xf9];
        var fixtures = operations.Select((encoding, operation) =>
        {
            byte[] loadSecond = operation >= 5 ? [0xdb, 0x2e, 0x20, 2] : [0x90];
            return Prepare([0xdb, 0xe3, 0xd9, 0x2e, 0, 2, .. loadSecond, 0xdb, 0x2e, 0x10, 2, 0xd9, encoding]);
        }).ToArray();

        int count = 0;
        foreach (string line in File.ReadLines(path))
        {
            string[] fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int operation = int.Parse(fields[0], CultureInfo.InvariantCulture);
            int rounding = int.Parse(fields[1], CultureInfo.InvariantCulture);
            Extended80 argument = ParseExtended(fields[2], fields[3]);
            Extended80 second = ParseExtended(fields[4], fields[5]);
            Extended80 expected = ParseExtended(fields[6], fields[7]);
            Extended80 expectedSecond = ParseExtended(fields[8], fields[9]);
            (BoardMemory board, Processor cpu) = fixtures[operation];
            cpu.Reset();
            cpu.Step();
            board.LoadRam(0x200, [0x7f, (byte)(rounding << 2)]);
            WriteExtended(board, 0x210, argument);
            WriteExtended(board, 0x220, second);
            for (int step = 0; step < 5; step++)
                cpu.Step();

            bool push = operation is 2 or 3;
            int top = (cpu.FpuStatusWord >> 11) & 7;
            Extended80 actual = cpu.FpuRegisters[(top + (push ? 1 : 0)) & 7];
            Extended80 actualSecond = push ? cpu.FpuRegisters[top] : default;
            if (top != (push ? 6 : 7) || (cpu.FpuStatusWord & 0x400) != 0 ||
                actual != expected || actualSecond != expectedSecond)
            {
                throw new InvalidOperationException($"MPFR vector {count + 1}: {line}. " +
                    $"Turtel returned {actual.SignExponent:x4} {actual.Significand:x16} and " +
                    $"{actualSecond.SignExponent:x4} {actualSecond.Significand:x16}, status {cpu.FpuStatusWord:x4}.");
            }
            count++;
        }
        Require(count == 2560, $"Expected 2560 transcendental inputs, got {count}.");
        Console.WriteLine($"PASS MPFR transcendental snapshots: {count} cases");
    }

    public static void CompareHostConstants(string path)
    {
        int count = 0;
        foreach (string line in File.ReadLines(path))
        {
            string[] fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int rounding = int.Parse(fields[0], CultureInfo.InvariantCulture);
            byte encoding = fields[1] switch
            {
                "fldl2t" => 0xe9,
                "fldl2e" => 0xea,
                "fldpi" => 0xeb,
                "fldlg2" => 0xec,
                "fldln2" => 0xed,
                _ => throw new InvalidDataException($"Unknown constant in {line}.")
            };
            Extended80 expected = ParseExtended(fields[2], fields[3]);
            byte[] code = [0xdb, 0xe3, 0xd9, 0x2e, 0, 2, 0xd9, encoding, 0xdb, 0x3e, 0x10, 2];
            (BoardMemory board, Processor cpu) = Prepare(code);
            board.LoadRam(0x200, [0x7f, (byte)(3 | (rounding << 2))]);
            for (int step = 0; step < 3; step++)
                cpu.Step();
            Require((cpu.FpuStatusWord & 0x023f) == 0,
                "Loading a constant must preserve precision and leave C1 clear on a successful push.");
            cpu.Step();
            Require(ReadExtended(board, 0x210) == expected, $"Constant differs from the host reference: {line}.");
            count++;
        }
        Require(count == 20, $"Expected 20 sampled constant encodings, got {count}.");
        Console.WriteLine($"PASS host x87 constants: {count} cases");
    }

    public static void CompareSoftFloat(string path)
    {
        var fixtures = Enumerable.Range(0, 5).Select(PrepareArithmetic).ToArray();
        int count = 0;
        foreach (string line in File.ReadLines(path))
        {
            string[] fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int operation = int.Parse(fields[0], CultureInfo.InvariantCulture);
            ushort control = ushort.Parse(fields[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var left = ParseExtended(fields[2], fields[3]);
            var right = ParseExtended(fields[4], fields[5]);
            var expected = ParseExtended(fields[6], fields[7]);
            ushort flags = ushort.Parse(fields[8], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var actual = RunArithmetic(fixtures[operation], control, left, right);
            count++;
            if (actual != (expected, flags))
                throw new InvalidOperationException(
                    $"SoftFloat vector {count}: {line}. Turtel returned {actual.Value.SignExponent:x4} " +
                    $"{actual.Value.Significand:x16} {actual.Exceptions:x2}.");
        }
        Require(count == 3840, $"Expected 3840 independent arithmetic inputs, got {count}.");
        Console.WriteLine($"PASS SoftFloat 3e arithmetic snapshots: {count} cases");
    }

    private static Extended80 ParseExtended(string signExponent, string significand) =>
        new(ulong.Parse(significand, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            ushort.Parse(signExponent, NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    private static (Extended80 Value, ushort Exceptions) Evaluate(int operation, ushort control, Extended80 left, Extended80 right) =>
        RunArithmetic(PrepareArithmetic(operation), control, left, right);

    private static (BoardMemory Board, Processor Cpu) PrepareArithmetic(int operation)
    {
        bool squareRoot = operation == 4;
        byte[] secondLoad = squareRoot ? [0x90] : [0xdb, 0x2e, 0x20, 2];
        byte arithmetic = operation switch { 0 => 0xc1, 1 => 0xc9, 2 => 0xe9, 3 => 0xf9, 4 => 0xfa, _ => throw new ArgumentOutOfRangeException(nameof(operation)) };
        byte[] code =
        [
            0xdb, 0xe3,
            0xd9, 0x2e, 0, 2,    // FLDCW [200h]
            0xdb, 0x2e, 0x10, 2, // FLD tword [210h]
            .. secondLoad,        // FLD tword [220h] for binary operations.
            squareRoot ? (byte)0xd9 : (byte)0xde, arithmetic,
            0xdb, 0x3e, 0x30, 2  // FSTP tword [230h]
        ];
        return Prepare(code);
    }

    private static (Extended80 Value, ushort Exceptions) RunArithmetic(
        (BoardMemory Board, Processor Cpu) fixture, ushort control, Extended80 left, Extended80 right)
    {
        (BoardMemory board, Processor cpu) = fixture;
        cpu.Reset();
        cpu.Step();
        board.LoadRam(0x200, [(byte)control, (byte)(control >> 8)]);
        WriteExtended(board, 0x210, left);
        WriteExtended(board, 0x220, right);
        for (int step = 0; step < 6; step++)
            cpu.Step();
        return (ReadExtended(board, 0x230), (ushort)(cpu.FpuStatusWord & 0x3f));
    }

    private static (BoardMemory Board, Processor Cpu) Prepare(byte[] code)
    {
        var rom = new byte[65536];
        new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
        code.CopyTo(rom, 0);
        var board = new BoardMemory(2, rom);
        var cpu = new Processor(board);
        cpu.Step();
        return (board, cpu);
    }

    private static void WriteExtended(BoardMemory board, uint address, Extended80 value)
    {
        Span<byte> bytes = stackalloc byte[10];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value.Significand);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes[8..], value.SignExponent);
        board.LoadRam(address, bytes);
    }

    private static Extended80 ReadExtended(BoardMemory board, uint address)
    {
        Span<byte> bytes = stackalloc byte[10];
        for (int index = 0; index < bytes.Length; index++)
            bytes[index] = board.ReadByte(address + (uint)index);
        return new Extended80(BinaryPrimitives.ReadUInt64LittleEndian(bytes),
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[8..]));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
