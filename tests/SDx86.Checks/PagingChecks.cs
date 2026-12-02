using System.Buffers.Binary;
using SDx86.Machine;
using Turtel.x86;

internal static class PagingChecks
{
    public static void WriteTranslationInvalidationRestoresDirtyTracking()
    {
        (BoardMemory board, Processor cpu) = StartPaged(
        [
            0xc7, 0x05, 0, 0, 0x40, 0, 1, 0, 0, 0, // MOV dword [400000h],1
            0x83, 0x05, 0, 0, 0x40, 0, 1,          // ADD dword [400000h],1
            0x0f, 0x01, 0x3d, 0, 0, 0x40, 0,      // INVLPG [400000h]
            0x83, 0x05, 0, 0, 0x40, 0, 1,          // ADD dword [400000h],1
            0xb8, 0, 0x10, 0, 0,                    // MOV EAX,1000h
            0x0f, 0x22, 0xd8,                       // MOV CR3,EAX
            0x83, 0x05, 0, 0, 0x40, 0, 1,          // ADD dword [400000h],1
            0xb8, 0x11, 0, 0, 0x80,                // MOV EAX,80000011h
            0x0f, 0x22, 0xc0,                       // MOV CR0,EAX (clear WP)
            0x83, 0x05, 0, 0, 0x40, 0, 1,          // ADD dword [400000h],1
            0xb8, 0x11, 0, 1, 0x80,                // MOV EAX,80010011h
            0x0f, 0x22, 0xc0,                       // MOV CR0,EAX (set WP)
            0x83, 0x05, 0, 0, 0x40, 0, 1           // ADD dword [400000h],1
        ]);
        Write32(board, 0x1004, 0x3003);
        Write32(board, 0x3000, 0x30_0003);
        cpu.ExecuteInstruction();
        cpu.ExecuteInstruction();
        Require(Read32(board, 0x30_0000) == 2 && Read32(board, 0x3000) == 0x30_0063,
            "Repeated writes and read-modify-write must use the mapped frame and mark it dirty.");

        Write32(board, 0x3000, 0x30_0003);
        cpu.ExecuteInstruction();
        cpu.ExecuteInstruction();
        Require(Read32(board, 0x30_0000) == 3 && Read32(board, 0x3000) == 0x30_0063,
            "A write after INVLPG must establish accessed and dirty again.");

        Write32(board, 0x3000, 0x50_0003);
        Write32(board, 0x50_0000, 9);
        cpu.ExecuteInstruction();
        cpu.ExecuteInstruction();
        cpu.ExecuteInstruction();
        Require(Read32(board, 0x30_0000) == 3 && Read32(board, 0x50_0000) == 10 &&
            Read32(board, 0x3000) == 0x50_0063,
            "A same-value CR3 load must invalidate the old write translation.");

        Write32(board, 0x3000, 0x50_0001);
        cpu.ExecuteInstruction();
        cpu.ExecuteInstruction();
        cpu.ExecuteInstruction();
        Require(Read32(board, 0x50_0000) == 11, "Supervisor writes may use a read-only page while WP is clear.");
        cpu.ExecuteInstruction();
        cpu.ExecuteInstruction();
        ExpectFault(cpu, 0x40_0000, 3);
        Require(Read32(board, 0x50_0000) == 11, "Setting WP must invalidate the supervisor write translation.");
    }

    public static void ClassicPagesTranslateAndSetAccessBits()
    {
        (BoardMemory board, Processor cpu) = StartPaged(
        [
            0x8b, 0x1d, 0, 0, 0x40, 0, // MOV EBX,[400000h]
            0x89, 0x1d, 4, 0, 0x40, 0  // MOV [400004h],EBX
        ]);

        Write32(board, 0x1004, 0x3003);
        Write32(board, 0x3000, 0x0030_0003);
        Write32(board, 0x30_0000, 0x1234_5678);
        cpu.Step();
        Require(cpu.GeneralRegisters[3] == 0x1234_5678, "The read must use the non-identity physical mapping.");
        Require(Read32(board, 0x1004) == 0x3023, "The PDE must acquire its accessed bit.");
        Require(Read32(board, 0x3000) == 0x0030_0023, "The read must set accessed without setting dirty.");
        cpu.Step();
        Require(Read32(board, 0x30_0004) == 0x1234_5678, "The guest write must reach the mapped physical address.");
        Require(Read32(board, 0x3000) == 0x0030_0063, "The write must set the PTE dirty bit.");
    }

    public static void PageProtectionAndSplitStoreRestart()
    {
        (BoardMemory board, Processor cpu) = StartPaged(
        [
            0xc7, 0x05, 0xff, 0x0f, 0x40, 0, 0x44, 0x33, 0x22, 0x11 // MOV dword [400FFFh],11223344h
        ]);

        Write32(board, 0x1004, 0x3003);
        Write32(board, 0x3000, 0x0030_0001); // Supervisor read-only with CR0.WP set.
        board.WriteByte(0x30_0fff, 0xab);
        uint entry = cpu.Eip;
        ExpectFault(cpu, 0x0040_0fff, 3);
        Require(cpu.Eip == entry && board.ReadByte(0x30_0fff) == 0xab, "Write protection must prevent the data write.");

        Write32(board, 0x3000, 0x0030_0003);
        ExpectFault(cpu, 0x0040_1000, 2); // The second page is absent.
        Require(cpu.Eip == entry && board.ReadByte(0x30_0fff) == 0xab, "A split store must preserve the first byte on fault.");
        Require((Read32(board, 0x3000) & 0x40) == 0, "The first page must remain clean when the split store aborts.");

        Write32(board, 0x3004, 0x0050_0003);
        cpu.Step();
        Require(board.ReadByte(0x30_0fff) == 0x44 && Read32(board, 0x50_0000) == 0x0011_2233,
            "Retry must write both physical pages in little-endian order.");
    }

    public static void SplitReadModifyWriteAfterWriteProtectChange()
    {
        foreach (bool cacheReads in new[] { false, true })
        {
            byte[] add = [0x83, 0x05, 0xff, 0x0f, 0x40, 0, 1]; // ADD dword [400FFFh],1
            (BoardMemory board, Processor cpu) = StartPaged(
            [
                0xb8, 0x11, 0, 0, 0x80, 0x0f, 0x22, 0xc0, // Clear CR0.WP.
                .. add,
                0xb8, 0x11, 0, 1, 0x80, 0x0f, 0x22, 0xc0, // Set CR0.WP.
                .. add
            ], cacheReads: cacheReads);
            Write32(board, 0x1004, 0x3003);
            Write32(board, 0x3000, 0x0030_0003);
            Write32(board, 0x3004, 0x0050_0001); // Read-only while supervisor writes are initially allowed.
            board.WriteByte(0x30_0fff, 0xff);
            for (int step = 0; step < 5; step++)
                cpu.Step();
            Require(board.ReadByte(0x30_0fff) == 0 && board.ReadByte(0x50_0000) == 1,
                "The first RMW must carry across the two frames before WP is set.");

            uint restart = cpu.Eip;
            uint flags = cpu.EFlags;
            ExpectFault(cpu, 0x0040_1000, 3);
            Require(cpu.Eip == restart && cpu.EFlags == flags &&
                board.ReadByte(0x30_0fff) == 0 && board.ReadByte(0x50_0000) == 1,
                "A cached supervisor write must not survive setting WP or partially update the split operand.");
        }
    }

    public static void RepeatedPortInputRestartsAfterPageFault()
    {
        var input = new CountingInputPort();
        (BoardMemory board, Processor cpu) = StartPaged(
        [
            0xbf, 0xff, 0x0f, 0x40, 0, // MOV EDI,400FFFh
            0xb9, 2, 0, 0, 0,          // MOV ECX,2
            0xba, 0x71, 0, 0, 0,       // MOV EDX,71h
            0xf3, 0x6c                 // REP INSB
        ], ports: input);
        Write32(board, 0x1004, 0x3003);
        Write32(board, 0x3000, 0x0030_0003);
        for (int step = 0; step < 3; step++)
            cpu.Step();
        uint restart = cpu.Eip;
        cpu.Step();
        Require(cpu.Eip == restart && cpu.GeneralRegisters[1] == 1 && cpu.GeneralRegisters[7] == 0x401000 &&
            board.ReadByte(0x30_0fff) == 1 && input.Reads == 1, "The first input byte must retire on its own boundary.");
        ExpectFault(cpu, 0x401000, 2);
        Require(cpu.Eip == restart && cpu.GeneralRegisters[1] == 1 && cpu.GeneralRegisters[7] == 0x401000,
            "The failed REP element must preserve its restart address, index and count.");
        // Intel permits issuing the port read before a destination page fault.
        Require(input.Reads == 2, "This implementation issues the port read before validating the store.");
        Write32(board, 0x3004, 0x0050_0003);
        cpu.Step();
        Require(cpu.Eip == restart + 2 && cpu.GeneralRegisters[1] == 0 && board.ReadByte(0x50_0000) == 3 &&
            board.ReadByte(0x30_0fff) == 1, "Retry must complete only the pending element with a fresh port read.");
    }

    public static void InstructionFetchChecksEachPageAndInvalidation()
    {
        (BoardMemory board, Processor cpu) = StartPaged([0xe9, 0, 0, 0, 0]);
        Write32(board, cpu.Eip + 1, 0x10_0ffe - (cpu.Eip + 5));
        board.LoadRam(0x10_0ffe, [0xb8, 0x78]); // MOV EAX,12345678h spans two pages.
        cpu.ExecuteInstruction();
        ExpectFault(cpu, 0x10_1000, 0);
        Require(cpu.Eip == 0x10_0ffe, "A cross-page instruction fault must retain its original EIP.");

        Write32(board, 0x2404, 0x0050_0003);
        board.LoadRam(0x50_0000, [0x56, 0x34, 0x12]);
        cpu.ExecuteInstruction();
        Require(cpu.GeneralRegisters[0] == 0x1234_5678 && cpu.Eip == 0x10_1003,
            "Restart must fetch the whole instruction through both mappings.");
        Require((Read32(board, 0x2404) & 0x20) != 0, "Instruction fetch must mark the second page accessed.");

        // Either mapping can supply the invalidation instruction before the old translation is discarded.
        byte[] invalidate = [0x0f, 0x01, 0x3d, 0, 0x10, 0x10, 0]; // INVLPG [101000h]
        board.LoadRam(0x50_0003, invalidate);
        board.LoadRam(0x60_0003, invalidate);
        Write32(board, 0x2404, 0x0060_0003);
        board.LoadRam(0x60_000a, [0xb9, 0x11, 0x22, 0x33, 0x44]); // MOV ECX,44332211h
        cpu.ExecuteInstruction();
        cpu.ExecuteInstruction();
        Require(cpu.GeneralRegisters[1] == 0x4433_2211,
            "The next instruction must use the new mapping after INVLPG.");
    }

    public static void AddressDecodingChangeInvalidatesReadTranslations()
    {
        ReadThroughA20Change(cacheReads: true);
        ReadThroughA20Change(cacheReads: false);
    }

    public static void InstructionStableBusStillWalksBetweenInstructions()
    {
        (BoardMemory board, Processor cpu) = StartPaged([0x90], cacheReads: false);
        cpu.ExecuteInstruction();
        Write32(board, 0x2400, 0x0050_0003);
        board.LoadRam(0x50_0000 + (cpu.Eip & 0xfff), [0xb8, 0x78, 0x56, 0x34, 0x12]);
        cpu.ExecuteInstruction();
        Require(cpu.GeneralRegisters[0] == 0x1234_5678,
            "Instruction-stable reads alone must not authorize reuse across instructions.");
    }

    public static void SupervisorReadTranslationCannotAuthorizeUserRead() => CheckUserPageProtection(fetch: false);

    public static void SupervisorInstructionTranslationCannotAuthorizeUserFetch() => CheckUserPageProtection(fetch: true);

    private static void CheckUserPageProtection(bool fetch)
    {
        (BoardMemory board, Processor cpu) = StartPaged(
        [
            0xa1, 0, 0x10, 0x40, 0, // MOV EAX,[401000h]
            0xbc, 0, 0x98, 0, 0,    // MOV ESP,9800h
            0xcf                    // IRETD to ring 3
        ]);
        Write32(board, 0x1000, 0x2007);
        Write32(board, 0x1004, 0x3007);
        Write32(board, 0x2020, 0x8003); // GDT
        Write32(board, 0x2024, 0x9003); // Supervisor stack
        Write32(board, 0x2400, fetch ? 0x10_0003u : 0x10_0007u);
        Write32(board, 0x3004, 0x30_0003); // Supervisor-only data
        Write32(board, 0x30_0000, 0x1234_5678);
        Write32(board, 0x9800, 0x10_0100);
        Write32(board, 0x9804, 0x23);
        Write32(board, 0x9808, 2);
        Write32(board, 0x980c, 0xa000);
        Write32(board, 0x9810, 0x2b);
        board.LoadRam(0x10_0100, [0x36, 0xa1, 0, 0x10, 0x40, 0]); // MOV EAX,SS:[401000h]

        cpu.ExecuteInstruction();
        Require(cpu.GeneralRegisters[0] == 0x1234_5678, "The supervisor read must reach the mapped data.");
        cpu.ExecuteInstruction();
        cpu.ExecuteInstruction();
        Require(cpu.Cs.Selector == 0x23 && cpu.Eip == 0x10_0100, "IRETD must enter the user code.");
        ExpectFault(cpu, fetch ? 0x10_0100u : 0x40_1000u, 5);
        Require(cpu.Eip == 0x10_0100, "The user protection fault must retain the original EIP.");
    }

    private static void ReadThroughA20Change(bool cacheReads)
    {
        byte[] readAfterA20 = [0x8b, 0x0d, 0, 0x10, 0x40, 0]; // MOV ECX,[401000h]
        (BoardMemory board, Processor cpu) = StartPaged(
        [
            0xb8, 0, 0x10, 0x10, 0, // MOV EAX,101000h
            0x0f, 0x22, 0xd8,        // MOV CR3,EAX
            0x8b, 0x1d, 0, 0x10, 0x40, 0, // MOV EBX,[401000h]
            ..readAfterA20
        ], cacheReads: cacheReads);
        Write32(board, 0x10_1000, 0x2003);
        Write32(board, 0x10_1004, 0x3003);
        Write32(board, 0x1004, 0x4003);
        Write32(board, 0x3004, 0x5003);
        Write32(board, 0x4004, 0x6003);
        Write32(board, 0x5000, 0x1234_5678);
        Write32(board, 0x6000, 0x89ab_cdef);
        for (int step = 0; step < 3; step++)
            cpu.ExecuteInstruction();
        Require(cpu.GeneralRegisters[3] == 0x1234_5678, "A20 enabled must preserve the high directory.");

        Write32(board, 0x1000, 0x7003);
        Write32(board, 0x7400, 0x0007_0003);
        board.LoadRam(0x7_0000 + (cpu.Eip & 0xfff), readAfterA20);
        board.A20Enabled = false;
        cpu.ExecuteInstruction();
        Require(cpu.GeneralRegisters[1] == 0x89ab_cdef,
            "The next instruction fetch and data read must both use the newly decoded directory.");
    }

    public static void PseLargePageAndReservedBits()
    {
        (BoardMemory board, Processor cpu) = StartPaged(
        [
            0xa1, 0x34, 0x12, 0x80, 0, // MOV EAX,[801234h]
            0xa3, 0x38, 0x12, 0x80, 0  // MOV [801238h],EAX
        ], pse: true);

        Write32(board, 0x1008, 0x0040_1083); // PAT bit reserved on this profile.
        uint entry = cpu.Eip;
        ExpectFault(cpu, 0x0080_1234, 9);
        Require(cpu.Eip == entry, "The reserved-bit fault must preserve EIP.");

        Write32(board, 0x1008, 0x0040_0083);
        Write32(board, 0x40_1234, 0x89ab_cdef);
        cpu.Step();
        cpu.Step();
        Require(cpu.GeneralRegisters[0] == 0x89ab_cdef && Read32(board, 0x40_1238) == 0x89ab_cdef,
            "PSE must retain all 22 address offset bits.");
        Require(Read32(board, 0x1008) == 0x0040_00e3, "The large-page PDE must record accessed and dirty.");
    }

    public static void PaeUsesCachedRootsAnd36BitFrames()
    {
        var bus = new ExtendedBus();
        var board = bus.LowMemory;
        byte[] gdt = new byte[32];
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(16), 0x00cf_9b00_0000_ffff);
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(24), 0x00cf_9300_0000_ffff);
        board.LoadRam(0x8000, gdt);

        byte[] program =
        [
            0xb8, 0, 0x10, 0, 0,      // MOV EAX,1000h
            0x0f, 0x22, 0xd8,         // MOV CR3,EAX
            0xb8, 0x20, 0, 0, 0,      // MOV EAX,PAE
            0x0f, 0x22, 0xe0,         // MOV CR4,EAX
            0xb8, 0x11, 0, 1, 0x80,   // MOV EAX,80010011h
            0x0f, 0x22, 0xc0,         // MOV CR0,EAX
            0xa1, 0, 2, 0, 0x40,      // MOV EAX,[40000200h]
            0xa1, 0, 2, 0, 0x40,
            0xb8, 0, 0x10, 0, 0,
            0x0f, 0x22, 0xd8,         // Reload PDPTEs from the same CR3 address.
            0xa1, 0, 2, 0, 0x40,
            0xa3, 4, 2, 0, 0x40       // MOV [40000204h],EAX
        ];
        board.LoadRam(0x10_0000, program);

        const ulong firstDirectory = 0x1_0000_3000;
        const ulong firstTable = 0x2_0000_4000;
        const ulong firstFrame = 0x9_0000_7000;
        const ulong secondDirectory = 0x1_0000_5000;
        const ulong largeFrame = 0xb_0040_0000;

        bus.Write(0x1000, 0x2001, 8);
        bus.Write(0x1008, firstDirectory | 1, 8);
        bus.Write(0x2000, 0x3003, 8);
        bus.Write(0x3800, 0x10_0003, 8);
        bus.Write(firstDirectory, firstTable | 3, 8);
        bus.Write(firstTable, firstFrame | 3 | (1UL << 36), 8);
        bus.Write(firstFrame + 0x200, 0x7856_3412, 4);
        bus.Write(secondDirectory, largeFrame | 0x83, 8);
        bus.Write(largeFrame + 0x200, 0x4433_2211, 4);

        var cpu = new Processor(bus);
        cpu.InitializeFlatProtectedMode(new DescriptorTable(0x8000, 31), 0x10, 0x18, 0x0010_0000, new uint[8]);
        for (int step = 0; step < 6; step++)
            cpu.Step();

        ExpectFault(cpu, 0x4000_0200, 9);
        bus.Write(firstTable, firstFrame | 3, 8);
        cpu.Step();
        Require(cpu.GeneralRegisters[0] == 0x7856_3412, "PAE must retain physical bits 35:32.");
        Require(bus.Read(firstTable, 8) == (firstFrame | 0x23), "The high PTE must record accessed.");

        bus.Write(0x1008, secondDirectory | 0x03, 8); // PDPTE bit 1 is reserved.
        cpu.Step();
        Require(cpu.GeneralRegisters[0] == 0x7856_3412, "PDPTE writes do not replace the loaded pointer immediately.");
        cpu.Step();
        uint reloadEip = cpu.Eip;
        try
        {
            cpu.ExecuteInstruction();
            throw new InvalidOperationException("A present PDPTE with a reserved bit must fail the reload.");
        }
        catch (CpuFault fault) when (fault.Vector == 13 && fault.PushedErrorCode == 0)
        {
            Require(cpu.Eip == reloadEip && cpu.Cr3 == 0x1000, "An invalid PDPTE load must preserve EIP and CR3.");
        }

        bus.Write(0x1008, secondDirectory | 1, 8);
        cpu.Step();
        cpu.Step();
        cpu.Step();
        Require(cpu.GeneralRegisters[0] == 0x4433_2211 && bus.Read(largeFrame + 0x204, 4) == 0x4433_2211,
            "PAE 2 MiB mapping must use the reloaded high frame without CR4.PSE.");
        Require(bus.Read(secondDirectory, 8) == (largeFrame | 0xe3), "The large PAE PDE must record accessed and dirty.");
    }

    private sealed class ExtendedBus : IPhysicalMemory
    {
        private readonly Dictionary<ulong, byte> highMemory = [];
        public BoardMemory LowMemory { get; } = new(8);
        public bool HasStableInstructionReads => true;
        public bool SupportsReadTranslationCache => true;
        public ulong AddressMappingVersion => LowMemory.AddressMappingVersion;

        public byte ReadByte(ulong address) =>
            address <= uint.MaxValue ? LowMemory.ReadByte(address) : highMemory.GetValueOrDefault(address);

        public void WriteByte(ulong address, byte value)
        {
            if (address <= uint.MaxValue)
                LowMemory.WriteByte(address, value);
            else
                highMemory[address] = value;
        }

        public void Write(ulong address, ulong value, int bytes)
        {
            for (int i = 0; i < bytes; i++)
                WriteByte(address + (uint)i, (byte)(value >> (i * 8)));
        }

        public ulong Read(ulong address, int bytes)
        {
            ulong value = 0;
            for (int i = 0; i < bytes; i++)
                value |= (ulong)ReadByte(address + (uint)i) << (i * 8);
            return value;
        }
    }

    private sealed class InstructionStableBus(BoardMemory board) : IPhysicalMemory
    {
        public bool HasStableInstructionReads => true;
        public byte ReadByte(ulong address) => board.ReadByte(address);
        public void WriteByte(ulong address, byte value) => board.WriteByte(address, value);
    }

    private sealed class CountingInputPort : IPortBus
    {
        public uint Reads { get; private set; }

        public uint Read(ushort port, int bytes)
        {
            Require(port == 0x71 && bytes == 1, "The fixture expects byte access to its one port.");
            return ++Reads;
        }

        public void Write(ushort port, int bytes, uint value) =>
            throw new InvalidOperationException("The input fixture does not accept port writes.");
    }

    private static (BoardMemory Board, Processor Cpu) StartPaged(byte[] payload, bool pse = false, bool cacheReads = true,
        IPortBus? ports = null)
    {
        var board = new BoardMemory(8);
        byte[] gdt = new byte[48];
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(16), 0x00cf_9b00_0000_ffff);
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(24), 0x00cf_9300_0000_ffff);
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(32), 0x00cf_fb00_0000_ffff);
        BinaryPrimitives.WriteUInt64LittleEndian(gdt.AsSpan(40), 0x00cf_f300_0000_ffff);
        board.LoadRam(0x8000, gdt);

        byte[] setup =
        [
            0xb8, 0, 0x10, 0, 0,                            // MOV EAX,1000h
            0x0f, 0x22, 0xd8,                               // MOV CR3,EAX
            0xb8, pse ? (byte)0x10 : (byte)0, 0, 0, 0,      // MOV EAX,CR4 value
            0x0f, 0x22, 0xe0,                               // MOV CR4,EAX
            0xb8, 0x11, 0, 1, 0x80,                        // MOV EAX,80010011h
            0x0f, 0x22, 0xc0                                // MOV CR0,EAX
        ];
        board.LoadRam(0x10_0000, setup);
        board.LoadRam(0x10_0000u + (uint)setup.Length, payload);
        Write32(board, 0x1000, 0x2003);
        Write32(board, 0x2400, 0x0010_0003); // Identity-map the instruction page.
        var cpu = new Processor(cacheReads ? board : new InstructionStableBus(board), ports);
        cpu.InitializeFlatProtectedMode(new DescriptorTable(0x8000, 47), 0x10, 0x18, 0x10_0000, new uint[8]);
        for (int step = 0; step < 6; step++)
            cpu.Step();
        return (board, cpu);
    }

    private static void ExpectFault(Processor cpu, uint address, uint errorCode)
    {
        try
        {
            cpu.ExecuteInstruction();
        }
        catch (CpuPageFault fault)
        {
            Require(fault.Address == address && cpu.Cr2 == address && fault.ErrorCode == errorCode,
                $"Expected page fault {errorCode:X} at {address:X8}, got {fault.ErrorCode:X} at {fault.Address:X8}.");
            return;
        }
        throw new InvalidOperationException("The access should have raised a page fault.");
    }

    private static uint Read32(BoardMemory board, ulong address)
    {
        Span<byte> bytes = stackalloc byte[4];
        for (int index = 0; index < bytes.Length; index++)
            bytes[index] = board.ReadByte(address + (uint)index);
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    }

    private static void Write32(BoardMemory board, uint address, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        board.LoadRam(address, bytes);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
