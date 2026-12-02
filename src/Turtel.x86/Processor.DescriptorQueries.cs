namespace Turtel.x86;

public sealed partial class Processor
{
    private void VerifySegment(ushort selector, bool writing)
    {
        bool accessible = false;
        if (TryFindSegmentDescriptor(selector, globalOnly: false, out uint address))
        {
            uint high = (uint)(ReadDescriptorValue(address) >> 32);
            int access = (byte)(high >> 8);
            bool ordinarySegment = (access & 0x10) != 0;
            bool code = (access & 8) != 0;
            bool readWriteBit = (access & 2) != 0;
            if (ordinarySegment && IsDescriptorVisible(selector, access))
                accessible = writing ? !code && readWriteBit : !code || readWriteBit;
        }
        SetDescriptorQueryResult(accessible);
    }

    private void ReadDescriptorAttribute(bool limit, int bytes, bool address32, Segment segmentOverride, ref uint next)
    {
        if ((Cr0 & ProtectionEnable) == 0 || (EFlags & Virtual8086) != 0)
            throw new CpuFault(6, null, "Descriptor queries require protected mode.");

        byte modRm = Fetch(ref next);
        Operand source = DecodeOperand(modRm, address32, segmentOverride, ref next);
        ushort selector = (ushort)ReadOperand(source, 2);
        bool accessible = false;
        if (TryFindSegmentDescriptor(selector, globalOnly: false, out uint address))
        {
            ulong descriptor = ReadDescriptorValue(address);
            uint high = (uint)(descriptor >> 32);
            int access = (byte)(high >> 8);
            bool segment = (access & 0x10) != 0;
            int type = access & 15;
            bool supportedSystemType = type is 1 or 2 or 3 or 9 or 11 || (!limit && type is 4 or 5 or 12);
            accessible = (segment || supportedSystemType) && IsDescriptorVisible(selector, access);
            if (accessible)
            {
                uint value = limit
                    ? DecodeDescriptor(selector, descriptor).Limit
                    : high & 0x00f0_ff00; // The four undefined bits are zero.
                WriteRegister((modRm >> 3) & 7, bytes, value);
            }
        }
        SetDescriptorQueryResult(accessible);
    }

    private bool IsDescriptorVisible(ushort selector, int access)
    {
        bool conformingCode = (access & 0x1c) == 0x1c;
        int descriptorPrivilege = (access >> 5) & 3;
        return conformingCode || Math.Max(CurrentPrivilegeLevel, selector & 3) <= descriptorPrivilege;
    }

    private void SetDescriptorQueryResult(bool accessible) =>
        EFlags = accessible ? EFlags | Zero : EFlags & ~Zero;
}
