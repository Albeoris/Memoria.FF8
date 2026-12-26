using System.Numerics;
using Memoria.FF8.Rendering;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff9BattleKnockoutRenderingTests
{
    [Fact]
    public void EnemyCharacterWeaponTablesResolveAgainstInstalledSkeletons()
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_ENEMY_WEAPONS");
        BattleModelCatalog models = resources.Catalog.BattleModels;
        Assert.Equal(12, models.EnemyWeapons.Count);
        foreach ((string name, BattleWeaponMount mount) in models.EnemyWeapons)
        {
            int geometry = resources.Catalog.Geometry.LogicalId(name);
            Assert.Equal(mount, models.EnemyWeapon(geometry));
            var model = resources.ReadModel(resources.Catalog.Geometry.Resolve(geometry));
            Assert.True(model.FindNode($"bone{mount.Bone:D3}") >= 0);
            string weapon = Assert.IsType<string>(resources.Party.Weapons[mount.Weapon].Model);
            Assert.NotEmpty(resources.ReadWeapon(weapon).Pose());
            if (mount.HiddenMeshes != 0)
            {
                Assert.Equal(32, mount.HiddenMeshes);
                Assert.True(model.FindNode("mesh5") >= 0);
            }
        }
    }

    [Fact]
    public void AbsentCollapseClipKeepsTheLastHitPoseAndDuration()
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_DEFEAT_468");
        using Ff9BattleRenderer renderer = new(resources);
        GameProgress progress = new() { LastBattle = 468 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 2, 1, 3];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 3000;
            member.Level = 40;
        }
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(468), progress, resources.Party, globals, 1);
        IBattleEventHost script = battle;
        BattleUnit mirror = battle.Units.Single(unit => unit.Slot == 4);
        Assert.False(resources.HasAnimation(mirror.Monster!.MotionIds[4]));
        for (int tick = 0; tick < 800 && mirror.Knockout?.FadeRate == null; tick++)
        {
            if (tick > 15 && mirror.Active && !mirror.Hidden && mirror.Targetable && mirror.Hp > 1)
            {
                script.WriteMember(4, 36, 1);
                script.WriteMember(7, 52, 0);
            }
            battle.Tick(battle.AutoPlayInput());
        }
        Assert.Equal(new BattleKnockoutPose(3, 14, 32), mirror.Knockout);
        Assert.Equal(16, battle.Frame - mirror.LastImpact!.Value.Frame);
        Sink sink = new();
        renderer.Draw(sink, battle, 640, 440);
        Assert.True(sink.BodyTriangles > 0);
        progress.Ticks = battle.Frame;
        Ff9Battle.Snapshot saved = battle.Capture(false);
        Ff9Battle copy = Ff9Battle.Restore(resources, progress, (byte[])globals.Clone(), saved, true);
        copy.Tick();
        Assert.Equal(new BattleKnockoutPose(3, 14, 30), copy.Units.Single(unit => unit.Slot == 4).Knockout);
        renderer.Draw(sink, copy, 640, 440);
        saved.Visuals.Falls[4] = saved.Visuals.Falls[4]! with { StoppedMotion = 4 };
        saved.Units[4] = saved.Units[4] with { Knockout = new BattleKnockoutPose(4, 14, 32) };
        Ff9Battle legacy = Ff9Battle.Restore(resources, progress, globals, saved, true);
        Assert.Equal(mirror.Knockout, legacy.Units.Single(unit => unit.Slot == 4).Knockout);
        renderer.Draw(sink, legacy, 640, 440);
        legacy.Tick();
        Assert.Equal(new BattleKnockoutPose(3, 14, 30), legacy.Units.Single(unit => unit.Slot == 4).Knockout);
    }

    [Theory]
    [InlineData(305, 3, 25, 0, 130)]
    [InlineData(226, 2, 15, 25, 825)]
    public void InstalledKnockoutHoldsTheLastPoseAndFadesBeforeVictory(int id, int motion, int hitLength, int fallLength, int sound)
    {
        using Ff9Resources resources = Open($"MEMORIA_FF9_TEST_DEFEAT_{id}");
        using Ff9BattleRenderer renderer = new(resources);
        Ff9Battle battle = CreateBattle(resources, new GameProgress(), id);
        IBattleEventHost script = battle;
        foreach (BattleUnit unit in battle.Units)
        {
            script.WriteMember(unit.Slot, unit.IsPlayer ? 40 : 36, unit.IsPlayer ? 65535 : 1);
        }

        BattleUnit last = battle.Units.Single(unit => unit.Slot == 5);
        List<(int Frame, int Sound)> cues = [];
        battle.Sound += cue => cues.Add((battle.Frame, cue.Id));
        Sink sink = new();
        float light = 0;
        float shadow = 0;
        int triangles = 0;
        int impact = -1;
        for (int tick = 0; tick < 180 && !battle.Finished; tick++)
        {
            battle.Tick(new FieldInput(battle.AutoPlayInput().Buttons));
            if (last.Alive)
            {
                continue;
            }

            impact = last.LastImpact!.Value.Frame;
            int elapsed = tick - impact;
            int fade = elapsed - hitLength - fallLength;
            if (elapsed < hitLength)
            {
                Assert.Equal(new BattleKnockoutPose(motion, elapsed), last.Knockout);
            }
            else if (fade < 0)
            {
                Assert.Equal(new BattleKnockoutPose(4, elapsed - hitLength), last.Knockout);
            }
            else
            {
                Assert.Equal(new BattleKnockoutPose(4, (fallLength == 0 ? hitLength : fallLength) - 1, 32 - fade * 2), last.Knockout);
            }
            if (fade < 16)
            {
                Assert.False(battle.Rewards.Paid);
                Assert.Equal(0, battle.Result);
            }
            if (fade is 0 or 8 or 15 or 16)
            {
                renderer.Draw(sink, battle, 640, 440);
                if (fade == 0)
                {
                    triangles = sink.BodyTriangles;
                    light = sink.BodyLight;
                    shadow = sink.ShadowLight;
                    Assert.True(triangles > 0 && light > 0 && shadow > 0);
                }
                Assert.Equal(fade == 16 ? 0 : triangles, sink.BodyTriangles);
                Assert.Equal(light * (16 - fade) / 16, sink.BodyLight, 5);
                Assert.Equal(shadow * (16 - fade) / 16, sink.ShadowLight, 5);
            }
        }

        Assert.True(impact > 0);
        int start = impact + hitLength + fallLength;
        Assert.Contains((fallLength == 0 ? impact : impact + hitLength, sound), cues);
        Assert.Contains((start, 121), cues);
        Assert.Contains((start, 120), cues);
        Assert.Equal(start + 17, battle.Frame);
        Assert.Equal(1, battle.Result);
        Assert.True(battle.Rewards.Paid);

        int delay = renderer.ResultDelay(battle);
        Assert.True(delay > 32);
        renderer.Draw(sink, battle, 640, 440, 0);
        Vector2 startPosition = renderer.ActorCenter(0);
        renderer.Draw(sink, battle, 640, 440, delay - 32);
        Assert.NotEqual(startPosition, renderer.ActorCenter(0));
        Assert.Equal(0, sink.Wipe);
        renderer.Draw(sink, battle, 640, 440, delay - 16);
        Assert.Equal(0.5f, sink.Wipe);
        renderer.Draw(sink, battle, 640, 440, delay);
        Assert.Equal(1, sink.Wipe);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1500)]
    public void InstalledPlayerKnockoutAndRecoveryFollowTheStandingPose(bool weak, int restoredHp)
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_DEFEAT_305");
        Ff9Battle battle = CreateBattle(resources, new GameProgress(), 305);
        IBattleEventHost script = battle;
        BattleUnit actor = battle.Units.Single(unit => unit.Slot == 0);
        if (weak)
        {
            script.WriteMember(actor.Slot, 36, 1);
        }

        script.WriteMember(actor.Slot, 36, 0);
        if (!weak)
        {
            CheckClip(7);
        }
        CheckClip(8);
        battle.Tick();
        Assert.Equal(new BattleKnockoutPose(4, 0), actor.Knockout);
        script.WriteMember(actor.Slot, 36, restoredHp);
        CheckClip(6);
        if (restoredHp == actor.MaxHp)
        {
            CheckClip(5);
        }
        battle.Tick();
        Assert.Null(actor.Knockout);

        void CheckClip(int motion)
        {
            int animation = resources.Catalog.BattleModels.PlayerMotion(actor.Member!.SerialId, motion);
            int length = resources.ReadAnimation(animation).FrameCount;
            for (int frame = 0; frame < length; frame++)
            {
                battle.Tick();
                Assert.Equal(new BattleKnockoutPose(motion, frame), actor.Knockout);
            }
        }
    }

    [Fact]
    public void InstalledBattleRainUsesArenaCameraAndPreservesCombatRandomness()
    {
        using Ff9Resources resources = Open("MEMORIA_FF9_TEST_BATTLE_RAIN");
        using Ff9BattleRenderer renderer = new(resources);
        GameProgress progress = new();
        Ff9Battle battle = CreateBattle(resources, progress, 71);
        Sink sink = new();
        GameProgress reference = new();
        Ff9Battle headless = CreateBattle(resources, reference, 71);
        renderer.Draw(sink, battle, 640, 440);
        Assert.Empty(sink.Rain);

        progress.RainStrength = 12;
        renderer.Draw(sink, battle, 640, 440);
        Assert.Equal(1, sink.Wipe);
        Assert.Empty(sink.Rain);
        for (int tick = 1; tick <= 32; tick++)
        {
            Assert.True(renderer.AdvanceOpening(battle));
            if (tick is 16 or 32)
            {
                renderer.Draw(sink, battle, 640, 440);
                Assert.Equal(1 - tick / 32f, sink.Wipe);
            }
        }
        Assert.NotEmpty(sink.Rain);
        TriangleVertex[] first = [.. sink.Rain];
        Assert.Equal(130 / (4 * 255f), first.Max(vertex => vertex.Color.Z), 6);
        renderer.Draw(sink, battle, 640, 440);
        Assert.Equal(first, sink.Rain);
        progress.RainStrength = 31;
        renderer.Draw(sink, battle, 640, 440);
        Assert.True(sink.Rain.Count > first.Length);
        TriangleVertex[] full = [.. sink.Rain];
        progress.RainStrength = 255;
        renderer.Draw(sink, battle, 640, 440);
        Assert.Equal(full, sink.Rain);
        while (headless.Frame < battle.Frame)
        {
            headless.Tick();
        }
        Assert.Equal(reference.Random.State, progress.Random.State);

        Assert.True(renderer.AdvanceOpening(battle));
        renderer.Draw(sink, battle, 640, 440);
        Assert.NotEmpty(sink.Rain);
        Assert.NotEqual(full, sink.Rain);
    }

    private static Ff9Resources Open(string selection)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable(selection) == "1", "Select the installed FFIX scene check.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        return new Ff9Resources(path);
    }

    private static Ff9Battle CreateBattle(Ff9Resources resources, GameProgress progress, int id)
    {
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, -1, -1];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 1500;
        }
        return new Ff9Battle(resources.LoadBattle(id), progress, resources.Party, new byte[2048], seed: 26);
    }

    private sealed class Sink : ITriangleRenderer
    {
        public int BodyTriangles { get; private set; }
        public float BodyLight { get; private set; }
        public float ShadowLight { get; private set; }
        public List<TriangleVertex> Rain { get; } = [];
        public float Wipe { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            BodyTriangles = 0;
            BodyLight = 0;
            ShadowLight = 0;
            Rain.Clear();
            Wipe = 0;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (material is { Blend: TriangleBlend.AlphaAdd, DepthComparison: TriangleDepthComparison.GreaterEqual, DepthWrite: true, MinimumAlpha: 0 })
            {
                if (material.Sampler == TriangleSampler.LinearClamp)
                {
                    ShadowLight = Math.Max(ShadowLight, a.Color.X);
                }
                else
                {
                    BodyTriangles++;
                    BodyLight = Math.Max(BodyLight, a.Color.X);
                }
            }
            if (material is { Texture: null, Blend: TriangleBlend.Subtract, DepthComparison: TriangleDepthComparison.Always, DepthWrite: false })
            {
                Wipe = a.Color.X;
            }
            if (material is { Texture: null, Blend: TriangleBlend.Add, DepthComparison: TriangleDepthComparison.Always, DepthWrite: false })
            {
                Rain.Add(a);
                Rain.Add(b);
                Rain.Add(c);
            }
        }

        public void End()
        {
        }
    }
}
