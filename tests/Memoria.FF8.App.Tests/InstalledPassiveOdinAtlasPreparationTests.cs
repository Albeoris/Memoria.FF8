using System.Buffers.Binary;
using ImageMagick;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledPassiveOdinAtlasPreparationTests
{
    [Theory]
    [InlineData(0, true, false, false)]
    [InlineData(2, false, false, false)]
    [InlineData(2, true, true, false)]
    [InlineData(8, true, false, false)]
    [InlineData(2, true, false, true)]
    public void ForecastUsesPassiveRosterAndSavedFlagsWithoutAdvancingEntry(byte supportFlags, bool acquired, bool immuneEnemy, bool expected)
    {
        string directory = TestResources.GameDirectory;
        GameState field = PrepareField(directory, supportFlags);
        using GameWorld world = StartBattle(directory, field, acquired);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        if (immuneEnemy)
        {
            BattleCombatant enemy = battle.Combatants.First(actor => !actor.IsPlayer && actor.IsAlive);
            enemy.MutableNativeStatusResistances[24] = 200;
        }
        BattleSnapshot before = battle.CaptureForContinuation();
        Assert.False(before.NativeSupport?.EntryInitialized ?? false);
        Assert.DoesNotContain(battle.Combatants, actor => actor.IsPlayer && actor.Abilities.Contains(BattleAbility.GuardianForce));

        IReadOnlySet<int> forecast = InstalledBattlePresentation.PrepareActionResources(battle, battle.ReadDefinition(), world.ValidationAssets);

        Assert.Equal(expected, forecast.Contains(186));
        Assert.Equal(expected, InstalledBattlePresentation.HasEligibleGuardianTextureActions(battle));
        Assert.Equal(supportFlags == 8, battle.HasNativeGilgameshSupport);
        BattleSnapshot after = battle.CaptureForContinuation();
        Assert.Equal(before.Frame, after.Frame);
        Assert.Equal(before.NativeHostCallbacks, after.NativeHostCallbacks);
        Assert.Equal(before.NativeSupport, after.NativeSupport);
        Assert.Equal(before.Random, after.Random);
        Assert.Equal(before.QueuedActions, after.QueuedActions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EligibleOdinPreparesTheTwoLiveInstalledAtlasImagesFirst(bool withOtherSummons)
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
        using GameWorld world = StartBattle(directory, PrepareField(directory, 2, host.Resources), acquired: true, resources: host.Resources);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        IReadOnlySet<int> forecast = InstalledBattlePresentation.PrepareActionResources(battle, battle.ReadDefinition(), world.ValidationAssets);
        Assert.Equal(186, Assert.Single(forecast));
        TextureSourceAtlasAddress[] addresses = source.AtlasSource!.GetGfAtlasPreparationAddresses(forecast).OrderBy(address => address.FirstImage).ToArray();
        Assert.Equal(new[] { ("mag325", 0), ("mag325", 2) }, addresses.Select(address => (address.Name, address.FirstImage)));

        IReadOnlySet<int> selected = withOtherSummons ? new HashSet<int> { 115, 204, 324, 186 } : forecast;
        PreparedBattleEffectImages images = Assert.IsType<PreparedBattleEffectImages>(source.Prepare(selected));

        Assert.True(images.Images.Length >= 2);
        if (!withOtherSummons)
        {
            Assert.Equal(2, images.Images.Length);
        }
        Assert.False(battle.NativeEntryReady);
        for (int index = 0; index < addresses.Length; index++)
        {
            TextureSourceAtlasAddress address = addresses[index];
            TextureKey key = new(new("battle/native-gf-atlas"), $"odin-atlas-fixture/{address.FirstImage}");
            TextureBuildContext context = new(key, host.Resources.Source, host.Resources.CatalogGeneration, "native-battle-gf-atlas", address.CanvasWidth, address.CanvasHeight, () => throw new InvalidOperationException("The selected fixture supplies replacement pixels.")) { NativeAtlas = address };
            AssetHandle<TextureValue> live = Assert.IsType<AssetHandle<TextureValue>>(host.Resources.GetTextureReplacement(context));
            Assert.Same(images.Images[index].Image, live.Value.NativeBattleSampling?.Image.Value);
            host.Resources.Release([key]);
        }
        host.Resources.Prepare(null).Commit();
        Assert.False(source.IsCurrent);
        Assert.Null(source.Prepare(forecast));
    }

    [Fact]
    public void CleanRemasteredEntryPreparesOnlyTheEligibleStockOdinAtlases()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        Assert.SkipUnless(directory is not null && Directory.Exists(directory), "Select an installed Remastered game fixture.");
        string settings = Directory.CreateTempSubdirectory("memoria-odin-stock-atlas-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(settings, "DEMASTER_EXP.ini"), "enabled = 0\n");
            using GameResourceHost host = new(directory!, watch: false, applicationBaseDirectory: settings, modLocations: new(settings, [settings], settings, settings));
            host.Pump(force: true);
            BattleEffectTexturePreparationSource source = Assert.IsType<BattleEffectTexturePreparationSource>(host.CaptureBattleEffectTexturePreparation());
            Assert.Null(source.Resolver);
            Assert.Null(source.CreateBattleContentRetention());
            Assert.Null(source.Prepare(new HashSet<int> { 89 }));

            PreparedBattleEffectImages images = Assert.IsType<PreparedBattleEffectImages>(source.Prepare(new HashSet<int> { 89, 186 }));

            Assert.Equal(2, images.Images.Length);
            TextureSourceAtlasAddress[] addresses = source.AtlasSource!.GetGfAtlasPreparationAddresses(new HashSet<int> { 186 }).OrderBy(address => address.FirstImage).ToArray();
            Assert.Equal(new[] { ("mag325", 0), ("mag325", 2) }, addresses.Select(address => (address.Name, address.FirstImage)));
            foreach (TextureSourceAtlasAddress address in addresses)
            {
                TextureKey key = new(new("battle/native-gf-atlas"), $"odin-stock-atlas-fixture/{address.FirstImage}");
                TextureBuildContext context = new(key, host.Resources.Source, host.Resources.CatalogGeneration, "native-battle-gf-atlas", 64, 64, () => throw new InvalidOperationException("The selected installation supplies stock pixels.")) { NativeAtlas = address with { X = 16, Y = 4, Width = 64, Height = 64 } };
                TextureValue live = host.Resources.GetTexture(context).Value;
                Assert.True(live.IsReplacement);
                Assert.False(live.IsModReplacement);
                Assert.Contains(images.Images, image => ReferenceEquals(image.Image, live.NativeBattleSampling?.Image.Value));
                host.Resources.Release([key]);
            }
            host.Resources.Prepare(null).Commit();
            Assert.False(source.IsCurrent);
            Assert.Null(source.Prepare(new HashSet<int> { 186 }));
        }
        finally
        {
            Directory.Delete(settings, recursive: true);
        }
    }

    [Theory]
    [InlineData("unrelated", 2, false)]
    [InlineData("partial", 2, true)]
    [InlineData("over-budget", 1, false)]
    [InlineData("malformed", 1, false)]
    public void MixedDemasterWarmsStockOnlyForAddressesWithoutAWinningModFile(string profile, int preparedCount, bool prepareModImage)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        Assert.SkipUnless(directory is not null && Directory.Exists(directory), "Select an installed Remastered game fixture.");
        using MagickImage pixels = new(MagickColors.Fuchsia, 256, 256);
        byte[] replacement = pixels.ToByteArray(MagickFormat.Png);
        if (profile == "over-budget")
        {
            BinaryPrimitives.WriteInt32BigEndian(replacement.AsSpan(16), 4096);
            BinaryPrimitives.WriteInt32BigEndian(replacement.AsSpan(20), 4096);
        }
        if (profile == "malformed")
        {
            replacement = [1, 2, 3];
        }
        string settings = Directory.CreateTempSubdirectory("memoria-odin-mixed-atlas-").FullName;
        try
        {
            string path = profile == "unrelated" ? "textures/battle.fs/hd_new/mag089_0.png" : "textures/battle.fs/hd_new/mag325_0.png";
            string physical = Path.Combine(settings, "Demaster/Fixture", path);
            Directory.CreateDirectory(Path.GetDirectoryName(physical)!);
            File.WriteAllBytes(physical, replacement);
            using GameResourceHost host = new(directory!, watch: false, applicationBaseDirectory: settings, modLocations: new(settings, [settings], settings, settings));
            BattleEffectTexturePreparationSource? selected = null;
            Assert.True(SpinWait.SpinUntil(() =>
            {
                host.Pump(force: true);
                selected = host.CaptureBattleEffectTexturePreparation();
                return selected?.Resolver is not null;
            }, TimeSpan.FromSeconds(15)), string.Join(Environment.NewLine, host.Mods.Diagnostics.Take(8)));
            Assert.Single(host.Mods.Catalog.FindAll(ModFormat.Demaster, path));
            BattleEffectTexturePreparationSource preparation = Assert.IsType<BattleEffectTexturePreparationSource>(selected);
            HashSet<int> forecast = [186];

            PreparedBattleEffectImages images = Assert.IsType<PreparedBattleEffectImages>(preparation.Prepare(forecast));

            Assert.Equal(preparedCount, images.Images.Length);
            ResourceService resources = host.Resources;
            foreach (TextureSourceAtlasAddress address in preparation.AtlasSource!.GetGfAtlasPreparationAddresses(forecast))
            {
                if (address.FirstImage == 0 && preparedCount == 1)
                {
                    continue;
                }
                TextureKey key = new(new("battle/native-gf-atlas"), $"odin-mixed-atlas-fixture/{address.FirstImage}");
                TextureBuildContext context = new(key, resources.Source, resources.CatalogGeneration, "native-battle-gf-atlas", 64, 64, () => throw new InvalidOperationException("The selected installation supplies atlas pixels.")) { NativeAtlas = address with { X = 16, Y = 4, Width = 64, Height = 64 } };
                TextureValue live = resources.GetTexture(context).Value;
                Assert.True(live.IsReplacement);
                Assert.Equal(prepareModImage && address.FirstImage == 0, live.IsModReplacement);
                Assert.Contains(images.Images, image => ReferenceEquals(image.Image, live.NativeBattleSampling?.Image.Value));
                resources.Release([key]);
            }
        }
        finally
        {
            Directory.Delete(settings, recursive: true);
        }
    }

    private static GameState PrepareField(string directory, byte supportFlags, ResourceService? resources = null)
    {
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory, selectedResources: resources);
        NativeSavedBattleFlags flags = field.SavedBattleFlags!;
        return field with { SavedBattleFlags = flags with { Value = (byte)((flags.Value & ~0x0A) | supportFlags) } };
    }

    private static GameWorld StartBattle(string directory, GameState field, bool acquired, ResourceService? resources = null)
    {
        return ExpandedBattleEffectMatrixTests.StartBattle(directory, field, 661, requireMaximumParty: false, nativeSeed: 3,
            prepareVitals: acquired ? vitals => vitals.AcquireGuardianForce(0) : null, allies: 3, additionalEnemies: 0, selectedResources: resources);
    }
}
