using System.Buffers.Binary;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class NativeScanHistorySourceTests
{
    [Fact]
    public void InstalledFormationOverridesChooseTheFfNxScanHistoryBankForAnAuthenticatedImport()
    {
        string? mods = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELOAD_MODS_DIRECTORY");
        Assert.SkipUnless(mods is not null && Directory.Exists(mods) && Directory.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(mods))!, "Official")), "Requires an installed compatibility fixture with an offline release index.");
        string profile = Path.GetDirectoryName(Path.GetFullPath(mods!))!;
        string directory = TestResources.GameDirectory;
        using GameResourceHost host = new(directory, profile, watch: false, resourceLanguage: "en", modLocations: new(mods!, [], mods!, mods!), compatibilityCatalogDirectory: Path.Combine(profile, "Official"));
        using GameAssets selected = new(directory, resources: host.Resources);
        NativeGuardianForceAbilityResource? identity = NativeGuardianForceAbilityResource.Read(host.Resources);
        Assert.SkipUnless(identity is not null, "Fixture must include an authenticated source kernel map.");
        using BattleAssets battle = new(directory, host.Resources, host);
        BattleEnemyPlacement target = battle.LoadEncounter(0).Slots.First(slot => slot.Enabled && slot.ModelId is >= 144 and <= 149);

        using GameAssets stock = new(directory);
        GameState seed = GameplaySaveSessionLoader.Restore(GameplaySaveFieldPartyResumeTests.ThreePartyDocument(stock), directory, stock);
        NativePcSaveData image = NativePcSaveCodec.Decode(NativePcSaveConverter.Export(seed, stock.ReadNewGameCharacterVitals(), originalPlaceId: 0));
        for (int guardian = 0; guardian < 16; guardian++)
        {
            int record = NativePcSaveData.MainOffset + guardian * 68;
            image.Block.AsSpan(record + 20, 16).Clear();
            image.Block[record + 64] = byte.MaxValue;
        }
        for (int character = 0; character < 8; character++)
        {
            image.Block.AsSpan(NativePcSaveData.MainOffset + 1088 + character * 152 + 80, 8).Clear();
        }
        BinaryPrimitives.WriteUInt32LittleEndian(image.Block.AsSpan(NativePcSaveData.MainOffset + 3260), 1u << 17);
        BinaryPrimitives.WriteUInt32LittleEndian(image.Block.AsSpan(NativePcSaveData.EventBankOffset + 785 + 5 * sizeof(uint)), 1u << (target.NativeModelId % 32));

        GameState imported = NativePcSaveConverter.Import(NativePcSaveCodec.Encode(image), selected, identity!.SourceMap.SourceKernelSha256);
        Assert.True(imported.ScannedModels!.Contains(target.ModelId));
        Assert.False(imported.ScannedModels.Contains(1));
        Assert.False(imported.EventMemory.Cells.ContainsKey(785));
    }
}
