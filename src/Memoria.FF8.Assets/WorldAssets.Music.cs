using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class WorldAssets
{
    public NativeWorldMusicResource ReadMusicFileResource(int index)
    {
        return WorldMusicResources.ReadMusicFileResource(resources, index);
    }

    public NativeWorldMusicResource ReadMusicResource(byte music)
    {
        return WorldMusicResources.ReadMusicResource(music, wmset, sections);
    }
}
