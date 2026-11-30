namespace Turtel.X86;

/// <summary>Architectural x86 port transactions with a width of one, two or four bytes.</summary>
public interface IPortBus
{
    uint Read(ushort port, int bytes);
    void Write(ushort port, int bytes, uint value);
}
