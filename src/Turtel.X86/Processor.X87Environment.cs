using System.Buffers.Binary;

namespace Turtel.X86;

public sealed partial class Processor
{
    private bool ProtectedX87Pointers => (Cr0 & ProtectionEnable) != 0 && (EFlags & Virtual8086) == 0;

    private void RecordX87Pointers(byte opcode, byte modRm, Operand operand)
    {
        x87.InstructionPointer = new X87Pointer(Eip, Cs.Selector, InstructionLinearAddress);
        x87.LastOpcode = (ushort)(((opcode & 7) << 8) | modRm);
        if (!operand.IsRegister)
        {
            SegmentState segment = GetSegment(operand.Segment);
            x87.DataPointer = new X87Pointer(operand.Offset, segment.Selector, unchecked(segment.Base + operand.Offset));
        }
    }

    private void SaveX87Environment(Operand operand, bool format32, bool saveRegisters)
    {
        int environmentLength = format32 ? 28 : 14;
        Span<byte> image = stackalloc byte[environmentLength + (saveRegisters ? 80 : 0)];
        image.Clear();
        int wordStride = format32 ? 4 : 2;
        BinaryPrimitives.WriteUInt16LittleEndian(image, x87.Control);
        BinaryPrimitives.WriteUInt16LittleEndian(image[wordStride..], x87.Status);
        BinaryPrimitives.WriteUInt16LittleEndian(image[(wordStride * 2)..], x87.Tags);
        WriteX87Pointers(image, wordStride);
        if (saveRegisters)
        {
            for (int i = 0; i < 8; i++)
            {
                Extended80 value = x87.ReadRawRegister(i);
                int registerOffset = environmentLength + i * 10;
                BinaryPrimitives.WriteUInt64LittleEndian(image[registerOffset..], value.Significand);
                BinaryPrimitives.WriteUInt16LittleEndian(image[(registerOffset + 8)..], value.SignExponent);
            }
        }

        uint address = ResolveOperandAddress(operand, image.Length, write: true);
        if ((Cr0 & PagingEnable) != 0)
        {
            WalkPages(address, write: true);
            uint end = unchecked(address + (uint)image.Length - 1);
            if ((address ^ end) > PageMask)
                WalkPages(end, write: true);
        }
        for (int i = 0; i < image.Length; i++)
            WriteLinear(unchecked(address + (uint)i), 1, image[i]);

        if (saveRegisters)
            x87.Initialize();
        else
            x87.LoadControl((ushort)(x87.Control | 0x3f));
    }

    private void LoadX87Environment(Operand operand, bool format32, bool restoreRegisters)
    {
        int length = format32 ? 28 : 14;
        Span<byte> image = stackalloc byte[length + (restoreRegisters ? 80 : 0)];
        uint address = ResolveOperandAddress(operand, image.Length, write: false);
        for (int i = 0; i < image.Length; i++)
            image[i] = (byte)ReadLinear(unchecked(address + (uint)i), 1);

        int wordStride = format32 ? 4 : 2;
        ushort control = BinaryPrimitives.ReadUInt16LittleEndian(image);
        ushort status = BinaryPrimitives.ReadUInt16LittleEndian(image[wordStride..]);
        ushort tags = BinaryPrimitives.ReadUInt16LittleEndian(image[(wordStride * 2)..]);
        if (restoreRegisters)
        {
            Span<Extended80> restored = stackalloc Extended80[8];
            for (int i = 0; i < restored.Length; i++)
            {
                int registerOffset = length + i * 10;
                ulong significand = BinaryPrimitives.ReadUInt64LittleEndian(image[registerOffset..]);
                ushort signExponent = BinaryPrimitives.ReadUInt16LittleEndian(image[(registerOffset + 8)..]);
                restored[i] = new Extended80(significand, signExponent);
            }
            x87.RestoreRegisters(status, restored);
        }

        x87.RestoreStatus(control, status, tags);
        ReadX87Pointers(image, wordStride);
    }

    private void WriteX87Pointers(Span<byte> image, int wordStride)
    {
        X87Pointer instruction = x87.InstructionPointer;
        X87Pointer data = x87.DataPointer;
        bool format32 = wordStride == 4;
        if (ProtectedX87Pointers)
        {
            WriteX87Field(image[(wordStride * 3)..], wordStride, instruction.Offset);
            uint instructionSelector = instruction.Selector;
            if (format32)
                instructionSelector |= (uint)x87.LastOpcode << 16;
            WriteX87Field(image[(wordStride * 4)..], wordStride, instructionSelector);
            WriteX87Field(image[(wordStride * 5)..], wordStride, data.Offset);
            WriteX87Field(image[(wordStride * 6)..], wordStride, data.Selector);
        }
        else
        {
            WriteX87Field(image[(wordStride * 3)..], wordStride, (ushort)instruction.Linear);
            WriteX87Field(image[(wordStride * 4)..], wordStride, ((instruction.Linear >> 16) << 12) | x87.LastOpcode);
            WriteX87Field(image[(wordStride * 5)..], wordStride, (ushort)data.Linear);
            WriteX87Field(image[(wordStride * 6)..], wordStride, (data.Linear >> 16) << 12);
        }
    }

    private void ReadX87Pointers(ReadOnlySpan<byte> image, int wordStride)
    {
        uint ip = ReadX87Field(image[(wordStride * 3)..], wordStride);
        uint ipHigh = ReadX87Field(image[(wordStride * 4)..], wordStride);
        uint dp = ReadX87Field(image[(wordStride * 5)..], wordStride);
        uint dpHigh = ReadX87Field(image[(wordStride * 6)..], wordStride);
        if (ProtectedX87Pointers)
        {
            // The protected image contains selectors and offsets. It cannot supply linear pointers.
            x87.InstructionPointer = new X87Pointer(ip, (ushort)ipHigh, ip);
            x87.DataPointer = new X87Pointer(dp, (ushort)dpHigh, dp);
            x87.LastOpcode = (ushort)((ipHigh >> 16) & 0x07ff);
        }
        else
        {
            uint instruction = (ushort)ip | ((ipHigh >> 12) << 16);
            uint data = (ushort)dp | ((dpHigh >> 12) << 16);
            x87.InstructionPointer = new X87Pointer(instruction, 0, instruction);
            x87.DataPointer = new X87Pointer(data, 0, data);
            x87.LastOpcode = (ushort)(ipHigh & 0x07ff);
        }
    }

    private static void WriteX87Field(Span<byte> image, int bytes, uint value)
    {
        if (bytes == 4)
            BinaryPrimitives.WriteUInt32LittleEndian(image, value);
        else
            BinaryPrimitives.WriteUInt16LittleEndian(image, (ushort)value);
    }

    private static uint ReadX87Field(ReadOnlySpan<byte> image, int bytes) => bytes == 4
        ? BinaryPrimitives.ReadUInt32LittleEndian(image)
        : BinaryPrimitives.ReadUInt16LittleEndian(image);
}
