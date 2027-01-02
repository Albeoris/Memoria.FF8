using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FieldEditorLayoutHostTests
{
    [Fact]
    public async Task PackagedAuthoringHostPresentsSourceLayoutWhenAnInstalledDevelopmentModelIsInvalid()
    {
        const int fieldId = 72;
        string? executable = Environment.GetEnvironmentVariable("MEMORIA_FF8_APP_PATH");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_GRAPHICS_TEST") == "1" && File.Exists(executable), "An installed game host is required.");
        string installation = TestResources.GameDirectory;
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(60));
        CancellationToken token = deadline.Token;
        string mods = Directory.CreateDirectory(TestResources.ArtifactFile("field-layout-mods")).FullName;
        await using FieldEditorPlayHost host = await FieldEditorPlayHost.StartAsync(new(executable!, installation, FieldId: fieldId, ResourceLanguage: "en", GraphicsBackend: GraphicsBackend.Auto, ModsDirectory: mods) { IsAuthoringPreview = true }, token);
        host.SetViewport(640, 480);
        FieldEditorPlayStatus status;
        do
        {
            status = await host.GetStatusAsync(token);
            Assert.True(status.Error is null, status.Error);
            await Task.Delay(20, token);
        }
        while (!status.ReadyForInitialPreview);
        Assert.Equal(fieldId, status.FieldId);
        Assert.NotEmpty(status.SourceLayoutReason!);
        Assert.Equal(0, status.Frame);
        FieldEditorScene scene = await host.PauseAndInspectAsync(token);
        Assert.True((await host.GetStatusAsync(token)).IsPaused);
        Assert.Equal(status.Frame, scene.Frame);
        Assert.Equal(fieldId, scene.FieldId);
        Assert.Empty(scene.Models);
        Assert.NotEmpty(scene.Triangles);
        FieldEditorFrame? frame;
        do
        {
            frame = host.ReadFrame(afterSequence: 0);
            await Task.Delay(20, token);
        }
        while (frame is not { Width: 640, Height: 480 });
        Assert.Equal(640 * 480 * 4, frame.Rgba.Length);
    }
}
