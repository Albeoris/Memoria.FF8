using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace Memoria.FF7.Resources;

/// <summary>A verified original PC image and its virtual-to-file section mapping.</summary>
internal sealed class Ff7PcExecutableImage
{
    private const string SupportedInstallation = "Select the complete current FINAL FANTASY VII installation from Steam (app 3837340) or GOG, or the English Steam 2013 installation (app 39140).";
    private readonly byte[] data;
    private readonly PEHeaders headers;

    private Ff7PcExecutableImage(byte[] data)
    {
        this.data = data;
        using MemoryStream stream = new(data, writable: false);
        using PEReader pe = new(stream);
        headers = pe.PEHeaders;
        PEHeader header = headers.PEHeader ?? throw new InvalidDataException("FF7 native execution data has no PE header.");
        if (header.Magic != PEMagic.PE32)
        {
            throw new InvalidDataException("FF7 native execution data is not the supported 32-bit profile.");
        }
    }

    internal static Ff7PcExecutableImage Load(string root, Ff7InstallationProfile profile)
    {
        // Each profile pins a complete image; table readers resolve its original virtual addresses.
        string relativePath = profile == Ff7InstallationProfile.Steam2013English ? "ff7_en.exe" : "ff7/resources/ff7_1.02/ff7_en";
        string expectedHash = profile == Ff7InstallationProfile.Steam2013English ? Ff7PcExecutableData.Steam2013EnglishSha256 : Ff7PcExecutableData.SupportedSha256;
        FileStream stream;
        try
        {
            stream = File.OpenRead(Path.Combine(root, relativePath));
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new InvalidDataException($"The selected FF7 installation has no supported native execution-data profile. Missing {relativePath}. {SupportedInstallation}", exception);
        }

        using (stream)
        {
            if (stream.Length > 64 * 1024 * 1024)
            {
                throw UnsupportedImage(relativePath);
            }
            byte[] data = new byte[checked((int)stream.Length)];
            stream.ReadExactly(data);
            if (stream.ReadByte() != -1 || !Convert.ToHexString(SHA256.HashData(data)).Equals(expectedHash, StringComparison.Ordinal))
            {
                throw UnsupportedImage(relativePath);
            }
            return new(data);
        }
    }

    private static InvalidDataException UnsupportedImage(string relativePath) => new($"The installed FF7 native execution-data content hash is unsupported for {relativePath}. {SupportedInstallation} Verify the installed game files if the folder is already correct.");

    internal byte[] ReadVirtual(uint address, int count)
    {
        long rva = address - (long)headers.PEHeader!.ImageBase;
        foreach (SectionHeader section in headers.SectionHeaders)
        {
            long relative = rva - section.VirtualAddress;
            if (relative < 0 || relative + count > section.SizeOfRawData)
            {
                continue;
            }
            long offset = section.PointerToRawData + relative;
            if (offset < 0 || offset + count > data.Length)
            {
                break;
            }
            return data.AsSpan((int)offset, count).ToArray();
        }
        throw new InvalidDataException("FF7 native execution table is outside its PE section data.");
    }
}
