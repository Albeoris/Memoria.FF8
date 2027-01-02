using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattleTypoonTests
{
    [Fact]
    public void OriginalInvertedCameraProjectsTheSkyOnlyWithTheWorldRotation()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII Typoon presentation checks.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        var resources = Ff7PcExecutableData.LoadBattleActorModelResources(installation);
        var layout = resources.TypoonLayout!.Value;
        var script = resources.SummonCameras!.Script(0x45, false);
        Ff7BattleSummonCameraContext cameraContext = new(0x45, Ff7PcExecutableData.LoadBattleCameraMath(installation));
        Ff7BattleSummonCameraState camera = new();
        var random = new Ff7BattleRng(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 510, random.NextCrt)
        {
            ActorRoot = _ => new(500, 0, 7400),
            TypoonLayout = () => layout
        };
        var state = Ff7BattlePrimaryEffects.ScheduleTypoon(new(), 400, 0, 0x10, 0x10);
        for (int tick = 0; tick <= 375; tick++)
        {
            camera = Ff7BattleSummonCamera.Advance(camera, script, cameraContext);
            state = Ff7BattlePrimaryEffects.Advance(state, context);
        }
        Assert.Equal(2048, Ff7BattlePrimaryEffects.TypoonPitch(375));
        var sky = Assert.Single(state.Draws.OfType<Ff7BattlePrimaryTypoonDraw>(), packet => packet.Resource == 1);
        Assert.Equal(new Ff7BattleParticlePoint(0, -20000, 7400), sky.Position);
        SceneCameraPlacement eye = new(Invert(camera.Position.Point), Invert(camera.Focus.Point));
        Assert.Equal(new Vector3(-10000, 8400, -5200), eye.Position);
        Assert.Equal(new Vector3(-1320, 20000, -7400), eye.Focus);

        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive battle = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        SceneFormation formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(311)!;
        Ff7BattleRenderer renderer = new(battle, formation.LocationId, magic, effectInstallation: installation);
        Ff7BattlePrimaryState isolated = new() { HideScene = true, Draws = [sky] };
        Assert.Equal(0, VisiblePixels(isolated));
        Assert.True(VisiblePixels(isolated with { Slots = state.Slots }) > 1000, "Typoon left its sky behind the inverted camera.");
        Assert.Equal(0, VisiblePixels(isolated));

        static Vector3 Invert(Ff7BattleCameraPoint point) => new(point.X, -point.Y, -400 - point.Z);

        int VisiblePixels(Ff7BattlePrimaryState effects)
        {
            renderer.Render(gpu, 320, 240, new(eye, []) { PrimaryEffects = effects });
            return GpuTestDevice.Read(gpu.Target).Count(color => (color.PackedValue & 0xFFFFFF) != 0);
        }
    }

    [Theory]
    [InlineData(127, 128, 1)]
    [InlineData(190, 192, 2)]
    public void CroppedSmokeClampsOnlyTheOriginalBottomRows(int origin, short v, int allowance)
    {
        byte[] header = new byte[0xEC];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0xE4), 768);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0xE8), origin);
        PcTexture texture = new(64, 64, 1, [[0]], new byte[64 * 64], header);
        BattleBillboardQuad quad = new(0, 0, -32, -32, 0, v, 44, 0, 64, 64);
        Assert.Equal(1, Renderer(quad, allowance).FrameCount);
        Assert.Throws<InvalidDataException>(() => Renderer(quad));
        Assert.Throws<InvalidDataException>(() => Renderer(quad, allowance - 1));
        Assert.Throws<InvalidDataException>(() => Renderer(quad with { Height = 65 }, allowance));
        Assert.Throws<InvalidDataException>(() => Renderer(quad with { V = (short)(v + 1) }, allowance));
        Assert.Throws<InvalidDataException>(() => Renderer(quad with { U = 1 }, allowance));

        Ff7BattleBillboardRenderer Renderer(BattleBillboardQuad source, int rows = 0)
        {
            return new([[source]], [texture], _ => 0, nativePageOrigin: true, bottomAllowance: rows);
        }
    }
}
