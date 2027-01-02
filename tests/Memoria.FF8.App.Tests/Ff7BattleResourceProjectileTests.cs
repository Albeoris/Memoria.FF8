using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattleResourceProjectileTests
{
    private static Ff7BattlePrimaryContext Context(Func<int> random) => new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 125, random,
        JointPoint: (slot, selector) => selector == 0 ? new(slot == 0 ? 0 : 2000, -420, 820) : throw new InvalidOperationException())
    {
        BaseCollisionRadius = _ => 250
    };

    [Theory]
    [InlineData(0, 0, 4, 18, 0, -380, -420, 820)]
    [InlineData(32, 0, 13, 484, 1, -20, -967, 820)]
    [InlineData(33, 0, 18, 484, 2, 0, -1065, 896)]
    [InlineData(62, 0, 6, 50, 1, -380, -420, 820)]
    [InlineData(62, 1, 5, 50, 1, 0, -420, 820)]
    [InlineData(73, 0, 11, 342, 0, -141, -583, 820)]
    [InlineData(76, 0, 5, 342, 0, -420, -420, 820)]
    [InlineData(85, 0, 6, 342, 0, -420, -420, 820)]
    [InlineData(87, 0, 7, 345, 0, 0, -420, 820)]
    [InlineData(88, 0, 20, 345, 0, 0, -420, 820)]
    [InlineData(95, 0, 26, 341, 42, 0, -420, 820)]
    [InlineData(101, 0, 21, 225, 2, 0, -1080, 820)]
    [InlineData(114, 0, 17, 274, 2, 0, -1008, 820)]
    public void WeaponControllersMatchTheBattleClock(byte selector, int random, int contact, int sound, int calls, int x, int y, int z)
    {
        int draws = 0;
        int samples = 0;
        Ff7BattlePrimaryContext context = Context(() =>
        {
            samples++;
            return random;
        });
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleResourceProjectile(new(), selector, 0, 0x10, context);
        for (int age = 0; age <= 30; age++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            var packets = state.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>().ToArray();
            draws += packets.Length;
            if (age == 0)
            {
                Assert.Equal(new Ff7BattleGungnirPoint(x, y, z), Assert.Single(packets).Position);
            }
            if (selector == 85)
            {
                var ribbons = state.Draws.OfType<Ff7BattlePrimaryThrowSpearTrailDraw>().ToArray();
                Assert.Equal(age < 24 ? 2 : 0, ribbons.Length);
                if (age == 0)
                {
                    Assert.Equal(new Ff7BattleThrowSpearEdge(new(828, -450, 830), new(828, -450, 828), 45), ribbons[0].Edges[2]);
                }
                if (age == 7)
                {
                    Assert.Equal(23, ribbons[0].Edges.Length);
                    Assert.Equal(122, ribbons[0].Edges[1].Brightness);
                }
            }
            if (selector == 62 && random == 1 && age == 7)
            {
                Assert.True(Assert.Single(packets) is { Additive: true, Fade: 170 });
            }
            if (selector == 62 && random == 1 && age == 30)
            {
                Assert.Equal(new Ff7BattleGungnirPoint(12000, -12224, 820), Assert.Single(packets).Position);
            }
            if (selector == 88 && age == 20)
            {
                Assert.Equal(new Ff7BattleBraverPoint(3563, 0, 2018), Assert.Single(packets).Basis.Forward);
            }
            if (age == contact)
            {
                Assert.Equal(0x10, state.ImpactTargets);
                Assert.Equal(sound, Assert.Single(state.PositionedSounds).Sound);
            }
            else
            {
                Assert.Equal(0, state.ImpactTargets);
                if (selector == 88 && age == 6 || selector == 95 && age is >= 11 and <= 17)
                {
                    Assert.Equal(345, Assert.Single(state.PositionedSounds).Sound);
                }
                else
                {
                    Assert.Empty(state.PositionedSounds);
                }
            }
        }
        Assert.Equal(selector switch { 88 => 25, 95 => 145, _ => 31 }, draws);
        Assert.Equal(calls, samples);
        Assert.False(state.HasCallbacks);
    }

    [Theory]
    [InlineData(1, 72)]
    [InlineData(2, 78)]
    [InlineData(3, 80)]
    [InlineData(4, 81)]
    [InlineData(5, 68)]
    [InlineData(6, 82)]
    public void CoinDistributesPairsInShuffledRoundsAndContactsOnce(int count, int calls)
    {
        int samples = 0;
        int draws = 0;
        Ff7BattlePrimaryContext context = Context(() =>
        {
            samples++;
            return 0;
        });
        ushort mask = (ushort)(((1 << count) - 1) << 4);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleResourceProjectile(new(), null, 0, mask, context);
        for (int age = 0; age <= 30; age++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            draws += state.Draws.Count;
            Assert.Equal(age == 25 ? mask : 0, state.ImpactTargets);
            if (age == 0)
            {
                Assert.Equal(672, Assert.Single(state.PositionedSounds).Sound);
                Assert.Equal(2, state.Draws.Count);
                var first = Assert.IsType<Ff7BattlePrimaryResourceProjectileDraw>(state.Draws[0]);
                Assert.Equal(new Ff7BattleBraverPoint(395, 3217, -462), first.Basis.Right);
                Assert.Equal(new Ff7BattleBraverPoint(-3209, 462, 465), first.Basis.Forward);
            }
            else
            {
                Assert.Empty(state.PositionedSounds);
            }
            if (age == 1)
            {
                Assert.Equal(new Ff7BattleGungnirPoint(437, -483, 757), Assert.IsType<Ff7BattlePrimaryResourceProjectileDraw>(state.Draws[0]).Position);
            }
            if (age == 10)
            {
                Assert.True(Assert.IsType<Ff7BattlePrimaryResourceProjectileDraw>(state.Draws[0]) is { Additive: true, Fade: 4096 });
            }
        }
        Assert.Equal(11 * count * (24 / count), draws);
        Assert.Equal(calls, samples);
        Assert.False(state.HasCallbacks);
    }

    [Fact]
    public void SpinningWeaponPreservesTheOriginalTrigonometricPrecision()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = Context(() => calls++ == 0 ? 56 : 59);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleResourceProjectile(new(), 33, 0, 0x10, context);
        for (int tick = 0; tick <= 26; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
        }
        var packet = Assert.Single(state.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>());
        Assert.Equal(new Ff7BattleBraverPoint(-3841, -1335, -486), packet.Basis.Right);
    }

    [Theory]
    [InlineData(5, 1, 0.125f)]
    [InlineData(7, 0, 0.5f)]
    public void MotionUsesAdjacentCallbacksWithoutMovingTheSimulation(long tick, int halfStep, float fraction)
    {
        Ff7BattleActorMotionTimeline timeline = new();
        Ff7BattlePrimaryContext context = Context(() => 0);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleResourceProjectile(new(), 87, 0, 0x10, context);
        state = Ff7BattlePrimaryEffects.Advance(state, context);
        timeline.BeginFrame(1, 1, 0);
        Assert.Null(timeline.SampleProjectiles(state.Draws));
        Ff7BattlePrimaryState next = Ff7BattlePrimaryEffects.Advance(state, context);
        var packet = Assert.Single(next.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>());
        timeline.BeginFrame(2, tick, halfStep / 120d);
        Ff7BattleProjectileBlend sample = timeline.SampleProjectiles(next.Draws)!.Value;
        Matrix4x4 middle = sample.WorldTransform(packet);
        Assert.Equal(333 * fraction, middle.Translation.X);
        Assert.Equal(333, packet.Position.X);
        Assert.Equal(1, middle.GetDeterminant(), 4);
        Assert.Equal(packet.WorldTransform(), sample.WorldTransform(packet with { Part = 1 }));
        Assert.Equal(packet.WorldTransform(), sample.WorldTransform(packet with { Frame = 0 }));
        Assert.Equal(packet.WorldTransform(), sample.WorldTransform(packet with { Slot = packet.Slot + 1 }));

        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int repeat = 0; repeat < 128; repeat++)
        {
            middle = timeline.SampleProjectiles(next.Draws)!.Value.WorldTransform(packet);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(0, allocated);
        Assert.Equal(333 * fraction, middle.Translation.X);
        timeline.BeginFrame(4, 13, 0);
        Assert.Null(timeline.SampleProjectiles(next.Draws));
        timeline.Reset();
        Assert.Null(timeline.SampleProjectiles(next.Draws));
    }

    [Fact]
    public void EveryWeaponDispatchUsesAnInstalledMesh()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleRenderer renderer = new(archive, 10, magic);
        Ff7BattlePrimaryContext context = Context(() => 0);
        Counter counter = new();
        for (byte selector = 0; selector < 127; selector++)
        {
            Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleResourceProjectile(new(), selector, 0, 0x10, context);
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Ff7BattlePrimaryResourceProjectileDraw draw = Assert.Single(state.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>());
            Assert.Equal(selector, draw.WeaponSelector);
            Vector3 center = draw.Position.Position;
            Ff7BattleRenderFrame frame = new(new(center + new Vector3(300, -200, -1100), center), []) { PrimaryEffects = state with { HideScene = true } };
            renderer.Render(counter, 1280, 800, frame);
            Assert.True(counter.Count > 0, $"No weapon triangles for selector {selector}.");
            renderer.Render(counter, 1280, 800, frame);
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 8; repeat++)
            {
                renderer.Render(counter, 1280, 800, frame);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.Equal(0, allocated);
        }
        Assert.False(Ff7BattlePrimaryEffects.ScheduleResourceProjectile(new(), 127, 0, 0x10, context).HasCallbacks);

        Ff7BattlePrimaryState coins = Ff7BattlePrimaryEffects.ScheduleResourceProjectile(new(), null, 0, 0x30, context);
        for (int tick = 0; tick < 10; tick++)
        {
            coins = Ff7BattlePrimaryEffects.Advance(coins, context);
        }
        Ff7BattleProjectileBlend blend = new(coins.Draws, 0.5f);
        coins = Ff7BattlePrimaryEffects.Advance(coins, context);
        Assert.Equal(22, coins.Draws.Count);
        Ff7BattleRenderFrame volley = new(new(new(1000, -420, -1800), new(1000, -420, 820)), []) { PrimaryEffects = coins with { HideScene = true }, ProjectileBlend = blend };
        renderer.Render(counter, 1280, 800, volley);
        Assert.True(counter.Count > 0);
        renderer.Render(counter, 1280, 800, volley);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int repeat = 0; repeat < 32; repeat++)
        {
            renderer.Render(counter, 1280, 800, volley);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private sealed class Counter : ITriangleRenderer
    {
        public int Count { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Count = 0;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Count++;
        }

        public void End()
        {
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CoinAndWeaponProjectilesDrawInstalledModelsAndContinueAfterRestore(bool coin)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        SceneFormation formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(300)!;
        Ff7BattleRenderer renderer = new(archive, formation.LocationId, magic);
        Ff7BattlePrimaryContext context = Context(() => 0);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleResourceProjectile(new(), coin ? null : (byte)0, 0, 0x10, context);
        for (int tick = 0; tick < 2; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
        }

        Ff7BattlePrimaryResourceProjectileDraw sample = state.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>().First();
        Vector3 position = sample.Position.Position;
        SceneCameraPlacement camera = new(position + new Vector3(150, -100, -500), position);
        Ff7BattleRenderFrame frame = new(camera, []);
        renderer.Render(gpu, 320, 240, frame);
        var background = GpuTestDevice.Read(gpu.Target);
        renderer.Render(gpu, 320, 240, frame with { PrimaryEffects = state });
        var projectile = GpuTestDevice.Read(gpu.Target);
        Assert.True(background.Zip(projectile).Count(pair => pair.First != pair.Second) > 20);

        Ff7BattlePrimaryState restored = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.Serialize(state))!;
        state = Ff7BattlePrimaryEffects.Advance(state, context);
        restored = Ff7BattlePrimaryEffects.Advance(restored, context);
        Assert.Equal(state.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>(), restored.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>());
        Assert.NotEqual(sample.Position, state.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>().First().Position);
    }
}
