using System.IO.Compression;
using System.Text;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Mods.Tests;

public sealed class Ff9ModTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ff9-library-").FullName;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string Mods => Path.Combine(root, "Mods");
    private ModPackageInstaller Installer => new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, "FFIX/US/test", junctionSupported: false);

    private static RemoteModEntry Entry(string format = "")
    {
        string xml = $"<ModCatalog><Mod><Name>Test</Name><InstallationPath>Example</InstallationPath><Version>4.1.12</Version><DownloadFormat>{format}</DownloadFormat><DownloadUrl>https://example.invalid/test.zip</DownloadUrl></Mod></ModCatalog>";
        var items = Ff9ModCatalog.Parse(Encoding.UTF8.GetBytes(xml), out int rejected);
        Assert.Equal(0, rejected);
        return Assert.Single(items);
    }

    [Fact]
    public void OriginalCatalogRetainsManualEntriesAndIsolatesEditions()
    {
        string xml = "<ModCatalog><Mod><Name>Test</Name><InstallationPath>Example</InstallationPath><Website>https://example.invalid/</Website></Mod><Mod><Name>Other</Name><InstallationPath>EXAMPLE</InstallationPath></Mod><Mod><Name>Invalid</Name><InstallationPath>../escape</InstallationPath></Mod></ModCatalog>";
        RemoteModEntry manual = Assert.Single(Ff9ModCatalog.Parse(Encoding.UTF8.GetBytes(xml), out int rejected));
        Assert.Equal(2, rejected);
        Assert.NotNull(manual.CompatibilityError);
        Assert.Equal(Entry().Id, manual.Id);
        Assert.Equal(new Uri("https://example.invalid/test.zip"), ModDownloadTransport.DecodeLink(Entry().Links.Single()).Uri);
        Assert.True(new ModCatalogScope(ModCatalogGame.Ff9, null).Includes(manual));
        Assert.False(new ModCatalogScope(ModCatalogGame.Ff8, null).Includes(manual));
        Assert.False(new ModCatalogScope(ModCatalogGame.Ff7, null).Includes(manual));
        Assert.True(Entry().CompareVersion("4.1.9") > 0);
    }

    [Fact]
    public async Task MovieComparisonPairsOnlyMatchingStreamingMoviesAndStreamsArchiveMembers()
    {
        const string movie = "StreamingAssets/ma/FMV000.bytes";
        const string other = "StreamingAssets/Assets/Resources/table.bytes";
        string original = Path.GetFullPath(Path.Combine(root, movie));
        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        File.WriteAllText(original, "original");
        string archive = Package((movie, "replacement"), ("StreamingAssets/ma/FMV001.bytes", "added"), (other, "table"));
        ModPackageInstaller installer = Installer;
        ModPackageInstallPlan plan = await installer.ReviewDownloadAsync(archive, Entry(), Token);
        using ModPreviewDocument preview = await installer.OpenPreviewAsync(plan, Token);
        ModPreviewEntry item = Assert.Single(preview.Entries, item => item.Id == movie);
        Assert.True(item.IsMedia);
        Assert.False(Assert.Single(preview.Entries, item => item.Id == other).IsMedia);
        using ModPreviewMediaSources media = await preview.OpenMediaAsync(item, new(root), Token);
        Assert.True(media.Video);
        Assert.Equal(original, media.Before?.Path);
        Assert.Null(media.After.Path);
        using MemoryStream target = new();
        Assert.NotNull(media.After.CopyTo);
        media.After.CopyTo(target);
        Assert.Equal("replacement", Encoding.UTF8.GetString(target.ToArray()));
        ModPreviewEntry added = Assert.Single(preview.Entries, item => item.Name == "FMV001.bytes");
        using ModPreviewMediaSources missing = await preview.OpenMediaAsync(added, new(root), Token);
        Assert.Null(missing.Before);
        Assert.False(Directory.Exists(ModPackageInstaller.StateDirectoryFor(Mods)));
    }

    [Fact]
    public async Task ScriptLibrariesDoNotPublish()
    {
        string zip = Package(("StreamingAssets/p0data7.bin", "test"), ("StreamingAssets/Scripts/Code.dll", "rejected"));
        await Assert.ThrowsAsync<NotSupportedException>(() => Installer.ReviewDownloadAsync(zip, Entry(), Token));
        Assert.False(Directory.Exists(ModPackageInstaller.StateDirectoryFor(Mods)));
        await Assert.ThrowsAsync<NotSupportedException>(() => Installer.InspectAsync(zip, Entry(), Token));
        Assert.False(Directory.Exists(Path.Combine(Mods, nameof(ModFormat.MemoriaIX))));
    }

    [Fact]
    public async Task InstallationReportsExpandedBytesWithoutReopeningExtractedFiles()
    {
        byte[] bytes = new byte[384 * 1024];
        new Random(42).NextBytes(bytes);
        string payload = Convert.ToBase64String(bytes);
        string archive = Package(("StreamingAssets/p0data7.bin", payload), ("StreamingAssets/p0data2.bin", "data"));
        long expanded = payload.Length + 4;
        ModPackageInstaller installer = Installer;
        List<ModPackageInspectionProgress> progress = [];
        FileStream? extracted = null;
        ModPackageInstallPlan plan;
        try
        {
            plan = await installer.InspectAsync(archive, Entry(), Token, update =>
            {
                progress.Add(update);
                if (update.Stage == ModPackageInspectionStage.Validating && extracted is null)
                {
                    // Validation can inspect the tree without reopening the large file.
                    string path = Assert.Single(Directory.EnumerateFiles(root, "p0data7.bin", SearchOption.AllDirectories));
                    extracted = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
                }
            });
        }
        finally
        {
            extracted?.Dispose();
        }

        ModPackageInspectionProgress[] extraction = progress.Where(update => update.Stage == ModPackageInspectionStage.Extracting).ToArray();
        Assert.All(extraction, update => Assert.Equal(expanded, update.TotalBytes));
        Assert.Equal(0, extraction.First().ProcessedBytes);
        Assert.Contains(extraction, update => update.ProcessedBytes > 0 && update.ProcessedBytes < payload.Length);
        Assert.Equal(expanded, extraction.Last().ProcessedBytes);
        Assert.Equal(ModPackageInspectionStage.Validating, progress.Last().Stage);
        await installer.RequestInstallAsync(plan, cancellationToken: Token);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
    }

    [Fact]
    public async Task InstallRechecksExtractedFilesAfterInspection()
    {
        string archive = Package(("StreamingAssets/p0data7.bin", "before"));
        ModPackageInstaller installer = Installer;
        ModPackageInstallPlan plan = await installer.InspectAsync(archive, Entry(), Token);
        string path = Assert.Single(Directory.EnumerateFiles(root, "p0data7.bin", SearchOption.AllDirectories));
        File.AppendAllText(path, "edited");

        await Assert.ThrowsAsync<InvalidDataException>(() => installer.RequestInstallAsync(plan, cancellationToken: Token));
        Assert.False(Directory.Exists(plan.Destination));
        await installer.DiscardAsync(plan, Token);
    }

    [Fact]
    public async Task CancellingDuringExtractionDiscardsUnfinishedFiles()
    {
        string archive = Package(("StreamingAssets/p0data7.bin", new string('a', 256 * 1024)));
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Installer.InspectAsync(archive, Entry(), cancellation.Token, update =>
        {
            if (update is { Stage: ModPackageInspectionStage.Extracting, ProcessedBytes: > 0 })
            {
                cancellation.Cancel();
            }
        }));
        Assert.Empty(Directory.EnumerateFiles(root, "p0data7.bin", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task SingleFileMayArriveWrappedWithoutPublishingOtherFiles()
    {
        string payload = Package(("p0data7.bin", "asset"));
        RemoteModEntry entry = Entry("SingleFileWithPath:StreamingAssets/p0data7.bin");
        ModPackageInstaller installer = Installer;
        ModPackageInstallPlan plan = await installer.InspectAsync(payload, entry, Token);
        using ModPreviewDocument preview = await installer.OpenPreviewAsync(plan, Token);
        Assert.Contains(preview.Entries, item => item.Id == "StreamingAssets/p0data7.bin");
    }

    [Fact]
    public void BrokenAtlasCannotPreventAnotherPackageFromLoading()
    {
        void Write(string name, string resource, string text)
        {
            string path = Path.Combine(Mods, nameof(ModFormat.MemoriaIX), name, resource);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        Write("Valid", "FF9_Data/EmbeddedAsset/Text/US/Field/1.mes", "Example");
        Write("Broken", "FF9_Data/EmbeddedAsset/UI/Atlas/Gray Atlas.png", "Invalid");
        using ModRuntime runtime = new(modsDirectory: Mods, watch: false, edition: "FFIX", language: "US", prepare: snapshot => Ff9ModMount.Validate(snapshot, root));
        Assert.True(runtime.PreparePending(true), string.Join(" ", runtime.PresentationDiagnostics.Select(d => d.Message)));
        Assert.True(runtime.CommitPending());
        Assert.Contains(runtime.Catalog.Packages, package => package.Name == "Valid" && package.Status == ModEffectiveStatus.Active);
        Assert.Contains(runtime.Catalog.Packages, package => package.Name == "Broken" && package.Status == ModEffectiveStatus.NoUsableEntries);
        Assert.Contains(runtime.Catalog.Diagnostics, error => error.Code == "ix-invalid-resources");
        using Ff9Content content = Ff9ModMount.Prepare(runtime.Catalog);
        Assert.True(content.HasReplacements);
    }

    [Fact]
    public async Task InvalidTableIsIsolatedBeforeActivation()
    {
        string file = Package(("StreamingAssets/Data/Characters/Abilities/AbilityGems.csv", "test;0;900"));
        ModPackageInstaller installer = Installer;
        ModPackageInstallPlan plan = await installer.InspectAsync(file, Entry(), Token);
        await installer.RequestInstallAsync(plan, cancellationToken: Token);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        using ModRuntime runtime = new(modsDirectory: Mods, watch: false, edition: "FFIX", language: "US", prepare: snapshot => Ff9ModMount.Validate(snapshot, root));
        Assert.True(runtime.PreparePending(true));
        Assert.True(runtime.CommitPending());
        Assert.Equal(ModEffectiveStatus.NoUsableEntries, Assert.Single(runtime.Catalog.Packages).Status);
        Assert.Contains(runtime.Catalog.Diagnostics, error => error.Code == "ix-invalid-resources" && error.PackageId == plan.PackageId);
        using Ff9Content content = Ff9ModMount.Prepare(runtime.Catalog);
        Assert.Empty(content.Party.SupportCosts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LauncherCompletesOrRollsBackAfterValidation(bool valid)
    {
        string payload = valid ? Package(("FF9_Data/EmbeddedAsset/Text/US/Field/1.mes", "Example")) : Package(("StreamingAssets/Data/Characters/Abilities/AbilityGems.csv", "test;0;900"));
        ModPackageInstaller installer = Installer;
        ModPackageInstallPlan plan = await installer.InspectAsync(payload, Entry(), Token);
        await installer.RequestInstallAsync(plan, cancellationToken: Token);
        using var lease = ModDirectoryResourceLease.Acquire(Mods, requestWriter: true, generationReader: true);
        Assert.True(lease.IsWriter);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        void Complete()
        {
            Ff9ModMount.CompleteApplications(installer, root, "US", new(Mods, [Mods], Mods, Mods));
        }
        if (valid)
        {
            Complete();
        }
        else
        {
            Assert.Throws<InvalidDataException>(Complete);
        }
        Assert.Equal(valid, Directory.Exists(plan.Destination));
        Assert.Empty(installer.RecoverAndApply());
    }

    [Fact]
    public async Task SingleFileCannotEscapeThePackage()
    {
        string payload = Path.Combine(root, "sample");
        File.WriteAllText(payload, "sample");
        await Assert.ThrowsAsync<InvalidDataException>(() => Installer.InspectAsync(payload, Entry("SingleFileWithPath:../bad"), Token));
    }

    [Fact]
    public async Task StagedPreviewAndRuntimeUseTheSameSelectedData()
    {
        const string data = "StreamingAssets/Data/Characters/Abilities/AbilityGems.csv";
        const string description = "<Mod><Name>Test</Name><InstallationPath>Example</InstallationPath><SubMod><Name>Low</Name><InstallationPath>Low</InstallationPath><Group>Cost</Group><Default/></SubMod><SubMod><Name>High</Name><InstallationPath>High</InstallationPath><Group>Cost</Group></SubMod></Mod>";
        string zip = Package(("Example/ModDescription.xml", description), ("Example/Low/" + data, "First;0;1"), ("Example/High/" + data, "First;0;12"));
        ModPackageInstaller installer = Installer;
        RemoteModEntry entry = Entry();
        ModPackageInstallPlan plan = await installer.InspectAsync(zip, entry, Token);
        using (ModPreviewDocument preview = await installer.OpenPreviewAsync(plan, Token))
        {
            ModPreviewEntry item = Assert.Single(preview.Entries, x => x.Id == "Low/" + data);
            ModPreviewComparison comparison = await preview.CompareAsync(item, new(root), Token);
            Assert.Contains("First;0;1", comparison.After.Text);
            if (Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR") is { Length: > 0 } directory)
            {
                ModPreviewComparison actual = await preview.CompareAsync(item, new(directory), Token);
                Assert.Contains("Support [0]", actual.Before.Text);
                Assert.Contains("\"Cost\":1", actual.After.Text);
            }
        }
        await installer.RequestInstallAsync(plan, cancellationToken: Token);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        Assert.True(Assert.Single(installer.CompleteStartupApplications([plan.PackageId])).Installed);
        Assert.Equal(1, ReadCost());
        using (ModRuntime editor = new(modsDirectory: Mods, watch: false, edition: "FFIX", language: "US"))
        {
            Assert.True(editor.PreparePending(true));
            Assert.True(editor.CommitPending());
            Assert.False(editor.SetPackageOption(plan.PackageId, "Cost", 3).Success);
            Assert.False(editor.SetPackageOption(plan.PackageId, "Missing", 1).Success);
            ModOperationResult selection = editor.SetPackageOption(plan.PackageId, "Cost", 2);
            Assert.True(selection.Success, selection.Error);
            Assert.True(editor.PreparePending(true));
            Assert.True(editor.CommitPending());
            using Ff9Content content = Ff9ModMount.Prepare(editor.Catalog);
            Assert.Equal(12, content.Party.SupportCosts[0]);
        }
        Assert.Equal(12, ReadCost());

        int ReadCost()
        {
            using ModRuntime runtime = new(modsDirectory: Mods, watch: false, edition: "FFIX", language: "US", useReadGenerations: true);
            Assert.True(runtime.PreparePending(true), string.Join(" ", runtime.PresentationDiagnostics.Select(d => d.Message)));
            Assert.True(runtime.CommitPending());
            Assert.Equal(ModEffectiveStatus.Active, Assert.Single(runtime.Catalog.Packages).Status);
            Assert.EndsWith("/" + data, Assert.Single(runtime.Catalog.Files).RelativePath);
            using Ff9Content content = Ff9ModMount.Prepare(runtime.Catalog);
            return content.Party.SupportCosts[0];
        }
    }

    [Fact]
    public void TextureReplacementPreservesOrientationAndAlpha()
    {
        byte[] rgba = [1, 2, 3, 0, 7, 8, 9, 255];
        UnityTexture2D texture = UnityTexture2D.FromRgba32("example", 1, 2, rgba);
        Assert.Equal(rgba, texture.DecodeRgba32());
    }

    private string Package(params (string Path, string Content)[] files)
    {
        string path = Path.Combine(root, "download");
        using ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var file in files)
        {
            using Stream output = archive.CreateEntry(file.Path).Open();
            output.Write(Encoding.UTF8.GetBytes(file.Content));
        }
        return path;
    }

    public void Dispose()
    {
        Directory.Delete(root, true);
    }
}
