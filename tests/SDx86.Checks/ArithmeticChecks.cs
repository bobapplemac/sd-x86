using System.Buffers.Binary;
using SDx86.Machine;
using Turtel.x86;

internal static class ArithmeticChecks
{
    public static void CompareNativeScalar(string path)
    {
        var rom = new byte[65536];
        new byte[] { 0xea, 0, 8, 0, 0 }.CopyTo(rom, 0xfff0); // JMP 0000:0800
        var board = new BoardMemory(2, rom);
        var cpu = new Processor(board);
        int rows = 0;
        int executions = 0;
        Span<byte> immediate = stackalloc byte[4];
        foreach (string line in File.ReadLines(path))
        {
            string[] fields = line.Split(' ');
            int operation = int.Parse(fields[0]);
            int bits = int.Parse(fields[1]);
            byte carry = fields[2] == "1" ? (byte)0xf9 : (byte)0xf8; // STC or CLC
            uint left = Convert.ToUInt32(fields[3], 16);
            uint right = Convert.ToUInt32(fields[4], 16);
            uint expected = Convert.ToUInt32(fields[5], 16);
            uint expectedFlags = Convert.ToUInt32(fields[6], 16);
            uint flagMask = Convert.ToUInt32(fields[7], 16);
            uint operandMask = bits == 16 ? 0xffffu : uint.MaxValue;
            uint untouchedHighWord = 0xcafe0000u & ~operandMask;
            byte opcode = (byte)(operation * 8);
            byte groupRegister = (byte)(0xc0 + opcode);
            BinaryPrimitives.WriteUInt32LittleEndian(immediate, right);
            ReadOnlySpan<byte> fullImmediate = immediate[..(bits / 8)];

            CheckScalarForm("reg,reg", [(byte)(opcode + 1), 0xd8], memoryDestination: false);
            CheckScalarForm("reg,mem", [(byte)(opcode + 3), 0x06, 4, 2], memoryDestination: false);
            CheckScalarForm("mem,reg", [(byte)(opcode + 1), 0x1e, 0, 2], memoryDestination: true);
            CheckScalarForm("acc,imm", [(byte)(opcode + 5), .. fullImmediate], memoryDestination: false);
            CheckScalarForm("group reg,imm", [0x81, groupRegister, .. fullImmediate], memoryDestination: false);
            CheckScalarForm("group mem,imm", [0x81, (byte)(opcode + 6), 0, 2, .. fullImmediate], memoryDestination: true);
            if ((unchecked((uint)(sbyte)right) & operandMask) == right)
                CheckScalarForm("group mem,imm8", [0x83, (byte)(opcode + 6), 0, 2, (byte)right], memoryDestination: true);
            rows++;

            void CheckScalarForm(string form, ReadOnlySpan<byte> instruction, bool memoryDestination)
            {
                Span<byte> operands = stackalloc byte[8];
                BinaryPrimitives.WriteUInt32LittleEndian(operands, left | untouchedHighWord);
                BinaryPrimitives.WriteUInt32LittleEndian(operands[4..], right);
                board.LoadRam(0x200, operands);
                // Read full EAX and EBX before applying the requested operand width.
                board.LoadRam(0x800, [0x66, 0xa1, 0, 2, 0x66, 0x8b, 0x1e, 4, 2, carry]);
                uint instructionAddress = 0x80a;
                if (bits == 32)
                    board.WriteByte(instructionAddress++, 0x66);
                board.LoadRam(instructionAddress, instruction);
                cpu.Reset();
                for (int step = 0; step < 4; step++)
                    cpu.Step();
                cpu.ExecuteInstruction();

                uint memory = 0;
                for (int index = 0; index < 4; index++)
                    memory |= (uint)board.ReadByte(0x200u + (uint)index) << (index * 8);
                uint expectedRegister = (memoryDestination ? left : expected) | untouchedHighWord;
                uint expectedMemory = (memoryDestination ? expected : left) | untouchedHighWord;
                if (cpu.GeneralRegisters[0] != expectedRegister || cpu.GeneralRegisters[3] != right ||
                    memory != expectedMemory || (cpu.EFlags & flagMask) != expectedFlags ||
                    cpu.Eip != instructionAddress + instruction.Length)
                    throw new InvalidOperationException(
                        $"Native scalar row {rows + 1} ({line}), {form}: " +
                        $"EAX={cpu.GeneralRegisters[0]:X8}, EBX={cpu.GeneralRegisters[3]:X8}, " +
                        $"memory={memory:X8}, flags={cpu.EFlags:X8}, EIP={cpu.Eip:X4}.");
                executions++;
            }
        }
        if (rows != 7296)
            throw new InvalidDataException($"Expected 7,296 native scalar vectors, found {rows}.");
        Console.WriteLine($"PASS {rows:N0} native scalar vectors in {executions:N0} instruction executions");
    }

    public static void ExhaustiveByteArithmetic()
    {
        // The oracle uses signed and unsigned widened arithmetic and a separate nibble calculation.
        CheckByteOperation(0x00, subtract: false, incomingCarry: false);
        CheckByteOperation(0x10, subtract: false, incomingCarry: false);
        CheckByteOperation(0x10, subtract: false, incomingCarry: true);
        CheckByteOperation(0x18, subtract: true, incomingCarry: false);
        CheckByteOperation(0x18, subtract: true, incomingCarry: true);
        CheckByteOperation(0x28, subtract: true, incomingCarry: false);
    }

    public static void DivideFaultPreservesRegisters()
    {
        var rom = new byte[65536];
        byte[] reset = [0xea, 0, 0, 0, 0xf0];
        reset.CopyTo(rom, 0xfff0);
        // MOV AX,100h; MOV BL,1; DIV BL. The quotient does not fit in AL.
        byte[] program = [0xb8, 0, 1, 0xb3, 1, 0xf6, 0xf3];
        program.CopyTo(rom, 0);
        var cpu = new Processor(new BoardMemory(2, rom));
        cpu.Step();
        cpu.Step();
        cpu.Step();
        try
        {
            cpu.ExecuteInstruction();
        }
        catch (CpuFault error) when (error.Vector == 0)
        {
            if (cpu.Eip == 5 && cpu.GeneralRegisters[0] == 0x100 && cpu.GeneralRegisters[3] == 1 && cpu.EFlags == 2)
                return;
            throw new InvalidOperationException("Divide overflow modified processor state.");
        }
        throw new InvalidOperationException("A quotient that exceeds the destination width must fault.");
    }

    public static void ShiftAndRotateCountBoundaries()
    {
        Check("SHL AX,32", [0xc1, 0xe0, 32], 0xcafe8001, 0xcafe8001, 0x8d5, 1);
        Check("SHL AX,1", [0xc1, 0xe0, 1], 0xcafe8001, 0xcafe0002, 0x8c5, 0x801);
        Check("SHR EAX,1", [0x66, 0xd1, 0xe8], 0x80000001, 0x40000000, 0x8c5, 0x805);
        Check("RCL AL,9", [0xc0, 0xd0, 9], 0x12345642, 0x12345642, 0x8d5, 1);
        Check("RCR AL,1", [0xd0, 0xd8], 0x12345602, 0x12345681, 0x801, 0x800);
        Check("ROL AX,16", [0xc1, 0xc0, 16], 0xcafe8000, 0xcafe8000, 1, 0);

        static void Check(string name, byte[] instruction, uint initial, uint result, uint flagMask, uint flags)
        {
            var rom = new byte[65536];
            new byte[] { 0xea, 0, 0, 0, 0xf0 }.CopyTo(rom, 0xfff0);
            rom[0] = 0x66;
            rom[1] = 0xb8; // MOV EAX, initial.
            BinaryPrimitives.WriteUInt32LittleEndian(rom.AsSpan(2), initial);
            rom[6] = 0xf9; // STC
            instruction.CopyTo(rom, 7);
            var cpu = new Processor(new BoardMemory(2, rom));
            for (int step = 0; step < 4; step++)
                cpu.Step();
            if (cpu.GeneralRegisters[0] != result || (cpu.EFlags & flagMask) != flags ||
                cpu.Eip != 7 + instruction.Length)
                throw new InvalidOperationException($"{name}: EAX={cpu.GeneralRegisters[0]:X8}, EFLAGS={cpu.EFlags:X8}.");
        }
    }

    private static void CheckByteOperation(byte opcode, bool subtract, bool incomingCarry)
    {
        var rom = new byte[65536];
        byte[] resetJump = [0xea, 0x00, 0x00, 0x00, 0xf0];
        resetJump.CopyTo(rom, 0xfff0);
        byte[] program =
        [
            0x8a, 0x06, 0x00, 0x02, // MOV AL,[0200h]
            0x8a, 0x1e, 0x01, 0x02, // MOV BL,[0201h]
            incomingCarry ? (byte)0xf9 : (byte)0xf8,
            opcode, 0xd8            // Arithmetic AL,BL
        ];
        program.CopyTo(rom, 0);
        var board = new BoardMemory(2, rom);
        var cpu = new Processor(board);

        for (int left = 0; left <= byte.MaxValue; left++)
        for (int right = 0; right <= byte.MaxValue; right++)
        {
            board.WriteByte(0x200, (byte)left);
            board.WriteByte(0x201, (byte)right);
            cpu.Reset();
            for (int step = 0; step < 5; step++)
                cpu.Step();

            int direction = subtract ? -1 : 1;
            int carryIn = incomingCarry ? 1 : 0;
            int unsignedWide = left + direction * (right + carryIn);
            int signedWide = unchecked((sbyte)left) + direction * (unchecked((sbyte)right) + carryIn);
            int lowNibble = (left % 16) + direction * ((right % 16) + carryIn);
            byte expectedResult = unchecked((byte)unsignedWide);

            int ones = 0;
            for (int bits = expectedResult; bits > 0; bits /= 2)
                ones += bits % 2;

            uint expectedFlags = 2;
            if (unsignedWide is < 0 or > 255)
                expectedFlags |= 1 << 0;
            if (ones % 2 == 0)
                expectedFlags |= 1 << 2;
            if (lowNibble is < 0 or > 15)
                expectedFlags |= 1 << 4;
            if (expectedResult == 0)
                expectedFlags |= 1 << 6;
            if (expectedResult >= 128)
                expectedFlags |= 1 << 7;
            if (signedWide is < -128 or > 127)
                expectedFlags |= 1 << 11;

            uint actualResult = cpu.GeneralRegisters[0];
            if (actualResult != expectedResult || cpu.EFlags != expectedFlags)
                throw new InvalidOperationException(
                    $"Opcode {opcode:X2}, operands {left:X2}/{right:X2}, carry {carryIn}: " +
                    $"expected {expectedResult:X2}/{expectedFlags:X4}, got {actualResult:X2}/{cpu.EFlags:X4}.");
        }
    }
}
