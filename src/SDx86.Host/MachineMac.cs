using System.Net.NetworkInformation;
using System.Security.Cryptography;

namespace SDx86.Host;

internal static class MachineMac
{
    public static byte[] Parse(string text)
    {
        if (PhysicalAddress.TryParse(text, out PhysicalAddress? address))
        {
            byte[] bytes = address.GetAddressBytes();
            if (bytes.Length == 6 && (bytes[0] & 3) == 2)
                return bytes;
        }
        throw new ArgumentException("Use a locally administered unicast MAC address such as 02:00:00:00:00:01.");
    }

    public static byte[] ReadOrCreate(string path, bool realtime)
    {
        path = Path.GetFullPath(path);
        try
        {
            return Parse(File.ReadAllText(path).Trim());
        }
        catch (FileNotFoundException) when (!realtime)
        {
            throw new ArgumentException("Create the MAC file on a real-time run before using it in deterministic mode.");
        }
        catch (FileNotFoundException)
        {
            return Create(path);
        }
    }

    public static byte[] Generate()
    {
        byte[] address = RandomNumberGenerator.GetBytes(6);
        // Set the local bit and clear the group bit. Keep the historical fixture address reserved.
        address[0] = (byte)((address[0] & 0xfc) | 2);
        if (address.AsSpan().SequenceEqual<byte>([0x02, 0x53, 0x44, 0x58, 0x38, 0x36]))
            address[5] ^= 0x80;
        return address;
    }

    private static byte[] Create(string path)
    {
        byte[] address = Generate();
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew);
        try
        {
            using (stream)
            using (var writer = new StreamWriter(stream))
                writer.WriteLine(new PhysicalAddress(address).ToString());

            // Publish the complete address without replacing a file created by another launch.
            File.Move(temporary, path);
            return address;
        }
        catch (IOException) when (File.Exists(path))
        {
            return Parse(File.ReadAllText(path).Trim());
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
