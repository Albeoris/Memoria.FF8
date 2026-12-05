using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class FieldEditorCatalogInstalledTests(ITestOutputHelper output)
{
    [Fact]
    public void OpensEveryInstalledFieldForAuthoring()
    {
        string installation = TestResources.GameDirectory;
        using GameAssets assets = new(installation);
        CancellationToken token = TestContext.Current.CancellationToken;
        IReadOnlyList<FieldCatalogEntry> catalog = assets.ReadEditableFieldCatalog(cancellationToken: token);
        Assert.Contains(catalog, field => field.Id == 907);
        List<string> failures = [];
        Dictionary<string, int> layoutReasons = [];
        foreach (FieldCatalogEntry field in catalog)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                FieldEditorScene scene;
                (FieldEditorScene? native, string? reason) = ReadNativePreview(assets, field, token);
                if (reason is not null)
                {
                    FieldAssets resource = assets.LoadFieldLayout(field.Id, out _);
                    FieldEditorLayoutPreview layout = new(resource);
                    Assert.Equal(320 * 240 * 4, layout.Render(320, 240).Length);
                    scene = layout.Inspect();
                    Assert.Equal(resource.Walkmesh.Triangles.Count, scene.Triangles.Length);
                    Assert.Equal(resource.Models.Count, scene.Models.Length);
                    string category = reason.Contains("camera", StringComparison.OrdinalIgnoreCase) ? "camera or scroll" : reason.StartsWith("Field ", StringComparison.Ordinal) ? "field script" : reason.StartsWith("The default entry", StringComparison.Ordinal) ? "default entry leaves or waits" : "other native requirements";
                    layoutReasons[category] = layoutReasons.GetValueOrDefault(category) + 1;
                }
                else
                {
                    scene = Assert.IsType<FieldEditorScene>(native);
                }
                Assert.Equal(field.Id, scene.FieldId);
                Assert.Equal(field.Name, scene.FieldName);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failures.Add($"{field.Id} {field.Name}: {exception.Message}");
            }
        }
        int layouts = layoutReasons.Values.Sum();
        output.WriteLine($"Opened {catalog.Count - layouts - failures.Count} live previews and {layouts} source layouts.");
        foreach ((string category, int count) in layoutReasons.OrderByDescending(pair => pair.Value))
        {
            output.WriteLine($"{category}: {count}");
        }
        Assert.True(failures.Count == 0, $"{failures.Count} of {catalog.Count} fields did not open.\n{string.Join('\n', failures)}");
        Assert.True(layouts < catalog.Count, "The authoring preview should still use the live engine when the default entry supports it.");
    }

    [Fact]
    public void FreshTimberEntryInitializesItsDrawPointOwner()
    {
        const int fieldId = 907;
        string installation = TestResources.GameDirectory;
        LaunchOptions options = new() { GameDirectory = installation, InitialState = new() { FieldId = fieldId } };
        GameSession session = FieldEditorStartup.CreateSession(options, null, out SceneEventState? startup, isAuthoringPreview: true);
        using GameWorld world = new(session, installation) { EditorInitialScene = startup, EditorInitialParty = FieldEditorStartup.FieldParty(options, null) };
        world.EnsureField();
        Assert.NotNull(world.Events.Scene.NativeDrawPointParticles);
        world.Events.Step();
        Assert.Equal(fieldId, world.Events.Scene.DrawPointReset?.FieldId);
        Assert.Null(world.Events.LastFault);
    }

    private static (FieldEditorScene? Scene, string? Reason) ReadNativePreview(GameAssets assets, FieldCatalogEntry field, CancellationToken token)
    {
        LaunchOptions options = new() { GameDirectory = assets.GameDirectory, InitialState = new() { FieldId = field.Id } };
        GameSession session = FieldEditorStartup.CreateSession(options, null, out SceneEventState? startup, isAuthoringPreview: true);
        using GameWorld world = new(session, assets.GameDirectory, sharedAssets: assets) { EditorInitialScene = startup, EditorInitialParty = FieldEditorStartup.FieldParty(options, null), CaptureEditorPicking = true };
        try
        {
            world.EnsureField();
            world.SetRenderSize(320, 240);
            for (int step = 0; ; step++)
            {
                token.ThrowIfCancellationRequested();
                string? reason = FieldEditorLayoutPreview.ReadReason(field.Id, session.State.FieldId, session.State.Scene, TimeSpan.FromSeconds(step / (double)EventEngine.SimulationFps), null);
                if (reason is not null)
                {
                    return (null, reason);
                }
                world.Events.Step();
                world.CommitFieldPresentation();
                if (world.CanPresentCurrentField && !FieldPresentationReadiness.HasPendingInitialization(world.Events.Scene.NativeFieldInitialization) && world.Events.FieldFade?.Physical.Mode != 2 && world.Events.FieldFade?.Draw.Mode is not NativeFadeDrawMode.Black)
                {
                    Assert.Equal(320 * 240 * 4, world.Render(TimeSpan.Zero, rareCardMarkers: false).Length);
                    return (world.InspectEditorField(), null);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException or EventScriptException)
        {
            return (null, FieldEditorLayoutPreview.ReadReason(field.Id, session.State.FieldId, session.State.Scene, TimeSpan.Zero, exception.Message));
        }
    }
}
