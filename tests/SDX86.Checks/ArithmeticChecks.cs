using SDX86.Core;
using Turtel.X86;

internal static class ArithmeticChecks
{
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
            cpu.Step();
        }
        catch (NotSupportedException error) when (error.Message.Contains("divide-overflow"))
        {
            if (cpu.Eip == 5 && cpu.GeneralRegisters[0] == 0x100 && cpu.GeneralRegisters[3] == 1 && cpu.EFlags == 2)
                return;
            throw new InvalidOperationException("Divide overflow modified processor state.");
        }
        throw new InvalidOperationException("A quotient that exceeds the destination width must fault.");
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
