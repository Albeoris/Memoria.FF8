using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class NativeBattleVictoryEyeRenderingInstalledTests
{
    [Fact]
    public void OriginalVictoryPoseKeepsBothEyesOnTheSelectedMaterialAfterRestoreAndReopen()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(directory), "Select optional Remastered resources with MEMORIA_FF8_REMASTERED_GAME_DIR.");
        using IResourceSource source = GameDataSourceFactory.Open(directory!);
        ResourceService resources = new(source);
        VerifyVictory(directory!, resources, 3, 18);
    }

    [Fact]
    public void Linked_upload_preserves_the_visible_body_across_eye_copies_and_restore()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Select an installed Remastered game.");
        using InstalledBattleResourceFixture installed = new(directory);
        VerifyVictory(directory, installed.Host.Resources, 4, 23);
    }

    private static void VerifyVictory(string directory, ResourceService resources, int character, int weapon)
    {
        using GameAssets game = new(directory, resources: resources);
        using BattleAssets assets = new(directory, resources);
        BattleModel model = assets.LoadPlayer(character);
        NativeBattleGraphicsResource standing = assets.ReadNativeGraphicsResource(new() { Id = "party", IsPlayer = true, ModelId = character, WeaponId = weapon });
        NativeBattleVictoryModelSection section = game.ReadNativeBattleGraphicsRules().VictoryModelSections!.Value.Single(value => value.Model == character);
        NativeBattleGraphicsResource victory = NativeBattleVictoryResources.ReadAnimationBank(assets.ReadNativeBattleFile(766), standing, section.Section);
        NativeBattlePoseSource motion = victory.PoseSource!;
        byte animation = checked((byte)(victory.AnimationFrames.Length - 1));
        NativeBattleDecodedPose pose = motion.Sample(animation, victory.AnimationFrames[animation], 0);
        IReadOnlyList<Vector3[]> posed = model.PoseNative(pose);
        List<Vector3> eyePoints = [];
        foreach ((BattleMesh mesh, int index) in model.Meshes.Select((mesh, index) => (mesh, index)))
        {
            foreach (BattleFace face in mesh.Faces.Where(face => face.Texture == 1 && face.Uv.Min(uv => uv.Y) < 70 && face.Uv.Max(uv => uv.Y) > 20 && face.Uv.Min(uv => uv.X) < 65))
            {
                eyePoints.AddRange(face.Vertices.Select(vertex => posed[index][vertex]));
            }
        }
        Assert.NotEmpty(eyePoints);
        Vector3 minimum = new(eyePoints.Min(point => point.X), eyePoints.Min(point => point.Y), eyePoints.Min(point => point.Z));
        Vector3 maximum = new(eyePoints.Max(point => point.X), eyePoints.Max(point => point.Y), eyePoints.Max(point => point.Z));
        Vector3 center = (minimum + maximum) / 2;
        float radius = Vector3.Distance(minimum, maximum) / 2;
        BattleCamera camera = new(center + new Vector3(radius * 0.1f, 0, -radius * 3.2f), center, 0.65f);
        if (character == 4)
        {
            center.Y = maximum.Y - radius * 0.22f;
            camera = new(center + new Vector3(radius * 0.45f, radius * 0.12f, radius * 0.9f), center, 0.65f);
        }
        NativeBattleModelTextureLoad load = NativeBattleModelTextures.Prepare507400(model.NativeBodyTexturePack!, 0);
        NativeBattleEffectTextureState state = NativeBattleModelTextures.Enqueue507400(NativeBattleEffectTextureState.FromColdProcess(), load).Drain505D20().State;
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        var original = Capture("body");
        NativeBattleEffectHeapAllocation pack = Assert.IsType<NativeBattleEffectHeapAllocation>(standing.LinkedTexturePack);
        NativeBattleModelTextureCacheLoad attachment = NativeBattleModelTextureCache.Initialize508260(null).LoadLinkedWeapon((byte)weapon, 0, pack);
        state = NativeBattleModelTextures.Enqueue507400(state, attachment.Upload!).Drain505D20().State;
        var opened = Capture("victory-open");
        Assert.True(original.Cpu.AsSpan().SequenceEqual(opened.Cpu), "Linked upload changed the CPU body draw.");
        Assert.True(original.Gpu.AsSpan().SequenceEqual(opened.Gpu), "Linked upload changed the GPU body draw.");
        Copy(1);
        var closed = Capture("victory-closed");
        Assert.False(opened.Cpu.AsSpan().SequenceEqual(closed.Cpu));
        Assert.False(opened.Gpu.AsSpan().SequenceEqual(closed.Gpu));
        state = NativeBattleStorageSnapshots.Restore(NativeBattleStorageSnapshots.Capture(state));
        var restored = Capture("victory-restored-closed");
        Assert.Equal(closed.Cpu, restored.Cpu);
        Assert.Equal(closed.Gpu, restored.Gpu);
        Copy(0);
        var reopened = Capture("victory-reopened");
        Assert.Equal(opened.Cpu, reopened.Cpu);
        Assert.Equal(opened.Gpu, reopened.Gpu);

        void Copy(int variant)
        {
            NativeBattleTextureCopy copy = NativeBattleTextureMotion.Plan50C780(model.NativeTextureAnimations, load.AllocatedSlots, 0, variant)!;
            state = state.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY).Drain505D20().State;
        }

        (byte[] Cpu, byte[] Gpu) Capture(string name)
        {
            BattleActorDraw actor = new(model, Vector3.Zero) { NativePose = pose, NativeTextureBinding = load.Binding, NativeTextures = state };
            BattleRenderer cpu = new(960, 960);
            byte[] pixels = cpu.Render(new BattleStage(0, [], []), [actor], camera).ToArray();
            Assert.True(cpu.DrawnTriangles > 0);
            BattleRenderer hardware = new(960, 960) { TriangleRenderer = gpu };
            hardware.Render(new BattleStage(0, [], []), [actor], camera);
            byte[] gpuPixels = GpuTestDevice.Read(gpu.Target).SelectMany(pixel => new[] { pixel.R, pixel.G, pixel.B, pixel.A }).ToArray();
            string? evidence = Environment.GetEnvironmentVariable("MEMORIA_FF8_MOD_EVIDENCE_DIRECTORY");
            if (!string.IsNullOrEmpty(evidence))
            {
                evidence = Path.Combine(evidence, model.Name);
                Directory.CreateDirectory(evidence);
                using var bitmap = GameUi.BattlePreviewCanvas.BitmapFromRgba(pixels, 960, 960);
                bitmap.Save(Path.Combine(evidence, name + "-cpu.png"));
                using FileStream output = File.Create(Path.Combine(evidence, name + "-gpu.png"));
                gpu.Target.SaveAsPng(output, 960, 960);
            }
            return (pixels, gpuPixels);
        }
    }
}
