using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private NativeBattleScanTextResources? nativeScanTextResources;
    private long nativeScanTextGeneration = -1;
    private readonly Dictionary<ushort, NativeBattleScanCameraProfile> nativeScanCameraProfiles = [];

    public NativeBattleScanCameraProfile ReadNativeScanCameraProfile(ushort category)
    {
        if (!nativeScanCameraProfiles.TryGetValue(category, out NativeBattleScanCameraProfile? profile))
        {
            profile = NativeBattleScanTextResourcesReader.ReadCameraProfile(ReadNativeMemory(), category);
            nativeScanCameraProfiles.Add(category, profile);
        }
        return profile;
    }

    public NativeBattleScanTextResources ReadNativeScanTextResources()
    {
        long generation = resources.Generation;
        if (nativeScanTextResources is not null && nativeScanTextGeneration == generation)
        {
            return nativeScanTextResources;
        }
        byte[]? descriptions = resources.ReadOptionalEncoded(NativeTableResources.ScanText);
        if (descriptions is null && resources.Source.Edition == GameDataEdition.Remastered)
        {
            descriptions = resources.Read(NativeTableResources.ScanText);
        }
        NativeBattleScanTextResources selected = NativeBattleScanTextResourcesReader.Read(ReadNativeMemory(), resources.Read(new ResourceKey("main/kernel.bin")), descriptions, resources.FindText(StaticTextResource.BattleScans));
        nativeScanTextResources = selected;
        nativeScanTextGeneration = generation;
        return selected;
    }
}
