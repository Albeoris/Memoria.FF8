using System.Numerics;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff9BattleStatusRenderingTests
{
    [Fact]
    public void InstalledTranceChangesGeometryDuringBothEffects()
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_TRANCE_MODELS");
        using Ff9BattleRenderer renderer = new(resources, () => new Sink());
        GameProgress progress = Leader(resources);
        PartyMember leader = progress.Party.Members[0];
        leader.Trance = 254;
        leader.Hp = leader.MaxHp = 400;
        byte[] globals = new byte[2048];
        globals[16] = 1;
        Ff9Battle battle = new(resources.LoadBattle(21), progress, resources.Party, globals, seed: 1);
        BattleUnit actor = battle.Units[0];
        int ordinary = resources.Catalog.BattleModels.PlayerModel(leader.SerialId);
        int transformed = resources.Catalog.BattleModels.PlayerModel(leader.SerialId, true);
        Assert.NotEqual(ordinary, transformed);
        Sink sink = new();
        byte[][] original = Textures(ordinary);
        byte[][] changed = Textures(transformed);
        int transitions = 0;
        int completed = 0;
        for (int tick = 0; tick < 1400 && completed < 2; tick++)
        {
            battle.Tick(battle.AutoPlayInput());
            if (battle.CurrentTiming is not { Kind: BattleActionKind.Trance } timing)
            {
                continue;
            }

            int elapsed = tick - timing.Start;
            if (elapsed == 0)
            {
                transitions++;
                Assert.Equal(transitions == 1, (actor.Status & (1 << 14)) != 0);
            }
            // The installed module reports one-based frame indices for both transitions.
            Assert.Equal(transitions == 1 ? elapsed >= 74 : elapsed < 74, actor.TranceModel);
            if (elapsed is 73 or 74 or 80 or 95 || tick == timing.End - 1)
            {
                renderer.Draw(sink, battle, 320, 220);
                if (tick != timing.End - 1)
                {
                    if (elapsed is 73 or 74)
                    {
                        Assert.True(sink.EffectTriangles > 0, $"Expected visible trance effect triangles at transition {transitions}, tick {elapsed}.");
                    }
                    else
                    {
                        Assert.NotEmpty(sink.Textures);
                    }
                    continue;
                }

                Assert.NotEmpty(sink.Textures);
                Assert.Equal(actor.TranceModel, Shown(changed));
                Assert.Equal(!actor.TranceModel, Shown(original));
                completed++;
            }
        }
        Assert.Equal(2, completed);

        byte[][] Textures(int model) => resources.ReadModel(model).Pose().Select(part => part.Texture!).Distinct().Select(texture => texture.DecodeRgba32()).ToArray();

        bool Shown(byte[][] bank) => sink.Textures.Any(image => bank.Any(texture => MemoryMarshal.AsBytes(image.Pixels.AsSpan()).SequenceEqual(texture)));
    }

    [Fact]
    public void InstalledBattleColorsRespectStatusPriorityAndShieldPhases()
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_STATUS_COLORS");
        using Ff9BattleRenderer renderer = new(resources);
        BattleStatusLighting palette = resources.Catalog.BattleModels.StatusLighting;
        Vector3 light = resources.ReadBattleEnvironment(305).Light;
        Sink sink = new();
        const int protections = (1 << 22) | (1 << 23);
        Ff9Battle guarded = Create(protections);
        AssertTint(guarded, 0, light);
        AssertTint(guarded, 8, Vector3.Min(light + Vector3.Max(light + palette.Protect, Vector3.Zero), new Vector3(255)));
        AssertTint(guarded, 24, light);
        AssertTint(guarded, 32, Vector3.Min(light + Vector3.Max(light + palette.Shell, Vector3.Zero), new Vector3(255)));

        foreach ((uint mask, Vector3 offset) in palette.Overrides)
        {
            AssertTint(Create((int)mask | protections), 8, Vector3.Clamp(light + offset, Vector3.Zero, new Vector3(255)));
        }

        Ff9Battle Create(int status)
        {
            GameProgress progress = Leader(resources);
            progress.Party.Members[0].Status = status;
            return new Ff9Battle(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed: 26);
        }

        void AssertTint(Ff9Battle battle, int tick, Vector3 expected)
        {
            while (battle.Frame <= tick)
            {
                battle.Tick();
            }
            renderer.Draw(sink, battle, 320, 220);
            Vector3 tint = expected / 255;
            Assert.Contains(sink.Lights, actual => Vector3.Distance(tint, actual) < 0.0001f);
        }
    }

    [Fact]
    public void InstalledArenaOverlaysKeepShaderCoverageAndInterpolation()
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_ARENA_MATERIALS");
        using Ff9BattleRenderer renderer = new(resources);
        Sink sink = new();
        Sample(12);
        Assert.Contains(sink.Layers, layer => layer.Material is { Blend: TriangleBlend.Alpha, MinimumAlpha: 0, AlphaMultiplier: 110f / 255 } && layer.Vertex.ReciprocalW == 1);
        Sample(56);
        Assert.Contains(sink.Layers, layer => layer.Material is { Blend: TriangleBlend.Screen, ActorOpacityReplacesAlpha: true, DepthWrite: false } && layer.Vertex.Color.X == 0.5f && layer.Vertex.ReciprocalW != 1);
        Sample(73);
        Assert.Contains(sink.Layers, layer => layer.Material is { Blend: TriangleBlend.Screen, MinimumAlpha: 0, ActorOpacityReplacesAlpha: true } && layer.Vertex.ReciprocalW == 1);
        Sample(937);
        Assert.Contains(sink.Layers, layer => layer.Material is { Blend: TriangleBlend.AlphaAdd, ActorOpacityReplacesAlpha: true });
        Assert.Contains(sink.Layers, layer => layer.Material is { Blend: TriangleBlend.Replace, ActorOpacityReplacesAlpha: true });

        void Sample(int id)
        {
            Ff9Battle battle = new(resources.LoadBattle(id), Leader(resources), resources.Party, new byte[2048], seed: 26);
            renderer.Draw(sink, battle, 640, 440);
        }
    }

    [Fact]
    public void InstalledArenaSamplersRespectSkyEdgesAndScrollingGround()
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_ARENA_MATERIALS");
        using Ff9BattleRenderer renderer = new(resources);
        Sink sink = new();
        Check(938, ["image9", "image10"], TriangleSampler.LinearClamp);
        Check(300, ["image4"], TriangleSampler.LinearWrap);
        Check(367, ["image5"], TriangleSampler.LinearWrap);

        void Check(int id, string[] names, TriangleSampler sampler)
        {
            Ff9Battle battle = new(resources.LoadBattle(id), Leader(resources), resources.Party, new byte[2048], seed: 26);
            renderer.Draw(sink, battle, 640, 440);
            var pages = resources.ReadBattleBackground(id).Pose().Select(part => part.Texture).OfType<UnityTexture2D>()
                .Where(texture => names.Contains(texture.Name)).Select(texture => (Source: texture, Pixels: texture.DecodeRgba32())).ToArray();
            Assert.Equal(names.Length, pages.Length);
            foreach (var page in pages)
            {
                TriangleMaterial[] visible = sink.Layers.Select(layer => layer.Material)
                    .Where(material => material.Texture != null && MemoryMarshal.AsBytes(material.Texture.Pixels.AsSpan()).SequenceEqual(page.Pixels)).ToArray();
                Assert.NotEmpty(visible);
                Assert.All(visible, material => Assert.Equal(sampler, material.Sampler));
                CheckMipmaps(page.Source, visible[0].Texture!);
            }
        }
    }

    private static void CheckMipmaps(UnityTexture2D source, PixelImage image)
    {
        IReadOnlyList<PixelImage> levels = TextureMipmaps.Get(image);
        Assert.Equal(source.MipCount - 1, levels.Count);
        for (int i = 0; i < levels.Count; i++)
        {
            Assert.Equal(source.DecodeRgba32(i + 1), MemoryMarshal.AsBytes(levels[i].Pixels.AsSpan()).ToArray());
        }
    }

    [Fact]
    public void InstalledPetrificationUsesTheDetailTextureOnlyOnTheAffectedUnit()
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_STATUS_COLORS");
        using Ff9BattleRenderer renderer = new(resources);
        GameProgress progress = Leader(resources);
        progress.Party.Slots[1] = 1;
        progress.Party.Members[0].Status = 1;
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed: 26);
        battle.Tick();
        Sink sink = new();
        renderer.Draw(sink, battle, 640, 440);
        TriangleDetail stone = Assert.Single(sink.Details);
        Assert.True(stone.Luminance);
        Assert.Equal(0.5f, stone.Strength);
        Assert.Equal(TriangleSampler.BilinearWrap, stone.Sampler);
        UnityTexture2D source = resources.ReadBattleDetail();
        Assert.Equal(source.DecodeRgba32(), MemoryMarshal.AsBytes(stone.Texture.Pixels.AsSpan()).ToArray());
        CheckMipmaps(source, stone.Texture);
        Assert.True(sink.BodyArea > sink.StoneArea && sink.StoneArea > 0);
    }

    [Fact]
    public void InstalledStatusGeometryKeepsTheTargetAndGroundShadow()
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_STATUS_GEOMETRY");
        using Ff9BattleRenderer renderer = new(resources);
        Sink sink = new();
        Ff9Battle plain = Create(0);
        Ff9Battle small = Create(1 << 28);
        Ff9Battle invisible = Create(1 << 26);
        Ff9Battle floating = Create(1 << 21);
        Ff9Battle frozen = Create(1 << 25);

        var normal = Sample(plain, 0);
        Assert.True(normal.Body > 0 && normal.Shadow > 0);
        var mini = Sample(small, 0);
        Assert.InRange(mini.Body / normal.Body, 0.1f, 0.45f);
        Assert.InRange(mini.Shadow / normal.Shadow, 0.1f, 0.4f);
        var vanish = Sample(invisible, 0);
        Assert.Equal(normal.Center, vanish.Center);
        Assert.Equal(normal.Shadow, vanish.Shadow);
        Assert.True(vanish.Body < mini.Body);
        Assert.True(invisible.Units[0].Targetable);

        var hover = Sample(floating, 0);
        Assert.True(hover.Center.Y < normal.Center.Y);
        Assert.Equal(normal.Shadow, hover.Shadow, 2);
        Assert.True(Sample(floating, 4).Center.Y < Sample(floating, 12).Center.Y);
        Assert.Equal(Sample(frozen, 0).Body, Sample(frozen, 8).Body);
        Assert.NotEqual(normal.Body, Sample(plain, 8).Body);

        Ff9Battle Create(int status)
        {
            GameProgress progress = Leader(resources);
            progress.Party.Members[0].Status = status;
            return new Ff9Battle(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed: 26);
        }

        (Vector2 Center, float Body, float Shadow) Sample(Ff9Battle battle, int frame)
        {
            while (battle.Frame <= frame)
            {
                battle.Tick();
            }
            foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
            {
                ((IBattleEventHost)battle).WriteMember(enemy.Slot, 53, 1);
            }
            renderer.Draw(sink, battle, 640, 440);
            return (renderer.ActorCenter(0), sink.BodyArea, sink.ShadowArea);
        }
    }

    [Theory]
    [InlineData(26, BattleStartType.Normal, true, 46, 20)]
    [InlineData(0, BattleStartType.Preemptive, true, 68, 20)]
    [InlineData(1, BattleStartType.Normal, false, 20, 44)]
    [InlineData(7, BattleStartType.BackAttack, false, 30, 44)]
    public void InstalledFirstTurnFacesTheOpponentAndAppliesRearDamage(int seed, BattleStartType start, bool playerStarts, int damage, int reply)
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_BATTLE_FACING");
        GameProgress progress = Leader(resources);
        PartyMember leader = progress.Party.Members[0];
        leader.Hp = leader.MaxHp = 900;
        leader.Row = start == BattleStartType.BackAttack ? 0 : 1;
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed);
        Assert.Equal(start, battle.StartType);
        BattleUnit player = battle.Units[0];
        BattleUnit enemy = battle.Units.Single(unit => unit.Slot == 4);
        Assert.Equal(1, player.Row);
        Assert.Equal(start == BattleStartType.BackAttack ? 0 : 180, player.Heading);
        Assert.Equal(start == BattleStartType.Preemptive ? 180 : 0, enemy.Heading);
        // Pattern, initial advantage and the two enemies' gauges. Ordinary entry also rolls the player's gauge.
        GameplayRandom stream = new() { State = (uint)seed };
        int rolls = start switch
        {
            BattleStartType.BackAttack => 4,
            BattleStartType.Preemptive => 5,
            _ => 6
        };
        for (int i = 0; i < rolls; i++)
        {
            stream.Word();
        }
        Assert.Equal(stream.State, progress.Random.State);

        // Equalize HP, gauge order and damage variation so only the initial facing differs within each pair.
        progress.Random.State = 49;
        IBattleEventHost script = battle;
        int first = playerStarts ? player.Slot : enemy.Slot;
        foreach (BattleUnit unit in battle.Units)
        {
            script.WriteMember(unit.Slot, 35, 900);
            script.WriteMember(unit.Slot, 36, 900);
            script.WriteMember(unit.Slot, 40, unit.Slot == first ? 65535 : 0);
        }

        StepUntil(1);
        Assert.Equal(first, battle.Actions[0].Slot);
        Assert.Equal(damage, battle.Actions[0].Damage);
        BattleUnit responder = playerStarts ? enemy : player;
        script.WriteMember(responder.Slot, 40, 65535);
        StepUntil(2);
        Assert.Equal(responder.Slot, battle.Actions[1].Slot);
        Assert.Equal(reply, battle.Actions[1].Damage);
        Assert.Equal(180, player.Heading);
        Assert.Equal(0, enemy.Heading);
        if (start == BattleStartType.Preemptive)
        {
            Assert.Equal(180, battle.Units.Single(unit => unit.Slot == 5).Heading);
        }

        void StepUntil(int count)
        {
            while (battle.Frame < 300 && battle.Actions.Count < count)
            {
                battle.Tick(battle.AutoPlayInput());
            }
            Assert.Equal(count, battle.Actions.Count);
        }
    }

    [Fact]
    public void InstalledCountdownProjectsBothTimersAndClearsAtExpiration()
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_BATTLE_COUNTDOWN");
        using Ff9BattleRenderer renderer = new(resources);
        Sink sink = new();
        GameProgress progress = Leader(resources);
        progress.Party.Slots = [0, 1, 2, -1];
        progress.Party.Members[0].Status = 1 << 27;
        progress.Party.Members[1].Status = 1 << 31;
        progress.Party.Members[0].Spirit = 59;
        progress.Party.Members[1].Spirit = 59;
        Ff9Battle battle = new(resources.LoadBattle(37), progress, resources.Party, new byte[2048], seed: 1);
        HashSet<int> observed = [];
        int previous = 10;
        for (int tick = 0; tick < 40; tick++)
        {
            foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
            {
                ((IBattleEventHost)battle).WriteMember(enemy.Slot, 40, 0);
            }
            battle.Tick();
            renderer.Draw(sink, battle, 640, 440);
            if (!battle.Units[0].Alive)
            {
                Assert.Empty(renderer.Countdowns);
                Assert.Equal(1u, battle.Units[1].Status & 1);
                break;
            }
            Assert.Equal(2, renderer.Countdowns.Count);
            BattleCountdown doom = renderer.Countdowns.Single(marker => marker.Slot == 0);
            BattleCountdown petrify = renderer.Countdowns.Single(marker => marker.Slot == 1);
            Assert.NotEqual(doom.Position, petrify.Position);
            Assert.True(doom.Position.Y < renderer.ActorCenter(0).Y);
            Assert.Equal(doom.Value, petrify.Value);
            Assert.InRange(doom.Value, 1, previous);
            Assert.Equal(byte.MaxValue, doom.Brightness);
            Assert.InRange(petrify.Brightness, 32, 192);
            previous = doom.Value;
            observed.Add(doom.Value);
        }
        Assert.False(battle.Units[0].Alive);
        Assert.Equal(10, observed.Count);
    }

    private static Ff9Resources Open(string selection)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable(selection) == "1", "Select the installed FFIX status check.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        return new Ff9Resources(path);
    }

    private static GameProgress Leader(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        return progress;
    }

    private sealed class Sink : ITriangleRenderer, IFramebufferCaptureRenderer, IDisposable
    {
        private int size;
        public HashSet<PixelImage> Textures { get; } = new(ReferenceEqualityComparer.Instance);
        public HashSet<Vector3> Lights { get; } = [];
        public int EffectTriangles { get; private set; }
        public float BodyArea { get; private set; }
        public float ShadowArea { get; private set; }
        public float StoneArea { get; private set; }
        public HashSet<TriangleDetail> Details { get; } = [];
        public List<(TriangleMaterial Material, TriangleVertex Vertex)> Layers { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            size = width * height;
            Textures.Clear();
            Lights.Clear();
            EffectTriangles = 0;
            BodyArea = 0;
            ShadowArea = 0;
            StoneArea = 0;
            Details.Clear();
            Layers.Clear();
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (material.Texture != null && !material.SignedAdd && (Layers.Count == 0 || Layers[^1].Material != material))
            {
                Layers.Add((material, a));
            }
            if (material is { Texture: not null, DepthWrite: false, Blend: TriangleBlend.Subtract, Sampler: TriangleSampler.LinearClamp })
            {
                Assert.Equal(TriangleDepthComparison.Always, material.DepthComparison);
                Assert.Equal(0, BodyArea);
                ShadowArea += Area(a, b, c);
            }
            else if (material.Sampler is TriangleSampler.PointClamp or TriangleSampler.LinearClamp && a.ReciprocalW == 1 && a.Depth == b.Depth && b.Depth == c.Depth && !material.SignedAdd)
            {
                EffectTriangles++;
            }
            else if (material is { Texture: { } texture, DepthWrite: true, Blend: TriangleBlend.Replace, SignedAdd: true })
            {
                Assert.Equal(1, a.ReciprocalW);
                BodyArea += Area(a, b, c);
                if (material.Detail is { } detail)
                {
                    Details.Add(detail);
                    StoneArea += Area(a, b, c);
                }
                Textures.Add(texture);
                Lights.Add(new Vector3(a.Color.X, a.Color.Y, a.Color.Z));
            }
        }

        private static float Area(TriangleVertex a, TriangleVertex b, TriangleVertex c)
        {
            Vector2 ab = b.Position - a.Position;
            Vector2 ac = c.Position - a.Position;
            return Math.Abs(ab.X * ac.Y - ab.Y * ac.X) * 0.5f;
        }

        public bool TryCaptureArgb(out uint[] pixels)
        {
            pixels = new uint[size];
            return true;
        }

        public void End()
        {
        }

        public void Dispose()
        {
        }
    }
}
