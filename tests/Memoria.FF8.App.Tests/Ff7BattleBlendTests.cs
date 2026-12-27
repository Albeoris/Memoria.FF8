using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattleBlendTests
{
    [Fact]
    public void InstalledEffectLayersChooseBlendPerResource()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVII installation.");
        var installation = Ff7Installation.Discover(directory!);
        using var battle = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using var magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        var formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(311)!;
        var renderer = new Ff7BattleRenderer(battle, formation.LocationId, magic, effectInstallation: installation);
        SceneCameraPlacement eye = new(new(150, -2900, -6500), Vector3.Zero);
        SubmissionProbe capture = new();
        Check(new Ff7BattlePrimaryFireDraw(new(0, 0, 0, 0, 2)), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryBoltStrikeDraw(new(0, 0, 0, 0), 2), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryDemiDraw(Ff7BattleDemiLayer.Trail, new(0, 0, 0), 0, 4096), TriangleBlend.Alpha);
        Check(new Ff7BattlePrimaryDemiDraw(Ff7BattleDemiLayer.Lightning, new(0, 0, 0), 0, 4096), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryDemiDraw(Ff7BattleDemiLayer.Orb, new(0, 0, 0), 0, 4096), TriangleBlend.Alpha);
        Check(new Ff7BattlePrimaryBolt3SpriteDraw(new(0, 0, 0), 0, false, 0, 0, 255), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryNeoBahamutDraw(16, new(0, 0, 0), 4096), TriangleBlend.Alpha);
        Check(new Ff7BattlePrimaryNeoBahamutDraw(17, new(0, 0, 0), 4096), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryNeoBahamutDraw(19, new(0, 0, 0), 4096), TriangleBlend.Replace);
        Check(new Ff7BattlePrimaryShadowFlareDraw(Ff7BattleShadowFlarePart.Ground, new(0, 0, 0), 0, 4096, 0, 255), TriangleBlend.Alpha);
        Check(new Ff7BattlePrimaryDeathMagicDraw(new(0, 0, 0), 2, 4096, 255), TriangleBlend.Add);
        Ff7BattleBraverPoint origin = new(0, 0, 0);
        Check(new Ff7BattlePrimaryHarrierSpriteDraw(2, origin, 1), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryFallingRocksDraw(11, origin, 1, 255), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryConfuMissileSpriteDraw(10, origin, 1), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryIcicleDropDraw(4, origin, 1, 255), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryPetrifiedFrogSpriteDraw(3, origin, 1), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryScopeSpriteDraw(origin, 0, 1, Search: true), TriangleBlend.Add);
        Check(new Ff7BattlePrimarySelfDestructDraw(origin, 1), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryShotSpriteDraw(Ff7BattleShotKind.Wheel, 6, origin, 1, 4096, 0, null), TriangleBlend.Add);
        Check(new Ff7BattlePrimarySmokeBulletSpriteDraw(origin, 2, 1, 4096, 255), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryDragonFangSpriteDraw(16, origin, 1, 4096, DarkBreath: true), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryDragonFangSpriteDraw(21, origin, 1, 4096), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryDynamiteFragmentDraw(origin, 1, 0, 255), TriangleBlend.Add);
        Check(new Ff7BattlePrimaryBombBlastDraw(6, origin, 1, 4096, 255), TriangleBlend.Add);
        foreach (bool flag in new[] { false, true })
        {
            Check(new Ff7BattleElectromagSpriteDraw(16, origin, 1, 4096, 128, Additive: flag), TriangleBlend.Add);
            Check(new Ff7BattleTailLaserSpriteDraw(new(5, origin, 1, 4096, Additive: flag)), TriangleBlend.Add);
            Check(new Ff7BattleTailLaserSpriteDraw(new(5, origin, 1, 4096, Additive: flag) { Thunder = true }), TriangleBlend.Add);
            Check(new Ff7BattlePrimaryLuckyGirlDraw(0, origin, 4096, 128, flag), TriangleBlend.Add);
            Check(new Ff7BattlePrimaryLuckyGirlDraw(1, origin, 4096, 128, flag), TriangleBlend.Add);
            Check(new Ff7BattlePrimaryLuckyGirlDraw(2, origin, 4096, 128, flag), TriangleBlend.Add);
        }
        Check(new Ff7BattlePrimaryNeoBahamutDraw(7, new(0, 0, 0), 256), TriangleBlend.Replace);
        float opaqueExtent = capture.Extent;
        Assert.True(opaqueExtent > 0);
        Check(new Ff7BattlePrimaryNeoBahamutDraw(8, new(0, 0, 0), 256), TriangleBlend.Add);
        Assert.InRange(capture.Extent / opaqueExtent, 1.99f, 2.01f);
        Check(new Ff7BattlePrimaryIceDraw(new(0, 0, 0, 320), 3), TriangleBlend.Add);
        float ice = capture.Brightness;
        Assert.True(ice > 0);
        Check(new Ff7BattlePrimaryIceDraw(new(0, 0, 0, 320), 10), TriangleBlend.Add);
        Assert.Equal(73f / 201, capture.Brightness / ice, precision: 4);

        void Check(Ff7BattlePrimaryDraw draw, TriangleBlend expected)
        {
            Ff7BattlePrimaryState state = new() { HideScene = true, Draws = [draw] };
            renderer.Render(capture, 320, 240, new(eye, []) { PrimaryEffects = state });
            Assert.True(capture.Layers.Count > 0, $"No triangles for {draw}.");
            Assert.All(capture.Layers, layer => Assert.Equal((expected, expected == TriangleBlend.Alpha ? 128 : 255), layer));
        }
    }

    [Fact]
    public void SmokeProjectionAndPrimaryQueueSubmitEachParticleOnce()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVII installation.");
        var installation = Ff7Installation.Discover(directory!);
        using var battle = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using var magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        var formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(300)!;
        var renderer = new Ff7BattleRenderer(battle, formation.LocationId, magic, grenadeTexture: Ff7BattleGrenadeResources.Load(installation));
        SceneCameraPlacement eye = new(new(150, -2900, -6500), new(0, 0, 0));
        SubmissionProbe capture = new();
        var state = Ff7BattleSmokeShotEffect.Start(0x10);
        for (int tick = 0; tick < 8; tick++)
        {
            state = Ff7BattleSmokeShotEffect.Advance(state, () => new(-800, -300, -500), _ => Vector3.Zero).State;
        }
        Assert.NotEmpty(state.Sprites);
        Ff7BattlePrimaryState queue = state.Primary! with { HideScene = true };
        Ff7BattleRenderFrame primary = new(eye, []) { PrimaryEffects = queue };
        renderer.Render(capture, 320, 240, primary);
        var expected = capture.Layers.ToArray();
        Assert.NotEmpty(expected);
        renderer.Render(capture, 320, 240, primary with { SmokeShot = state with { Primary = null } });
        Assert.Equal(expected, capture.Layers);
        renderer.Render(capture, 320, 240, new(eye, []) { SmokeShot = state with { Primary = queue } });
        Assert.Equal(expected, capture.Layers);
        Assert.All(expected, layer => Assert.Equal((TriangleBlend.Add, 255), layer));

        Ff7BattleRenderFrame mixed = primary with
        {
            PrimaryEffects = queue with
            {
                Draws = [.. queue.Draws, new Ff7BattlePrimarySmogCloudDraw(4, new(0, 0, 0), 8), new Ff7BattlePrimarySmogSpriteDraw(new(new(0, 0, 0), 0, 2, 4096), 4)]
            }
        };
        renderer.Render(capture, 320, 240, mixed);
        Assert.True(capture.Layers.Count > expected.Length);
        Assert.All(capture.Layers, layer => Assert.Equal((TriangleBlend.Add, 255), layer));
        Ff7BattleHitmarkDefinition grenade = Ff7PcExecutableData.LoadBattleHitmarks(installation)[0x2C];
        Ff7BattleHitmarkState hit = new(4, grenade, grenade.Cues[0].Frame, new(0, 0, 0));
        Ff7BattleBigShotParticle fragment = new(Ff7BattleBigShotParticleKind.Fragment, 0, 0, new(0, 0, 0), new(0, 0, 0), 4096);
        Ff7BattleBigShotState shot = new(4, Frame: 1, Particles: [fragment]);
        Ff7BattleRenderFrame hitFrame = primary with { Hitmarks = [hit], PrimaryEffects = new() { HideScene = true } };
        renderer.Render(capture, 320, 240, hitFrame);
        Assert.NotEmpty(capture.Layers);
        Assert.All(capture.Layers, layer => Assert.Equal((TriangleBlend.Add, 255), layer));
        int hitCount = capture.Layers.Count;
        Ff7BattleRenderFrame fragments = hitFrame with { PrimaryEffects = new() { HideScene = true, Draws = [new Ff7BattlePrimaryBigShotDraw(shot)] } };
        renderer.Render(capture, 320, 240, fragments);
        Assert.True(capture.Layers.Count > hitCount);
        Assert.All(capture.Layers, layer => Assert.Equal((TriangleBlend.Add, 255), layer));
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 256; frame++)
        {
            renderer.Render(capture, 320, 240, mixed);
            renderer.Render(capture, 320, 240, fragments);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void PixelOutputSeparatesAdditiveAndTranslucentLayers()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        var texture = new PcTexture(2, 2, 4, [[0u]], new byte[16], new byte[0xEC])
        {
            ExternalImage = _ => new(2, 2, new uint[] { 0xFF604020, 0xFF604020, 0xFF604020, 0xFF604020 })
        };
        BattleBillboardQuad quad = new(0, 0, -1, -1, 0, 0, 0, 0, 2, 2);
        Ff7BattleBillboardRenderer glow = new([[quad]], [texture], _ => 0, TriangleBlend.Add);
        Ff7BattleBillboardRenderer mist = new([[quad]], [texture], _ => 0, TriangleBlend.Alpha);
        gpu.Begin(64, 64, new Vector4(32, 32, 32, 255) / 255, 0);
        glow.Draw(gpu, 0, new(-8, 0, 32), 64, 64, 32);
        mist.Draw(gpu, 0, new(8, 0, 32), 64, 64, 32);
        gpu.End();
        var pixels = GpuTestDevice.Read(gpu.Target);
        var added = pixels[32 * 64 + 24];
        var blended = pixels[32 * 64 + 40];
        Assert.Equal((128, 96, 64), ((int)added.R, (int)added.G, (int)added.B));
        Assert.Equal((64, 48, 32), ((int)blended.R, (int)blended.G, (int)blended.B));
    }

    private sealed class SubmissionProbe : ITriangleRenderer
    {
        public List<(TriangleBlend Blend, int Alpha)> Layers { get; } = [];
        public float Extent { get; private set; }
        public float Brightness { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Layers.Clear();
            Extent = 0;
            Brightness = 0;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Layers.Add((material.Blend, (int)MathF.Round(material.AlphaMultiplier * a.Color.W * 255)));
            // Undo perspective so the two rock resources can be compared at the same origin.
            Extent = Math.Max(Extent, Math.Max(Unproject(a), Math.Max(Unproject(b), Unproject(c))));
            Brightness = Math.Max(Brightness, a.Color.X + a.Color.Y + a.Color.Z);

            static float Unproject(in TriangleVertex vertex) => Vector2.Distance(vertex.Position, new(160, 120)) / vertex.Depth;
        }

        public void End()
        {
        }
    }
}
