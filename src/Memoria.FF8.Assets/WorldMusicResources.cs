using System.Security.Cryptography;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Reads the selected original world music payload without loading the world scene.</summary>
public sealed class WorldMusicResources(ResourceService resources)
{
    public NativeWorldMusicResource ReadMusicFileResource(int index)
    {
        return ReadMusicFileResource(resources, index);
    }

    internal static NativeWorldMusicResource ReadMusicFileResource(ResourceService resources, int index)
    {
        string relativePath = NativeMusicCatalog.WorldMusicFile(resources, index);
        byte[] container = resources.Read(new ResourceKey("world/" + relativePath.Split('/')[^1]));
        return NativeWorldDataReader.ReadMusicFile(container, index);
    }

    public NativeWorldMusicResource ReadMusicResource(byte music)
    {
        int section = MusicSection(music);
        byte[] wmset = resources.Read(NativeResourceNames.WorldSettings(resources.ResourceLanguage));
        return ReadMusicSection(music, section, wmset, WorldAssetReader.ReadSections(wmset));
    }

    internal static NativeWorldMusicResource ReadMusicResource(byte music, byte[] wmset, int[] sections)
    {
        return ReadMusicSection(music, MusicSection(music), wmset, sections);
    }

    private static int MusicSection(byte music)
    {
        return music switch
        {
            41 => 42,
            24 => 44,
            _ => throw new NotSupportedException($"Original world music{music} requires its unimplemented asynchronous file-loading contract.")
        };
    }

    private static NativeWorldMusicResource ReadMusicSection(byte music, int section, byte[] wmset, int[] sections)
    {
        ReadOnlySpan<byte> payload = wmset.AsSpan(sections[section], sections[section + 1] - sections[section]);
        if (payload.Length < 16 || !payload[..4].SequenceEqual("AKAO"u8) || payload[4] != music + 1)
        {
            throw new InvalidDataException("Original WMSET music payload has a different AKAO identity.");
        }
        return new NativeWorldMusicResource(1, section, music, payload.Length, Convert.ToHexString(SHA256.HashData(payload)));
    }
}
