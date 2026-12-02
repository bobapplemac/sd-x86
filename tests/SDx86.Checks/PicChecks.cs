using SDx86.Machine;

internal static class PicChecks
{
    public static List<int> RunPortScript(string path)
    {
        var pic = new Pic8259Pair();
        var reads = new List<int>();
        foreach (string line in File.ReadLines(path))
        {
            string[] fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            switch (fields[0])
            {
                case "inb":
                    reads.Add(pic.ReadPort(Convert.ToUInt16(fields[1], 16)));
                    break;
                case "outb":
                    pic.WritePort(Convert.ToUInt16(fields[1], 16), Convert.ToByte(fields[2], 16));
                    break;
                case "irq":
                    pic.SetIrq(int.Parse(fields[1]), fields[2] == "1");
                    break;
                default:
                    throw new InvalidDataException($"Invalid PIC script line: {line}");
            }
        }
        return reads;
    }

    public static void EdgePriorityAndEndOfInterrupt()
    {
        var pic = Remap(masterMask: 0xcf, slaveMask: 0xff);
        Pulse(pic, 5);
        pic.SetIrq(4, true);
        RequireRegister(pic, 0x20, 0x0a, 0x30);
        Require(pic.InterruptPending, "IRQ4 and IRQ5 should be pending.");
        Require(pic.Acknowledge() == 0x24, "IRQ4 must win over IRQ5.");
        RequireRegister(pic, 0x20, 0x0b, 0x10);
        Require(!pic.InterruptPending, "IRQ4 in service must block IRQ5.");
        pic.WritePort(0x20, 0x64); // Specific EOI for IRQ4.
        Require(pic.Acknowledge() == 0x25, "IRQ5 must run after the EOI for IRQ4.");
        pic.WritePort(0x20, 0x20); // Nonspecific EOI for IRQ5.
        Require(!pic.InterruptPending, "A held edge input must not generate a new request.");
        Require(pic.Acknowledge() == 0x27, "The spurious master vector must be IRQ7.");
        RequireRegister(pic, 0x20, 0x0b, 0);
        pic.SetIrq(4, false);
        Pulse(pic, 4);
        Require(pic.Acknowledge() == 0x24, "A new edge must generate another IRQ4.");
    }

    public static void CascadeServiceAndSpuriousSlave()
    {
        var pic = Remap(masterMask: 0xfb, slaveMask: 0x3f);
        Pulse(pic, 14);
        Pulse(pic, 15);
        Require(pic.Acknowledge() == 0x2e, "Slave IRQ14 must return its remapped vector.");
        RequireRegister(pic, 0x20, 0x0b, 0x04);
        RequireRegister(pic, 0xa0, 0x0b, 0x40);
        pic.WritePort(0xa0, 0x20);
        Require(!pic.InterruptPending, "The master cascade stays in service until the master EOI.");
        pic.WritePort(0x20, 0x20);
        Require(pic.Acknowledge() == 0x2f, "Slave IRQ15 must run after both EOIs.");
        pic.WritePort(0xa0, 0x20);
        pic.WritePort(0x20, 0x20);

        Pulse(pic, 14);
        pic.WritePort(0xa1, 0xff); // Remove the slave request after the master received its cascade edge.
        Require(pic.Acknowledge() == 0x2f, "An empty slave acknowledge must return its IRQ7 vector.");
        RequireRegister(pic, 0xa0, 0x0b, 0);
        RequireRegister(pic, 0x20, 0x0b, 4);
    }

    public static void LevelInputAndAutoEoiRotation()
    {
        var level = Remap(masterMask: 0xf7, slaveMask: 0xff, masterIcw1: 0x19);
        level.SetIrq(3, true);
        Require(level.Acknowledge() == 0x23, "An asserted level request must be acknowledged.");
        Require(!level.InterruptPending, "A level interrupt must be blocked while in service.");
        level.WritePort(0x20, 0x20);
        Require(level.InterruptPending, "A held level input must become pending after EOI.");
        level.SetIrq(3, false);
        Require(!level.InterruptPending, "A falling level input must clear the request.");

        var rotate = Remap(masterMask: 0xfc, slaveMask: 0xff, masterIcw4: 3);
        rotate.WritePort(0x20, 0x80); // Rotate in auto-EOI mode.
        Pulse(rotate, 0);
        Pulse(rotate, 1);
        Require(rotate.Acknowledge() == 0x20, "IRQ0 must start with highest priority.");
        RequireRegister(rotate, 0x20, 0x0b, 0);
        Pulse(rotate, 0);
        Require(rotate.Acknowledge() == 0x21, "Auto-EOI rotation must move IRQ0 to bottom priority.");
        Require(rotate.Acknowledge() == 0x20, "IRQ0 must remain pending after IRQ1.");
    }

    public static void PollAndSpecialMask()
    {
        var pic = Remap(masterMask: 0xdd, slaveMask: 0xff);
        Pulse(pic, 5);
        pic.WritePort(0x20, 0x0c);
        Require(pic.ReadPort(0x20) == 0x85, "Poll must return the valid bit and IRQ5.");
        RequireRegister(pic, 0x20, 0x0b, 0x20);
        pic.WritePort(0x20, 0x20);

        Pulse(pic, 1);
        Require(pic.Acknowledge() == 0x21, "IRQ1 should be in service.");
        Pulse(pic, 5);
        Require(!pic.InterruptPending, "IRQ1 normally blocks IRQ5.");
        pic.WritePort(0x20, 0x68); // Enable special mask mode.
        pic.WritePort(0x21, 0xdf); // Mask the in-service IRQ1.
        Require(pic.InterruptPending, "A masked in-service line must not block in special mask mode.");
        pic.WritePort(0x20, 0x20);
        RequireRegister(pic, 0x20, 0x0b, 2);
        pic.WritePort(0x20, 0x61);
        RequireRegister(pic, 0x20, 0x0b, 0);
    }

    private static Pic8259Pair Remap(byte masterMask, byte slaveMask, byte masterIcw1 = 0x11, byte masterIcw4 = 1)
    {
        var pic = new Pic8259Pair();
        pic.WritePort(0x20, masterIcw1);
        pic.WritePort(0x21, 0x20);
        pic.WritePort(0x21, 0x04);
        pic.WritePort(0x21, masterIcw4);
        pic.WritePort(0x21, masterMask);
        pic.WritePort(0xa0, 0x11);
        pic.WritePort(0xa1, 0x28);
        pic.WritePort(0xa1, 0x02);
        pic.WritePort(0xa1, 0x01);
        pic.WritePort(0xa1, slaveMask);
        Require(pic.ReadPort(0x21) == masterMask && pic.ReadPort(0xa1) == slaveMask, "PIC masks must read back.");
        return pic;
    }

    private static void Pulse(Pic8259Pair pic, int irq)
    {
        pic.SetIrq(irq, true);
        pic.SetIrq(irq, false);
    }

    private static void RequireRegister(Pic8259Pair pic, ushort port, byte selector, byte value)
    {
        pic.WritePort(port, selector);
        byte observed = pic.ReadPort(port);
        Require(observed == value, $"PIC status at {port:X2}h must be {value:X2}h, got {observed:X2}h.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
