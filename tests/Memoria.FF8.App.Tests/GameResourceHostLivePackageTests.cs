using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Mods;

namespace Memoria.FF8.App.Tests;

public sealed class GameResourceHostLivePackageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ff8-live-package-" + Guid.NewGuid().ToString("N"));
    private readonly Guid id = Guid.NewGuid();
    private const string Video = "movies/opening.avi";

    private string Mods => Path.Combine(root, "Mods");

    [Fact]
    public void IndependentWriterPublishesInstallUpdateReinstallAndRemovalToTwoRunningHosts()
    {
        WriteOriginal();
        using GameResourceHost first = new(root, root, watch: true);
        using GameResourceHost second = new(root, root, watch: false);
        RemoteModEntry release = new("synthetic", id, "Fixture", "1.0");
        ModPackageInstallPlan installed = Publish(release, "first");
        PumpUntil(first, () => ReadMovie(first) == "first" && ObserveInstallState(writer => writer.ReadPendingLiveApplications().Count == 0));
        PumpUntil(second, () => ReadMovie(second) == "first");
        ModFile originalGeneration = Movie(second);
        string originalPhysicalFile = BackingMovie(second);

        string settings = Path.Combine(installed.Destination, "mod.ini");
        const string customSettings = "[Mod]\nenabled=1\n; retained settings\n";
        File.WriteAllText(settings, customSettings);
        RemoteModEntry update = release with { Version = "2.0" };
        Publish(update, "update");
        first.Pump(boundaryReason: GameResourceHost.BattlePublicationBoundary);
        Assert.Equal("first", ReadMovie(first));
        Assert.Equal("first", ReadMovie(second));
        PumpUntil(first, () => ReadMovie(first) == "update" && ObserveInstallState(writer => writer.ReadPendingLiveApplications().Count == 0));
        Assert.Equal(customSettings, File.ReadAllText(settings));
        Assert.Equal("first", ReadMovie(second));
        PumpUntil(second, () => ReadMovie(second) == "update");

        ModFile updatedGeneration = Movie(first);
        string previousPhysicalFile = BackingMovie(first);
        // Keep the version and length unchanged. Editing a published timestamp would invalidate the installation inventory.
        Publish(update, "repair", reinstall: true);
        Assert.Equal(new FileInfo(previousPhysicalFile).Length, new FileInfo(Path.Combine(installed.Destination, Video)).Length);
        PumpUntil(first, () => ReadMovie(first) == "repair" && ObserveInstallState(writer => writer.ReadPendingLiveApplications().Count == 0));
        PumpUntil(second, () => ReadMovie(second) == "repair");
        Assert.Equal(customSettings, File.ReadAllText(settings));

        ModPackageInstaller writer = Writer();
        writer.RequestUninstall(update);
        Apply(writer);
        Assert.False(Directory.Exists(installed.Destination));
        PumpUntil(first, () => ReadMovie(first) == "base");
        PumpUntil(second, () => ReadMovie(second) == "base");
        Assert.Equal("first", Encoding.UTF8.GetString(originalGeneration.ReadBytes()));
        Assert.Equal("update", Encoding.UTF8.GetString(updatedGeneration.ReadBytes()));
        Assert.True(File.Exists(originalPhysicalFile));
        Assert.True(File.Exists(previousPhysicalFile));
        Assert.Empty(first.Mods.InstalledPackages);
        Assert.Empty(second.Mods.InstalledPackages);
    }

    [Fact]
    public void FailedLiveValidationRestoresPreviousPayloadAndReportsTheFailure()
    {
        WriteOriginal();
        using GameResourceHost host = new(root, root, watch: true);
        RemoteModEntry previous = new("synthetic", id, "Fixture", "1.0");
        ModPackageInstallPlan installed = Publish(previous, "first");
        PumpUntil(host, () => ReadMovie(host) == "first" && ObserveInstallState(writer => writer.ReadPendingLiveApplications().Count == 0));
        ModFile retained = Movie(host);
        string settings = Path.Combine(installed.Destination, "mod.ini");
        const string customSettings = "[Mod]\nenabled=1\n; previous settings\n";
        File.WriteAllText(settings, customSettings);

        RemoteModEntry broken = previous with { Version = "2.0" };
        Publish(broken, "broken", invalidStaticFile: true);
        PumpUntil(host, () => ObserveInstallState(writer => writer.GetStatus(broken) is { Version: "1.0", LastChangeError: not null }));

        Assert.Equal("first", ReadMovie(host));
        Assert.Equal("first", Encoding.UTF8.GetString(retained.ReadBytes()));
        Assert.Equal(customSettings, File.ReadAllText(settings));
        Assert.False(File.Exists(Path.Combine(installed.Destination, "absent_table.tdw")));
    }

    [Fact]
    public void ExplicitLocalDeletionRetainsOlderLazyResourcesAndPublishesFallback()
    {
        WriteOriginal();
        string local = Path.Combine(Mods, "Junction", "Local");
        Directory.CreateDirectory(Path.Combine(local, "movies"));
        File.WriteAllText(Path.Combine(local, "mod.xml"), "<ModInfo><Name>Local</Name></ModInfo>");
        File.WriteAllText(Path.Combine(local, Video), "local");
        using GameResourceHost first = new(root, root, watch: true);
        using GameResourceHost second = new(root, root, watch: false);
        ModFile retained = Movie(second);

        first.Mods.DeleteLocalPackage(Assert.Single(first.Mods.InstalledPackages));

        Assert.False(Directory.Exists(local));
        PumpUntil(first, () => ReadMovie(first) == "base");
        PumpUntil(second, () => ReadMovie(second) == "base");
        Assert.Equal("local", Encoding.UTF8.GetString(retained.ReadBytes()));
    }

    [Fact]
    public void ReopensAcquiredResourcesAndRestoresLiveFieldProgressWithoutTouchingASaveSlot()
    {
        string game = TestResources.GameDirectory;
        string package = Path.Combine(Mods, "Junction", "Static");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(package, "mod.xml"), "<ModInfo><Name>Static</Name></ModInfo>");
        ModDirectories locations = new(Mods, [Mods], Mods, Mods);
        using GameResourceHost host = new(game, root, watch: false, modLocations: locations);
        Assert.SkipUnless(host.Resources.Source.Edition == GameDataEdition.Classic && host.Resources.ResourceLanguage == "en", "This fixture uses the optional Classic English resource profile.");
        ResourceKey font = new("main/sysfnt.tdw");
        byte[] original = host.Resources.Read(font);
        byte[] replacement = original.ToArray();
        replacement[^1] ^= 1;

        using GameAssets initialAssets = new(game, resources: host.Resources, modelOverrides: host);
        GameplaySaveComponentDocument initial = GameplaySaveFieldPartyResumeTests.ThreePartyDocument(initialAssets);
        GameSession session = new(host.RestoreResourceRebindState(initial, new GameState()));
        using GameWorld oldWorld = new(session, game, resources: host.Resources, modelOverrides: host);
        oldWorld.EnsureField();
        Assert.True(oldWorld.Apply(new(PlayerActionKind.Wait, Frames: 1)).Accepted);
        GameState before = session.State;
        GameplaySaveComponentDocument live = oldWorld.CaptureGameplaySave();
        Assert.NotNull(live.Progression!.FieldContinuation);

        File.WriteAllBytes(Path.Combine(package, "sysfnt.tdw"), replacement);
        host.Mods.RequestRefresh();
        bool requiresRebind = SpinWait.SpinUntil(() =>
        {
            host.Pump();
            return host.PendingResourceRebind is not null;
        }, TimeSpan.FromSeconds(8));
        Assert.True(requiresRebind, string.Join(Environment.NewLine, host.Mods.Diagnostics));
        Assert.Equal(original, host.Resources.Read(font));

        using GameResourceHost candidate = host.OpenResourceRebindCandidate(session.State.GameplayPreferences.Difficulty);
        Assert.True(SpinWait.SpinUntil(() => candidate.Pump(force: true), TimeSpan.FromSeconds(5)));
        candidate.FinishLanguageStartup(TestContext.Current.CancellationToken);
        GameSession next = new(candidate.RestoreResourceRebindState(live, before));
        using GameWorld reopened = new(next, game, resources: candidate.Resources, modelOverrides: candidate);
        reopened.EnsureField();
        GameplaySaveComponentDocument restored = reopened.CaptureGameplaySave();

        Assert.Equal(replacement, candidate.Resources.Read(font));
        Assert.Equal(original, host.Resources.Read(font));
        Assert.Same(before, session.State);
        Assert.Equal(live.Resume, restored.Resume);
        Assert.Equal(live.Economy.Items, restored.Economy.Items);
        Assert.Equal(live.Economy.Gil, restored.Economy.Gil);
        Assert.Equal(live.Progression.Story.Cells, restored.Progression!.Story.Cells);
        Assert.Equal(JsonSerializer.Serialize(live.Progression.Clocks.EventRandom), JsonSerializer.Serialize(restored.Progression.Clocks.EventRandom));
        Assert.Equal(live.Progression.Clocks.CrtRandom, restored.Progression.Clocks.CrtRandom);
        Assert.Equal(live.Progression.Clocks.MenuRandom, restored.Progression.Clocks.MenuRandom);
        Assert.Equal(live.Progression.Clocks.GlobalRandom, restored.Progression.Clocks.GlobalRandom);
        Assert.Equal(JsonSerializer.Serialize(live.Progression.FieldContinuation!.Scripts), JsonSerializer.Serialize(restored.Progression.FieldContinuation!.Scripts));
        Assert.True(reopened.Apply(new(PlayerActionKind.Wait, Frames: 1)).Accepted);
        Assert.Equal(oldWorld.Events.Frame + 1, reopened.Events.Frame);
        Assert.Empty(Directory.GetFiles(root, "*.m8s", SearchOption.AllDirectories));
    }

    private void WriteOriginal()
    {
        string basePath = Path.Combine(root, "Data", Video);
        Directory.CreateDirectory(Path.GetDirectoryName(basePath)!);
        File.WriteAllText(basePath, "base");
    }

    private ModPackageInstallPlan Publish(RemoteModEntry entry, string movie, bool reinstall = false, bool invalidStaticFile = false)
    {
        string zip = Path.Combine(root, Guid.NewGuid().ToString("N") + ".zip");
        using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            WriteEntry("mod.xml", $"<ModInfo><ID>{entry.Id}</ID><Name>Fixture</Name><Version>{entry.Version}</Version></ModInfo>");
            WriteEntry(Video, movie);
            if (invalidStaticFile)
            {
                WriteEntry("absent_table.tdw", "invalid static table");
            }
            void WriteEntry(string path, string content)
            {
                using StreamWriter writer = new(archive.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }
        ModPackageInstaller installer = Writer();
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        ModPackageInstallPlan plan = installer.InspectAsync(zip, entry, cancellationToken: cancellation).GetAwaiter().GetResult();
        installer.RequestInstallAsync(plan, reinstall: reinstall, cancellationToken: cancellation).GetAwaiter().GetResult();
        Apply(installer);
        return plan;
    }

    private ModPackageInstaller Writer() => ModLibraryProfile.CreateInstaller(Mods, root, "Classic", "en", junctionSupported: true, Mods);

    private bool ObserveInstallState(Func<ModPackageInstaller, bool> read)
    {
        using IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(Mods);
        return capture is not null && read(Writer());
    }

    private void Apply(ModPackageInstaller installer)
    {
        using ModDirectoryResourceLease capture = ModDirectoryResourceLease.Acquire(Mods, requestWriter: false, retainStartupForReader: true, generationReader: true);
        Assert.Null(Assert.Single(installer.ApplyLiveChanges()).Error);
    }

    private static void PumpUntil(GameResourceHost host, Func<bool> condition)
    {
        Assert.True(SpinWait.SpinUntil(() =>
        {
            host.Pump();
            return condition();
        }, TimeSpan.FromSeconds(10)), string.Join(Environment.NewLine, host.Mods.Diagnostics));
    }

    private static ModFile Movie(GameResourceHost host) => Assert.Single(host.Mods.Catalog.FindAll(ModFormat.Junction, Video));

    private static string BackingMovie(GameResourceHost host) => Path.Combine(Assert.Single(host.Mods.Catalog.Packages).ResourceRoot, Video);

    private static string ReadMovie(GameResourceHost host) => File.ReadAllText(host.ResolveGameFile(Video));

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
