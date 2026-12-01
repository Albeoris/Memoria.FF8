using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Authenticated initial native data at guest addresses, independent of its edition's container.</summary>
public interface IGameNativeMemorySource
{
    string SourceHash { get; }
    byte[] Read(uint address, int count);
    byte[] ReadLoader(uint address, int count);
}

/// <summary>Native guest image storage with the section permissions retained by its source container.</summary>
public interface IGameNativeImageSource : IGameNativeMemorySource
{
    bool IsExecutableAddress(uint address);
    bool IsWritableRange(uint address, int count);
}

public sealed class NativeExecutableMemory : IGameNativeImageSource
{
    private readonly byte[] executable;
    private readonly PEHeaders headers;

    public NativeExecutableMemory(byte[] executable) : this(NativeBattleTelemetry.Materialize(1043, executable.AsSpan()), null)
    {
    }

    private NativeExecutableMemory(byte[] executable, string? verifiedHash)
    {
        this.executable = executable;
        SourceHash = verifiedHash ?? Convert.ToHexString(SHA256.HashData(executable));
        if (SourceHash != NativeFieldRuntimeProfile.FF8EnExecutableHash)
        {
            throw new NotSupportedException("Native memory requires an authenticated Classic image.");
        }
        using PEReader reader = new(new MemoryStream(executable, false));
        headers = reader.PEHeaders;
    }

    internal static (string Hash, NativeExecutableMemory? Image) OpenClassic(FileStream stream)
    {
        if (stream.Length > Array.MaxLength)
        {
            return (Convert.ToHexString(SHA256.HashData(stream)), null);
        }
        byte[] executable = new byte[checked((int)stream.Length)];
        stream.ReadExactly(executable);
        string hash = Convert.ToHexString(SHA256.HashData(executable));
        return (hash, hash == NativeFieldRuntimeProfile.FF8EnExecutableHash ? new(executable, hash) : null);
    }

    internal Stream OpenImage() => new MemoryStream(executable, false);

    public string SourceHash { get; }
    public byte[] Read(uint address, int count) => ReadCore(address, count, false);
    public byte[] ReadLoader(uint address, int count) => ReadCore(address, count, true);

    public bool IsExecutableAddress(uint address)
    {
        long rva = address - (long)headers.PEHeader!.ImageBase;
        return headers.SectionHeaders.Any(section => (section.SectionCharacteristics & SectionCharacteristics.MemExecute) != 0 && rva >= section.VirtualAddress && rva < (long)section.VirtualAddress + section.SizeOfRawData);
    }

    public bool IsWritableRange(uint address, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        long rva = address - (long)headers.PEHeader!.ImageBase;
        return headers.SectionHeaders.Any(section => (section.SectionCharacteristics & SectionCharacteristics.MemWrite) != 0 && rva >= section.VirtualAddress && rva + count <= (long)section.VirtualAddress + section.VirtualSize);
    }

    private byte[] ReadCore(uint address, int count, bool loader)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        long rva = address - (long)headers.PEHeader!.ImageBase;
        SectionHeader section = headers.SectionHeaders.Single(section => rva >= section.VirtualAddress && rva + count <= (long)section.VirtualAddress + (loader ? section.VirtualSize : section.SizeOfRawData));
        long offset = rva - section.VirtualAddress;
        byte[] bytes = new byte[count];
        int mapped = checked((int)Math.Clamp(section.SizeOfRawData - offset, 0, count));
        if (mapped != 0)
        {
            NativeBattleTelemetry.Copy(1044, executable.AsSpan(checked((int)(section.PointerToRawData + offset)), mapped), bytes);
        }
        return bytes;
    }
}

public sealed partial class ClassicGameDataSource : IGameNativeImageSource
{
    public string SourceHash => Memory.SourceHash;
    public byte[] Read(uint address, int count) => Memory.Read(address, count);
    public byte[] ReadLoader(uint address, int count) => Memory.ReadLoader(address, count);
    public bool IsExecutableAddress(uint address) => Memory.IsExecutableAddress(address);
    public bool IsWritableRange(uint address, int count) => Memory.IsWritableRange(address, count);
    private NativeExecutableMemory Memory => ReadAuthenticatedImage();
}

public sealed partial class GameAssets
{
    internal IGameNativeMemorySource ReadNativeMemory() => GameDataResources.ReadNativeMemory(resources);
}
