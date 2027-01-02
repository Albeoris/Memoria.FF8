using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class JunctionProfileStartupTests
{
    private sealed record Profile(string Mods, string Catalog, string PackageId, string[] ActiveFeatures, int? DamageVarianceRadius, BattleDrawCastRule? DrawCast, int RecipeIndex, int MaterialSlot, int ItemId, string[]? ReviewedNotices = null);

    [Theory]
    [InlineData("App.Tests.JunctionProfileStartupTests.1")]
    [InlineData("App.Tests.JunctionProfileStartupTests.2")]
    public void InstalledProfileSuppliesInitialStateAndMenuResources(string fixtureId)
    {
        string gameDirectory = TestResources.GameDirectory;
        string configuration = TestResources.FixturePath(fixtureId);
        Profile profile = JsonSerializer.Deserialize<Profile>(File.ReadAllText(configuration)) ?? throw new InvalidDataException($"Missing profile data for {fixtureId}.");
        string directory = Path.GetDirectoryName(configuration)!;
        string mods = Path.GetFullPath(profile.Mods, directory);
        ModDirectories locations = new(mods, [], mods, mods);
        using GameResourceHost host = new(gameDirectory, applicationBaseDirectory: directory, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.GetFullPath(profile.Catalog, directory));
        Assert.Equal(GameDataEdition.Classic, host.Resources.Source.Edition);
        Assert.Equal("en", host.Resources.Source.Language);

        ModPackage? package = host.Mods.Catalog.Packages.SingleOrDefault(entry => entry.Id == profile.PackageId);
        Assert.True(package?.Status == ModEffectiveStatus.Active, $"{profile.PackageId} ({host.Mods.View.Outcome}) {package?.Compatibility?.Message}\n" + string.Join("\n", host.Mods.Diagnostics.Take(20)));
        ModCompatibilityState adapter = Assert.IsType<ModCompatibilityState>(package!.Compatibility);
        foreach (string id in profile.ReviewedNotices ?? [])
        {
            CompatibilityFeatureState reviewed = Assert.Single(adapter.Features, feature => feature.Id == id);
            Assert.True(reviewed.IsNotice && reviewed.IsReviewedEquivalent, reviewed.UnavailableReason);
            Assert.NotEmpty(reviewed.Sources);
        }
        Assert.NotEmpty(profile.ActiveFeatures);
        Assert.Equal(profile.ActiveFeatures.Order(StringComparer.Ordinal), adapter.Features.Where(feature => feature.EffectiveEnabled).Select(feature => feature.Id).Order(StringComparer.Ordinal));
        ModFile[] files = host.Mods.Catalog.Files.Where(file => file.PackageId == profile.PackageId).ToArray();
        Assert.Contains(files, file => file.Format == ModFormat.Memoria);
        Assert.DoesNotContain(files, file => file.RelativePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));

        using GameAssets assets = new(gameDirectory, resources: host.Resources);
        GameSession session = GameSession.CreateColdProcess(assets.ReadColdProcessNativeBattleMemory());
        using GameWorld world = new(session, gameDirectory, resources: host.Resources, resolveGameFile: host.ResolveGameFile, sharedAssets: assets, readSceneMods: () => host.SceneMods, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy, applyEncounterMods: host.ApplyEncounterMods);
        Assert.Equal(SceneKind.Title, session.State.Scene);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        Assert.Equal(SelectedHash("main/kernel.bin"), vitals.KernelSha256);
        Assert.Equal(SelectedHash("main/init.out"), vitals.InitOutSha256);
        LiveMenuCatalog menu = LiveMenuCatalog.ReadInstalled(assets);
        Assert.False(string.IsNullOrWhiteSpace(menu.ItemName(1)));
        Assert.NotNull(menu.CardDefinition(0));
        NativeWeaponShopDefinitions weapons = assets.ReadNativeWeaponShopDefinitions();
        weapons.Validate();
        Assert.Equal(profile.ItemId, weapons.Recipes[profile.RecipeIndex].Materials[profile.MaterialSlot].ItemId);
        Assert.False(string.IsNullOrWhiteSpace(menu.ItemName(profile.ItemId)));
        using BattleAssets battle = new(gameDirectory, host.Resources);
        Assert.Equal(profile.DamageVarianceRadius, battle.NativeDamageStages?.DamageVarianceRadius);
        Assert.True(BattleDrawMods.TryPrepare(host.Mods.Catalog, out BattleDrawMods draw, out _));
        Assert.Equal(profile.DrawCast, draw.Policy?.Cast);

        string SelectedHash(string path)
        {
            byte[] data = host.Resources.Read(new ResourceKey(path), out string? provenance, out bool replaced);
            Assert.True(replaced, $"Expected a profile replacement for {path}, got {provenance}.");
            Assert.StartsWith(profile.PackageId + ":", provenance);
            return Convert.ToHexString(SHA256.HashData(data));
        }
    }
}
