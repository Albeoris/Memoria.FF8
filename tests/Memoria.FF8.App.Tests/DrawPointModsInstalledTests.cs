using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class DrawPointModsInstalledTests
{
    [Theory]
    [InlineData("Classic", "MEMORIA_FF8_GAME_DIR")]
    [InlineData("Remastered", "MEMORIA_FF8_REMASTERED_DIR")]
    public void IndependentlyAuthoredRowsUseSelectedEditionAndKeepNativeRefill(string edition, string installationVariable)
    {
        string? configured = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(configured), $"Configure {installationVariable} to run this installed game check.");
        string directory = configured!;
        string root = Directory.CreateTempSubdirectory("ff8-native-draw-mod-").FullName;
        try
        {
            string mods = Path.Combine(root, "Mods");
            string package = Path.Combine(mods, "Memoria", "fixture-draw");
            Directory.CreateDirectory(Path.Combine(package, "draw-points"));
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"fixture-draw","name":"Fixture draw points","package":"Gameplay","description":{"en":"Changes two native Draw points for a test."}}""");
            string definitions = Path.Combine(package, "draw-points", "fixture.json");
            File.WriteAllText(definitions, """
                {
                  "schemaVersion": 1,
                  "points": [
                    { "point": 10, "magicId": 27, "largeStock": true, "regenerates": false },
                    { "point": 197, "magicId": 3, "largeStock": false, "regenerates": true }
                  ]
                }
                """);
            using GameAssets originalAssets = new(directory);
            Assert.Equal(edition, originalAssets.Resources.Source.Edition.ToString());
            NativeDrawPointCatalog original = originalAssets.ReadNativeDrawPointCatalog();
            const string id = "Memoria/fixture-draw";
            ModDirectories locations = new(mods, [], mods, mods);
            using (GameResourceHost host = new(directory, applicationBaseDirectory: root, watch: false, modLocations: locations))
            {
                ModPackage packageView = Assert.Single(host.Mods.Catalog.Packages, candidate => candidate.Id == id);
                Assert.True(packageView.Status == ModEffectiveStatus.Active, string.Join("\n", host.Mods.Diagnostics));
                using GameAssets selectedAssets = new(directory, resources: host.Resources);
                NativeDrawPointCatalog selected = selectedAssets.ReadNativeDrawPointCatalog();
                Assert.Equal(0x9B, selected.PointBytes[10]);
                Assert.Equal(0x43, selected.PointBytes[197]);
                Assert.Equal(original.MagicNames[27], selected.MagicNames[27]);
                Assert.False(string.IsNullOrEmpty(selected.MagicNames[27]));
                Assert.Equal(original.PointBytes[11], selected.PointBytes[11]);
                Assert.Equal(original.KernelHash, selected.KernelHash);

                NativeDrawPointMemory untouched = NativeDrawPointMemory.FromExecutedNewGame();
                NativeDrawPointMemory depleted = untouched.Deplete(10, selected.PointBytes[10]).Deplete(197, selected.PointBytes[197]);
                Assert.Equal(0, untouched.GetDepletion(10));
                Assert.Equal(3, depleted.GetDepletion(10));
                Assert.Equal(2, depleted.GetDepletion(197));
                NativeEventRandomState state = new(1, 0, depleted);
                uint favorable = Enumerable.Range(1, 100).Select(seed => (uint)seed).First(seed =>
                {
                    new NativeEventRandomState(seed, 0, depleted).Draw(out int roll);
                    return (roll & 1) != 0;
                });
                state = (state with { State = favorable }).AdvanceMovement(0x2800);
                Assert.Equal(3, state.DrawPoints!.GetDepletion(10));
                Assert.Equal(1, state.DrawPoints.GetDepletion(197));

                Assert.True(host.Mods.SetEnabled(id, false).Success);
                Assert.False(host.Mods.PreparePending(force: true));
                Assert.Contains(host.Mods.Diagnostics, diagnostic => diagnostic.Code == "resource-reload-required");
                Assert.Equal(0x9B, selectedAssets.ReadNativeDrawPointCatalog().PointBytes[10]);
            }
            using GameResourceHost reopened = new(directory, applicationBaseDirectory: root, watch: false, modLocations: locations);
            using GameAssets restoredAssets = new(directory, resources: reopened.Resources);
            Assert.Equal(original.PointBytes.ToArray(), restoredAssets.ReadNativeDrawPointCatalog().PointBytes.ToArray());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
