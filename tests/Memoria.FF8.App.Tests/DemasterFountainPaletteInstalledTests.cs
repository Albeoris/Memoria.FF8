using System.Security.Cryptography;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Color = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class DemasterFountainPaletteInstalledTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OriginalFountainUsesItsAllocatedArtworkOnCpuAndGpu(bool restoreCheckpoint)
    {
        string pagePath = TestResources.FixturePath("field-fountain-page");
        string? checkpoint = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_STATE");
        Assert.SkipUnless(!restoreCheckpoint || File.Exists(checkpoint), "Set MEMORIA_FF8_FIELD_STATE to a standalone fountain field save.");
        byte[]? checkpointHash = restoreCheckpoint ? SHA256.HashData(File.ReadAllBytes(checkpoint!)) : null;
        GameState? restored = restoreCheckpoint ? GameSession.Load(checkpoint!) : null;
        Assert.SkipUnless(restored is null || restored.FieldId == 757, "Fountain continuation requires a field757 standalone save.");
        using InstalledBattleResourceFixture fixture = new();
        SceneEventState? startup = null;
        GameSession session = restored is not null ? new(restored) : FieldEditorStartup.CreateSession(new() { GameDirectory = TestResources.GameDirectory, InitialState = new() { FieldId = 757 } }, null, out startup, fixture.Host);
        using GameWorld world = new(session, TestResources.GameDirectory, resources: fixture.Host.Resources, resolveGameFile: fixture.Host.ResolveGameFile);
        if (!restoreCheckpoint)
        {
            world.EditorInitialScene = startup;
        }
        Assert.True(world.EnsureField());
        FieldAssets field = Assert.IsType<FieldAssets>(world.Field);
        Assert.Equal((757, "glstaup4"), (field.Id, field.Name));
        if (!restoreCheckpoint)
        {
            for (int tick = 0; tick < 30 && (!world.Events.BackgroundStates.TryGetValue(0, out int frame) || frame < 0); tick++)
            {
                world.Events.Step();
                Assert.Null(world.Events.LastFault);
            }
        }
        var animation = Assert.Single(world.Events.Capture().GetProperty("BackgroundAnimations").EnumerateArray(), value => value.GetProperty("Id").GetInt32() == 0);
        Assert.True(animation.GetProperty("Active").GetBoolean() && animation.GetProperty("Loop").GetBoolean());
        Assert.Equal((0, 9, 4), (animation.GetProperty("First").GetInt32(), animation.GetProperty("Last").GetInt32(), animation.GetProperty("Speed").GetInt32()));
        world.SetRenderSize(640, 448);
        FieldRenderer renderer = new(field, 640, 448, nativeMovieViewport: true);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        List<int> sequence = [];
        byte[]? firstFrame = null;
        int firstState = world.Events.BackgroundStates[0];
        int requiredStates = restoreCheckpoint ? 1 : 11;
        for (int tick = 0; tick < 100 && sequence.Count < requiredStates; tick++)
        {
            int state = world.Events.BackgroundStates[0];
            if (sequence.Count == 0 || sequence[^1] != state)
            {
                sequence.Add(state);
                renderer.TriangleRenderer = null;
                byte[] cpu = renderer.Render(world.Events.BackgroundStates, [], TimeSpan.Zero).ToArray();
                if (restoreCheckpoint)
                {
                    world.Render(TimeSpan.Zero);
                }
                var sources = fixture.Host.Resources.CaptureTextureSources();
                var presented = restoreCheckpoint ? world.BindPresentedFieldTextureSources(sources) : GameWorld.BindPresentedFieldTextureSources(renderer, field, sources);
                Assert.Contains(field.Background.Where(tile => tile.AnimationId == 0 && tile.AnimationState == state), tile => presented.Any(source => source.Context.Key == tile.Texture?.TextureKey && source.Context.NativeAlias?.FieldPaletteSlot is >= 0 && source.Context.NativeAlias.FieldPaletteSlot == renderer.ReadNativePaletteSlot(tile) && source.Resolved.Provenance == renderer.ReadPresentedBackgroundTexture(tile)?.Provenance && source.Resolved.IsModReplacement));
                renderer.TriangleRenderer = gpu;
                renderer.Render(world.Events.BackgroundStates, [], TimeSpan.Zero);
                Color[] pixels = GpuTestDevice.Read(gpu.Target);
                const int sample = 334 * 640 + 571;
                Assert.InRange(Math.Abs(cpu[sample * 4] - pixels[sample].R), 0, 1);
                Assert.InRange(Math.Abs(cpu[sample * 4 + 1] - pixels[sample].G), 0, 1);
                Assert.InRange(Math.Abs(cpu[sample * 4 + 2] - pixels[sample].B), 0, 1);
                Assert.Equal(255, pixels[sample].A);
                if (!restoreCheckpoint && state == 9)
                {
                    BackgroundTile water = field.Background.First(tile => tile.AnimationId == 0 && tile.AnimationState == 9 && tile.NativeTexturePage == 54);
                    Assert.Equal(6, renderer.ReadNativePaletteSlot(water));
                    var selected = Assert.IsType<Memoria.FF8.Resources.TextureValue>(renderer.ReadPresentedBackgroundTexture(water));
                    var source = Assert.Single(presented, value => value.Context.Key == water.Texture!.TextureKey);
                    Assert.Equal(6, source.Context.NativeAlias!.FieldPaletteSlot);
                    Assert.Equal(selected.Provenance, source.Resolved.Provenance);
                    Assert.Equal(new Rgba32(40, 40, 34, 255), new Rgba32(cpu[sample * 4], cpu[sample * 4 + 1], cpu[sample * 4 + 2], cpu[sample * 4 + 3]));
                    var supplied = fixture.Host.Mods.Catalog.Files.First(file => selected.Provenance == $"{file.PackageId}/{file.RelativePath}@{file.Revision}");
                    Assert.Equal("textures/field_bg/gl/glstaup4/glstaup4_6.dds", supplied.RelativePath);
                    Assert.Equal(SHA256.HashData(File.ReadAllBytes(pagePath)), SHA256.HashData(supplied.ReadBytes()));
                }
                if (sequence.Count == 1)
                {
                    firstFrame = cpu;
                }
                else if (sequence.Count == 11)
                {
                    Assert.Equal(firstState, state);
                    Assert.Equal(firstFrame, cpu);
                }
            }
            if (sequence.Count < requiredStates)
            {
                world.Events.Step();
                Assert.Null(world.Events.LastFault);
            }
        }
        Assert.Equal(requiredStates, sequence.Count);
        Assert.Equal(Enumerable.Range(0, requiredStates).Select(index => (firstState + index) % 10), sequence);
        if (restoreCheckpoint)
        {
            Assert.Equal(checkpointHash, SHA256.HashData(File.ReadAllBytes(checkpoint!)));
        }
    }
}
