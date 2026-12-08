using System.Collections.Immutable;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private NativeBattleScanTextResources? nativeScanTextResources;
    private long nativeScanTextGeneration = -1;
    private readonly Dictionary<ushort, NativeBattleScanCameraProfile> nativeScanCameraProfiles = [];

    private long scanCameraGeneration = -1;
    private ImmutableArray<byte>? selectedScanCameraRows;

    private ImmutableArray<byte>? ReadSelectedScanCameraRows()
    {
        long generation = resources.CatalogGeneration;
        if (scanCameraGeneration != generation)
        {
            selectedScanCameraRows = resources.ReadOptionalEncoded(NativeTableResources.BattleScanCameras)?.ToImmutableArray();
            nativeScanCameraProfiles.Clear();
            scanCameraGeneration = generation;
        }
        return selectedScanCameraRows;
    }

    public NativeBattleScanCameraProfile ReadNativeScanCameraProfile(ushort category)
    {
        ImmutableArray<byte>? rows = ReadSelectedScanCameraRows();
        if (!nativeScanCameraProfiles.TryGetValue(category, out NativeBattleScanCameraProfile? profile))
        {
            profile = rows is { } selected ? NativeBattleScanCameraProfile.FromTable(selected, category) : NativeBattleScanTextResourcesReader.ReadCameraProfile(ReadNativeMemory(), category);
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
