using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FieldEditorDecorationInstalledTests
{
    [Fact]
    public async Task InstalledClassroomHallDoorCanBeIsolatedAndScrubbedWithoutAdvancingScripts()
    {
        const int fieldId = 142;
        string? executable = Environment.GetEnvironmentVariable("MEMORIA_FF8_APP_PATH");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_GRAPHICS_TEST") == "1" && File.Exists(executable), "An installed game host is required.");
        string game = TestResources.GameDirectory;
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(60));
        CancellationToken token = deadline.Token;
        string mods = Directory.CreateDirectory(TestResources.ArtifactFile("decorations-mods")).FullName;
        FieldEditorTestState test = new(Story: 620, Party: [0], Bytes: new Dictionary<int, int> { [435] = 0, [1024] = 2, [1028] = 0 });
        await using FieldEditorPlayHost host = await FieldEditorPlayHost.StartAsync(new(executable!, game, FieldId: fieldId, ResourceLanguage: "en", ModsDirectory: mods, TestState: test) { IsAuthoringPreview = true }, token);
        host.SetViewport(800, 600);
        FieldEditorPlayStatus status;
        do
        {
            status = await host.GetStatusAsync(token);
            Assert.Null(status.Error);
        }
        while (!status.ReadyForInitialPreview);
        host.SetPaused(true);
        do
        {
            status = await host.GetStatusAsync(token);
            Assert.Null(status.Error);
        }
        while (!status.IsPaused);
        FieldEditorScene scene = Assert.IsType<FieldEditorScene>(await host.InspectAsync(token));
        Assert.Equal("bg2f_22", scene.FieldName);
        using GameAssets assets = new(game);
        JsmProgram program = JsmProgram.Read(assets.ReadFieldProgram(fieldId));
        EventObject door = program.Objects.First(obj => obj.BackgroundModuleIndex is int module
            && obj.Scripts.Any(script => script.ReachableOperations.Any(operation => program.Operations[operation].Opcode is Jsm.Opcode.BGANIME or Jsm.Opcode.RBGANIME))
            && scene.Decorations.Where(group => group.ModuleId == module).Select(group => group.State).Distinct().Count() >= 2);
        FieldEditorDecoration[] frames = scene.Decorations.Where(group => group.ModuleId == door.BackgroundModuleIndex).GroupBy(group => group.State).Select(group => group.First()).ToArray();
        FieldEditorFrame latest = await FrameAfter(0);
        await host.PreviewDecorationAsync(null, token);
        FieldEditorFrame before = await FrameAfter(latest.Sequence);
        await host.PreviewDecorationAsync(new(frames[0].ModuleId, frames[0].State, Isolate: true), token);
        FieldEditorFrame first = await FrameAfter(before.Sequence);
        await host.PreviewDecorationAsync(new(frames[^1].ModuleId, frames[^1].State, Isolate: true), token);
        FieldEditorFrame last = await FrameAfter(first.Sequence);
        Assert.False(before.Rgba.AsSpan().SequenceEqual(first.Rgba));
        Assert.False(first.Rgba.AsSpan().SequenceEqual(last.Rgba));
        Assert.Equal(scene.Frame, (await host.GetStatusAsync(token)).Frame);
        Assert.Equal(scene.Decorations, (await host.InspectAsync(token))!.Decorations);
        await host.PreviewDecorationAsync(null, token);
        FieldEditorFrame restored = await FrameAfter(last.Sequence);
        int restoredDifferences = Difference(before, restored);
        int isolatedDifferences = Difference(before, first);
        Assert.True(restoredDifferences < isolatedDifferences / 20, $"Isolating the module changed {isolatedDifferences} pixels; clearing isolation left {restoredDifferences} differing pixels.");

        async Task<FieldEditorFrame> FrameAfter(long sequence)
        {
            while (true)
            {
                if (host.ReadFrame(sequence) is { } frame)
                {
                    if (frame is { Width: 800, Height: 600 })
                    {
                        return frame;
                    }
                    sequence = frame.Sequence;
                }
                await Task.Delay(20, token);
            }
        }

        static int Difference(FieldEditorFrame first, FieldEditorFrame second)
        {
            int different = 0;
            for (int index = 0; index < first.Rgba.Length; index += 4)
            {
                if (!first.Rgba.AsSpan(index, 4).SequenceEqual(second.Rgba.AsSpan(index, 4)))
                {
                    different++;
                }
            }
            return different;
        }
    }
}
