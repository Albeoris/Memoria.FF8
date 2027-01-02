using ImageMagick;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods.Tests;

public sealed class DeferredTextureImportTests
{
    [Fact]
    public void Deferred_candidate_survives_polling_and_blocks_background_refresh_until_ready()
    {
        using Fixture fixture = new();
        int polls = 0;
        int discarded = 0;
        int validated = 0;
        ModCatalogSnapshot? first = null;
        using ModRuntime runtime = new(modsDirectory: fixture.Root, watch: false, prepare: candidate =>
        {
            first ??= candidate;
            Assert.Same(first, candidate);
            Assert.False(File.Exists(fixture.Output));
            polls++;
            return polls < 3 ? new(false) { Deferred = true, Discard = () => discarded++ } : new(true);
        });
        Assert.Equal(TextureImportApplyResult.Deferred, runtime.TryApplyTextureImport(fixture.Transaction, fixture.Package, () => validated++));
        Assert.False(runtime.PreparePending(true));
        Assert.False(runtime.CommitPending());
        Assert.Equal(TextureImportApplyResult.Deferred, runtime.TryApplyTextureImport(fixture.Transaction, fixture.Package, () => validated++));
        Assert.Equal(0, discarded);
        Assert.Equal(0, validated);
        Assert.Equal(TextureImportApplyResult.Applied, runtime.TryApplyTextureImport(fixture.Transaction, fixture.Package, () => validated++));
        Assert.Equal(1, validated);
        Assert.True(File.Exists(fixture.Output));
        Assert.Equal(1, runtime.Catalog.Generation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancellation_or_source_refresh_discards_candidate_without_destination_writes(bool refresh)
    {
        using Fixture fixture = new();
        int discarded = 0;
        using ModRuntime runtime = new(modsDirectory: fixture.Root, watch: false, prepare: _ => new(false) { Deferred = true, Discard = () => discarded++ });
        Assert.Equal(TextureImportApplyResult.Deferred, runtime.TryApplyTextureImport(fixture.Transaction, fixture.Package));
        if (refresh)
        {
            runtime.RequestRefresh();
            Assert.Equal(TextureImportApplyResult.Failed, runtime.TryApplyTextureImport(fixture.Transaction, fixture.Package));
        }
        else
        {
            runtime.CancelTextureImport(fixture.Transaction);
        }
        Assert.Equal(1, discarded);
        Assert.False(File.Exists(fixture.Output));
        Assert.Equal(0, runtime.Catalog.Generation);
    }

    [Fact]
    public void Final_input_validation_failure_discards_ready_candidate_before_destination_write()
    {
        using Fixture fixture = new();
        int discarded = 0;
        using ModRuntime runtime = new(modsDirectory: fixture.Root, watch: false, prepare: _ => new(true) { Discard = () => discarded++ });
        Assert.Equal(TextureImportApplyResult.Failed, runtime.TryApplyTextureImport(fixture.Transaction, fixture.Package, () => throw new InvalidDataException("Metadata changed after review.")));
        Assert.Equal(1, discarded);
        Assert.False(File.Exists(fixture.Output));
        Assert.Equal(0, runtime.Catalog.Generation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectedImportDoesNotLosePreparedRemovalOfLastResourceProvider(bool failCommit)
    {
        using Fixture fixture = new();
        const string providerId = "Memoria/provider";
        const string declaration = "names.txt";
        string provider = Path.Combine(fixture.Root, "Memoria", "provider");
        Directory.CreateDirectory(provider);
        File.WriteAllText(Path.Combine(provider, declaration), "override");
        ResourceKey names = new("text/test/names");
        using InMemoryResourceSource source = new(new("memory", GameDataEdition.Classic, []));
        ResourceService resources = new(source);
        int discardedRemovals = 0;
        using ModRuntime runtime = new(modsDirectory: fixture.Root, watch: false, prepare: candidate =>
        {
            ModFile? file = candidate.FindAll(ModFormat.Memoria, declaration).SingleOrDefault();
            StaticTextResource[] text = file is null ? [] : [new(names, [System.Text.Encoding.UTF8.GetString(file.ReadBytes())], file.PackageId, file.RelativePath)];
            ResourceService.PreparedResources prepared = resources.Prepare(null, textResources: text);
            if (candidate.Files.Any(file => file.PackageId == fixture.Package.Id))
            {
                return failCommit
                    ? new(true, Commit: () => prepared.Commit(beforePublish: () => throw new IOException("second publication participant rejected the import")))
                    : new(false);
            }
            return new(true, Commit: () => prepared.Commit()) { Discard = file is null ? () => discardedRemovals++ : null };
        });
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        ModCatalogSnapshot initial = runtime.Catalog;
        Assert.Equal("override", resources.ReadText(names, 0));

        Assert.True(runtime.SetEnabled(providerId, false).Success);
        Assert.True(runtime.PreparePending(force: true));
        Assert.Equal(TextureImportApplyResult.Failed, runtime.TryApplyTextureImport(fixture.Transaction, fixture.Package));
        Assert.Equal(1, discardedRemovals);
        Assert.False(File.Exists(fixture.Output));
        Assert.Same(initial, runtime.Catalog);
        Assert.Equal(1, resources.Generation);
        Assert.Equal("override", resources.ReadText(names, 0));

        Assert.True(runtime.IsReloadPending);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        Assert.Equal(initial.Generation + 1, runtime.Catalog.Generation);
        Assert.Equal(2, resources.Generation);
        Assert.Equal("original", resources.ReadText(names, 0, "original"));

        Assert.True(runtime.SetEnabled(providerId, true).Success);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        Assert.Equal(initial.Generation + 2, runtime.Catalog.Generation);
        Assert.Equal(3, resources.Generation);
        Assert.Equal("override", resources.ReadText(names, 0));

        runtime.RequestRefresh();
        Assert.False(runtime.PreparePending(force: true));
        Assert.False(runtime.CommitPending());
        Assert.Equal(initial.Generation + 2, runtime.Catalog.Generation);
        Assert.Equal(3, resources.Generation);
    }

    [Fact]
    public void TexturePublicationKeepsThePreparedMenuRulesUntilTheNextGeneration()
    {
        using Fixture fixture = new();
        string package = Path.Combine(fixture.Root, "Memoria", "menu-policy");
        string rulesPath = Path.Combine(package, "tables", "menu-rules.json");
        Directory.CreateDirectory(Path.GetDirectoryName(rulesPath)!);
        File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"menu-policy","name":"Menu policy","package":"Memoria","description":{"en":"Synthetic menu policy."}}""");
        File.WriteAllText(rulesPath, """{"schemaVersion":1,"seeDExamLevelDivisor":2,"arrangeExtendedBattleItems":true}""");
        ModDiagnostic importDiagnostic = new("test-texture", "Prepared texture import.");
        NativeMenuRuleMods? prepared = null;
        using ModRuntime runtime = new(modsDirectory: fixture.Root, watch: false, prepare: candidate =>
        {
            if (candidate.Files.Any(file => file.PackageId == fixture.Package.Id))
            {
                prepared = ReadRules(candidate);
                return new(true, Diagnostics: [importDiagnostic]);
            }
            return ModPreparationResult.Accepted;
        });
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        ModCatalogSnapshot original = runtime.Catalog;
        Assert.Equal(2, ReadRules(original).Rules.SeeDExamLevelDivisor);
        Assert.True(ReadRules(original).Rules.ArrangeExtendedBattleItems);

        Assert.Equal(TextureImportApplyResult.Applied, runtime.TryApplyTextureImport(fixture.Transaction, fixture.Package,
            () => File.WriteAllText(rulesPath, """{"schemaVersion":1,"seeDExamLevelDivisor":12}""")));
        ModCatalogSnapshot published = runtime.Catalog;
        Assert.Equal(original.Generation + 1, published.Generation);
        Assert.Contains(importDiagnostic, published.Diagnostics);
        Assert.Same(prepared, ReadRules(published));
        Assert.Equal(2, ReadRules(published).Rules.SeeDExamLevelDivisor);

        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        Assert.Equal(published.Generation + 1, runtime.Catalog.Generation);
        Assert.Equal(12, ReadRules(runtime.Catalog).Rules.SeeDExamLevelDivisor);
        Assert.False(ReadRules(runtime.Catalog).Rules.ArrangeExtendedBattleItems);
        Assert.True(ReadRules(published).Rules.ArrangeExtendedBattleItems);
        Assert.Equal(2, ReadRules(published).Rules.SeeDExamLevelDivisor);

        static NativeMenuRuleMods ReadRules(ModCatalogSnapshot catalog)
        {
            Assert.True(NativeMenuRuleMods.TryPrepare(catalog, out NativeMenuRuleMods rules, out IReadOnlyList<ModDiagnostic> diagnostics), string.Join(Environment.NewLine, diagnostics));
            return rules;
        }
    }

    [Fact]
    public void Normal_watch_preparation_keeps_deferred_candidate_alive_until_commit()
    {
        string root = Path.Combine(Path.GetTempPath(), "memoria-watch-deferred-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            int polls = 0;
            int discarded = 0;
            ModCatalogSnapshot? first = null;
            using ModRuntime runtime = new(modsDirectory: root, watch: false, prepare: candidate =>
            {
                first ??= candidate;
                Assert.Same(first, candidate);
                polls++;
                return polls < 3 ? new(false) { Deferred = true, Discard = () => discarded++ } : new(true);
            });
            Assert.False(runtime.PreparePending(true));
            Assert.False(runtime.PreparePending(true));
            Assert.Equal(0, discarded);
            Assert.True(runtime.PreparePending(true));
            Assert.True(runtime.CommitPending());
            Assert.Equal(0, discarded);
            Assert.Equal(1, runtime.Catalog.Generation);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "memoria-texture-deferred-" + Guid.NewGuid().ToString("N"));
        public string Output { get; }
        public ModPackage Package { get; }
        public TextureModInstallTransaction Transaction { get; }
        public Fixture()
        {
            string destination = Path.Combine(Root, "sample");
            TextureTarget target = new("ff8", "menu/sample.tex", "atlas");
            using MagickImage image = new(MagickColors.Red, 2, 2);
            TextureModInstallPlan plan = TextureModInstaller.Plan([new(target, image.ToByteArray(MagickFormat.Png))]);
            Transaction = TextureModInstaller.PrepareInstall(Root, destination, plan);
            Output = Path.Combine(destination, target.CanonicalPath());
            Package = new("Memoria/sample", "Sample", ModFormat.Memoria, true, true, ModEffectiveStatus.Active, destination);
        }
        public void Dispose()
        {
            Transaction.Dispose();
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, true);
            }
        }
    }
}
