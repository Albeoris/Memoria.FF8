using Memoria.FF8.Resources;
using System.Security.Cryptography;
using Albeoris.Games.FF8.FlArchives;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeSteamDiscMountReader
{
    public static NativeSteamDiscMount Read(string gameDirectory, byte selectedDisc)
    {
        using IResourceSource provider = GameDataSourceFactory.Open(gameDirectory);
        return Read(gameDirectory, selectedDisc, new ResourceService(provider));
    }

    public static NativeSteamDiscMount Read(string gameDirectory, byte selectedDisc, ResourceService resources)
    {
        if (selectedDisc is < 1 or > 4)
        {
            throw new NotSupportedException("Steam DISCJUMP requires a selected disc from 1 through 4.");
        }
        NativeFieldRuntimeProfile profile = resources.GetSource<IGameRuntimeSource>() is { } runtime ? runtime.RequireNativeRuntimeProfile() : throw new NotSupportedException("Steam DISCJUMP requires an authenticated edition runtime provider.");
        ResourceKey wrapperKey = new("runtime/disc-wrapper");
        ResourceContent wrapperContent = resources.GetSource<IResourceSource>()?.Find(wrapperKey) ?? throw new FileNotFoundException("The authenticated disc wrapper is unavailable.");
        using Stream wrapperStream = wrapperContent.OpenRead();
        string wrapper = Convert.ToHexString(SHA256.HashData(wrapperStream));
        int version = profile.ExecutableHash == NativeFieldRuntimeProfile.RemasteredEnImageHash ? 2 : 1;
        // The original phase-6 scan advances on a zero-byte read and stops at its first nonempty marker.
        if (version == 2 && selectedDisc > 1 && (resources.GetSource<Remastered.RemasteredGameDataSource>()?.DescribeExternalData("data/disk/wrong_disk") is { Length: > 0 } ||
            new FileInfo(Path.Combine(gameDirectory, "data", "disk", "WRONG_DISK")) is { Exists: true, Length: > 0 }))
        {
            throw new NotSupportedException("Remastered DISCJUMP cannot use a nonempty rejected-marker path before its selected disc.");
        }
        bool verifiedWrapper = version == 2 ? NativeSteamDiscMount.IsVerifiedRemasteredWrapper(wrapper) : wrapper == NativeSteamDiscMount.VerifiedWrapperSha256;
        if (!verifiedWrapper)
        {
            throw new NotSupportedException("Steam DISCJUMP requires a verified disc callback wrapper for the selected edition.");
        }
        using Stream marker = resources.Get(new ResourceKey($"files/disk/disk{selectedDisc}")).OpenRead();
        long markerLength = marker.Length;
        string markerHash = Convert.ToHexString(SHA256.HashData(marker));
        using Stream table = resources.Get(new ResourceKey("main/wm2field.tbl")).OpenRead();
        string worldHash = Convert.ToHexString(SHA256.HashData(table));
        NativeSteamDiscMount result = new(version, selectedDisc, wrapper, markerLength, markerHash, worldHash);
        result.Validate(selectedDisc, profile.ExecutableHash);
        return result;
    }

}
