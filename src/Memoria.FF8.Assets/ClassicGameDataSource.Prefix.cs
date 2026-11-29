using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed partial class ClassicGameDataSource : IResourcePrefixSource
{
    public ResourcePrefix? ReadPrefix(ResourceKey key, int maximumBytes)
    {
        lock (archiveGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
            return archives.ReadFieldPrefix(key.Path.Split('/'), maximumBytes, OpenMountedArchive, GameArchiveCache.FindEntry);
        }
    }
}
