namespace Turtel.X86;

public sealed partial class Processor
{
    private void ExecuteMoveOrStoreString(
        byte opcode, int operandBytes, bool address32, Segment segmentOverride, bool repeat, ref uint next)
    {
        int addressBytes = address32 ? 4 : 2;
        uint remaining = repeat ? ReadRegister(1, addressBytes) : 1;
        if (remaining == 0)
            return;

        int bytes = (opcode & 1) == 0 ? 1 : operandBytes;
        int increment = (EFlags & Direction) == 0 ? bytes : -bytes;
        uint destination = ReadRegister(7, addressBytes);
        bool movesMemory = opcode is 0xa4 or 0xa5;
        uint source = ReadRegister(6, addressBytes);
        uint value;
        if (movesMemory)
        {
            Segment segment = segmentOverride == Segment.Default ? Segment.Ds : segmentOverride;
            value = ReadOperand(new Operand(-1, segment, source), bytes);
        }
        else
        {
            value = ReadRegister(0, bytes);
        }

        WriteOperand(new Operand(-1, Segment.Es, destination), bytes, value);
        WriteRegister(7, addressBytes, unchecked(destination + (uint)increment));
        if (movesMemory)
            WriteRegister(6, addressBytes, unchecked(source + (uint)increment));

        if (repeat)
        {
            remaining--;
            WriteRegister(1, addressBytes, remaining);
            // Leave EIP at the prefix until the final element completes.
            if (remaining != 0)
                next = Eip;
        }
    }
}
