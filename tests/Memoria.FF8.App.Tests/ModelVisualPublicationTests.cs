using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class ModelVisualPublicationTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void RemasteredModelPackagesAndMixedPackagesValidateIndividualContributions()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("model-package-edition-");
        try
        {
            string mods = Path.Combine(temp.FullName, "Mods");
            foreach (string package in new[] { "model", "mixed" })
            {
                string path = Path.Combine(mods, "Memoria", package);
                Directory.CreateDirectory(Path.Combine(path, "models", "world"));
                File.WriteAllBytes(Path.Combine(path, "models", "world", "0.glb"), InstalledFieldVisualBindingTests.PlainGlb("prop", 0));
                File.WriteAllText(Path.Combine(path, "mod.ini"), "enabled = 0");
                if (package == "mixed")
                {
                    Directory.CreateDirectory(Path.Combine(path, "field-scripts"));
                    File.WriteAllText(Path.Combine(path, "field-scripts", "entry.json"), "{}");
                }
            }
            using ModRuntime runtime = new(temp.FullName, format => ModCompatibility.IsCompatible(GameDataEdition.Remastered, format), watch: false, modLocations: new(mods, [mods], mods, mods));
            Assert.True(runtime.PreparePending(force: true));
            Assert.True(runtime.CommitPending());
            Assert.True(runtime.SetEnabled("Memoria/model", true).Success);
            Assert.True(runtime.SetEnabled("Memoria/mixed", true).Success);
            Assert.True(runtime.PreparePending(force: true));
            Assert.True(runtime.CommitPending());
            Assert.Contains(runtime.Catalog.Packages, package => package.Id == "Memoria/model" && package.Status == ModEffectiveStatus.Active);
            Assert.Contains(runtime.Catalog.Packages, package => package.Id == "Memoria/mixed" && package.Status == ModEffectiveStatus.Active);
            Assert.Contains(runtime.Catalog.Files, file => file.PackageId == "Memoria/mixed" && FieldScriptMods.IsFieldScript(file));
            Assert.False(FieldScriptMods.TryPrepare(runtime.Catalog, out _, out var diagnostics));
            Assert.Contains(diagnostics, issue => issue.PackageId == "Memoria/mixed");
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Fact]
    public void InstalledTargetsValidateTheirRigAndExternalBankBeforeReplacingTheActivePublication()
    {
        string game = TestResources.GameDirectory;
        using GameAssets assets = new(game);
        const string field = "field/feroad1/3";
        const string world = "world/0";
        const int character = 4;
        string body = ModelAssetDiscoveryBindings.ResolvePartyFile(assets.ReadNativeMemory(), character, false, 0);
        int victorySection = ModelExternalBankCatalog.VictorySections(assets.ReadNativeMemory(), character).First();
        string victory = $"victory-{victorySection}";
        int victorySlots = assets.LoadCatalogBattleModel(assets.ModelTargetEntry(body), victory).Animations.Count;
        Assert.True(victorySlots > 0);
        Assert.NotEmpty(assets.LoadCatalogBattleModel(assets.ModelTargetEntry(body), "entry").Animations);
        EditableVertex Vertex(Vector3 position) => new(position, Vector3.UnitZ, Vector2.Zero, Vector4.Zero, Vector4.Zero, Vector4.One);
        EditableMesh mesh = new("badge", [Vertex(Vector3.Zero), Vertex(Vector3.UnitX), Vertex(Vector3.UnitY)], [0, 1, 2], -1, Matrix4x4.Identity);
        EditableModel visual = new("test", "field", [new("anchor", -1, Vector3.Zero, Quaternion.Identity, Vector3.One)], [mesh], [], [], default);
        ModelModReplacement Replacement(string target, ModelVisualMapping mapping) => new(target, visual with { Kind = target == body ? "battle" : "field" }, true, []) { VisualMapping = mapping };
        ModelVisualMapping valid = new([], [], true);
        ModelVisualMapping invalid = new([new(999, "path:/anchor")], []);
        DirectoryInfo temp = Directory.CreateTempSubdirectory("model-visual-publication-");
        try
        {
            string mods = Path.Combine(temp.FullName, "Mods");
            string packages = Path.Combine(mods, "Memoria");
            string package = Path.Combine(packages, "Visual");
            Directory.CreateDirectory(packages);
            using GameResourceHost host = new(game, temp.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            ModelModInstaller.Install(packages, package, ModelModInstaller.Plan([Replacement(field, valid), Replacement(world, valid), Replacement(body, valid with { Slots = [new(0, null, victory), new(0, null, "entry")] })]));
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1");
            host.Mods.Refresh();
            Assert.True(SpinWait.SpinUntil(() => host.Pump(force: true), TimeSpan.FromSeconds(15)), string.Join(Environment.NewLine, host.Mods.Diagnostics));
            Assert.Contains(host.Mods.Catalog.Packages, entry => entry.Id == "Memoria/Visual" && entry.Status == ModEffectiveStatus.Active);
            ModelMods previous = host.ModelMods;
            FieldModel stock = assets.LoadCatalogFieldModel(assets.ModelTargetEntry(field));
            FieldModel published = host.Apply(field, stock);
            Assert.NotNull(published.VisualRig);
            // These payloads are valid GLBs. Only the installed native source can reject their selected indices.
            ModelModInstaller.Install(packages, package, ModelModInstaller.Plan([Replacement(field, invalid), Replacement(world, invalid), Replacement(body, valid with { Slots = [new(victorySlots, null, victory)] })]));
            host.Mods.Refresh();
            Assert.True(SpinWait.SpinUntil(() =>
            {
                Assert.False(host.Pump(force: true));
                return host.Mods.Diagnostics.Any(issue => issue.Code == "Memoria.InvalidVisualBinding");
            }, TimeSpan.FromSeconds(15)), string.Join(Environment.NewLine, host.Mods.Diagnostics));
            foreach (string target in new[] { field, world, body })
            {
                Assert.Contains(host.Mods.Diagnostics, issue => issue.Code == "Memoria.InvalidVisualBinding" && issue.RelativePath == $"models/{target}.geometry.glb" && issue.Message.Contains(target, StringComparison.Ordinal));
            }
            Assert.Contains(host.Mods.Diagnostics, issue => issue.Message.Contains(victory, StringComparison.Ordinal));
            Assert.Same(previous, host.ModelMods);
            Assert.Same(published, host.Apply(field, stock));
        }
        finally
        {
            temp.Delete(true);
        }
    }
}
