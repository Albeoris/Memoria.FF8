using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledBattleGfAtlasPreparationTests
{
    [Fact]
    public async Task PreparedInstalledEffectImagesAreTheLivePackageImages()
    {
        string? mods = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELOAD_MODS_DIRECTORY");
        Assert.SkipUnless(mods is not null && Directory.Exists(mods), "Select an isolated installed guardian atlas package fixture.");
        string directory = TestResources.GameDirectory;
        using GameResourceHost host = new(directory, watch: false, modsDirectory: mods);
        BattleEffectTexturePreparationSource? published = null;
        Assert.True(SpinWait.SpinUntil(() =>
        {
            host.Pump(force: true);
            published = host.CaptureBattleEffectTexturePreparation();
            return published is not null;
        }, TimeSpan.FromSeconds(15)), string.Join(Environment.NewLine, host.Mods.Diagnostics.Take(8)));
        BattleEffectTexturePreparationSource source = Assert.IsType<BattleEffectTexturePreparationSource>(published);
        using GameAssets game = new(directory);
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory());
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, field, ExpandedBattleInstalledEntry.Formation, requireMaximumParty: false, nativeSeed: ExpandedBattleInstalledEntry.Seed, prepareVitals: ConfigureGuardians, allies: 3, additionalEnemies: 0, selectedResources: host.Resources);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        long startFrame = battle.Frame;
        int startEvents = battle.Events.Count;
        Assert.Contains(battle.Combatants, actor => actor.IsPlayer && battle.CanSelectExpandedGuardianForce(actor.Id, 13) && !actor.Abilities.Contains(BattleAbility.GuardianForce));
        IReadOnlySet<int> forecast = InstalledBattlePresentation.PrepareActionResources(battle, battle.ReadDefinition(), world.ValidationAssets);
        Assert.Contains(115, forecast);
        Assert.Contains(89, forecast);
        Assert.DoesNotContain(198, forecast);
        Assert.DoesNotContain(190, forecast);
        Assert.DoesNotContain(324, forecast);
        var addresses = source.AtlasSource!.GetGfAtlasPreparationAddresses(forecast);
        Assert.Equal(new[] { ("mag089", 0), ("mag115", 0), ("mag115", 2) }, addresses.Select(address => (address.Name, address.FirstImage)).OrderBy(address => address.Name).ThenBy(address => address.FirstImage));

        int contextCount = host.Resources.CaptureTextureContextsForPreparation().Count;
        PreparedBattleEffectImages prepared = Assert.IsType<PreparedBattleEffectImages>(await Task.Run(() => source.Prepare(forecast)));
        Assert.Equal(3, prepared.Images.Length);
        Assert.Equal(contextCount, host.Resources.CaptureTextureContextsForPreparation().Count);
        Assert.Equal(startFrame, battle.Frame);
        Assert.Equal(startEvents, battle.Events.Count);
        foreach (TextureSourceAtlasAddress address in addresses)
        {
            TextureKey key = new(new("battle/native-gf-atlas"), $"prepared-atlas-fixture/{address.Name}/{address.FirstImage}");
            TextureBuildContext context = new(key, host.Resources.Source, host.Resources.CatalogGeneration, "native-battle-gf-atlas", 64, 64, () => throw new InvalidOperationException("The selected fixture supplies replacement pixels.")) { NativeAtlas = address with { X = 16, Y = 4, Width = 64, Height = 64 } };
            AssetHandle<TextureValue> live = Assert.IsType<AssetHandle<TextureValue>>(host.Resources.GetTextureReplacement(context));
            Assert.Contains(prepared.Images, candidate => ReferenceEquals(candidate.Image, live.Value.NativeBattleSampling?.Image.Value));
            host.Resources.Release([key]);
        }

        host.Resources.Prepare(null).Commit();
        Assert.False(source.IsCurrent);
        Assert.Null(source.Prepare(forecast));
    }

    private static NativeCharacterVitals ConfigureGuardians(NativeCharacterVitals vitals)
    {
        foreach (int guardian in new[] { 0, 14 })
        {
            vitals = vitals.AcquireGuardianForce(guardian);
            if (!vitals.Records[0].Junction.GuardianForceAssignments.Contains(guardian))
            {
                vitals = vitals.ToggleGuardianForceJunction(0, guardian);
            }
        }
        int ability = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)3);
        Assert.True(ability >= 0);
        vitals = vitals.SetJunctionAbility(0, 0, 20 + ability, true).AcquireGuardianForce(5).AcquireGuardianForce(13);
        if (!vitals.Records[1].Junction.GuardianForceAssignments.Contains(13))
        {
            vitals = vitals.ToggleGuardianForceJunction(1, 13);
        }
        return vitals;
    }
}
