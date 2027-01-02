using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.FF9.Runtime.Tests;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff9BattleRenderingTests
{
    [Fact]
    public void ScriptScaleControlsQuantizedShadowRadiiIndependentlyOfAnimatedScale()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new() { LastBattle = 305 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, globals, 1);
        BattleUnit actor = battle.Units[0];
        IBattleEventHost script = battle;
        BattleShadow plate = new(239, 199, 0, 0, 0, 0);
        Assert.Equal(new Vector2(238, 192), Ff9BattleRenderer.ShadowRadii(plate, actor.ShadowScale));
        script.WriteMember(actor.Slot, 55, 6144);
        Assert.Equal(6144, actor.Scale);
        Assert.Equal(new Vector2(350, 288), Ff9BattleRenderer.ShadowRadii(plate, actor.ShadowScale));
        actor.Scale = 3072;
        Ff9Battle restored = Ff9Battle.Restore(resources, progress, globals, battle.Capture(false), true);
        Assert.Equal(3072, restored.Units[0].Scale);
        Assert.Equal(6144, restored.Units[0].ShadowScale);
        script.WriteMember(actor.Slot, 56, 0);
        Assert.Equal(4096, actor.ShadowScale);
        actor.Status |= (uint)BattleCondition.Mini;
        Assert.Equal(2048, actor.Scale);
        Assert.Equal(new Vector2(112, 96), Ff9BattleRenderer.ShadowRadii(plate, actor.ShadowScale));
        Ff9Battle.Snapshot old = battle.Capture(false);
        old.Units[0] = old.Units[0] with { Pose = old.Units[0].Pose with { Scale = 4096, ShadowScale = null } };
        Ff9Battle legacy = Ff9Battle.Restore(resources, progress, globals, old, true);
        Assert.Equal(2048, legacy.Units[0].Scale);
        Assert.Equal(2048, legacy.Units[0].ShadowScale);
        legacy.Units[0].Status &= ~(uint)BattleCondition.Mini;
        Assert.Equal(4096, legacy.Units[0].ShadowScale);
        Assert.Equal(4096, legacy.Units[0].Scale);
    }

    [Fact]
    public void InterruptedBattleKeepsTheArenaAndEnemiesThroughTheClosingTicks()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleRenderer renderer = new(resources);
        GameProgress progress = new() { LastBattle = 305 };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        byte[] globals = new byte[2048];
        Ff9Battle source = new(resources.LoadBattle(305), progress, resources.Party, globals, 1);
        Ff9Battle.Snapshot saved = source.Capture(false) with { Phase = 1, PendingResult = 5 };
        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, true);
        for (int tick = 0; tick < 30 && !battle.Finished; tick++)
        {
            battle.Tick();
        }
        Assert.True(battle.Finished);
        Assert.Equal(5, battle.Result);
        Assert.Equal(32, renderer.ResultDelay(battle));
        Sink interrupted = new();
        renderer.Draw(interrupted, battle, 640, 440, 31);
        Assert.Equal(0, interrupted.WipeTriangles);
        foreach (BattleUnit unit in battle.Units.Where(unit => !unit.IsPlayer))
        {
            unit.Active = false;
        }
        Sink empty = new();
        renderer.Draw(empty, battle, 640, 440, 31);
        Assert.True(interrupted.Count > empty.Count);
    }

    [Fact]
    public void ArenaMotionUsesTheInstalledOscillatorAndThePoseClockSeparately()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        ArenaProfiles profiles = resources.Catalog.BattleModels.Arena;
        const float turn = MathF.Tau / 4096;
        Matrix4x4 first = Sample(68, 0);
        Matrix4x4 second = Sample(110, 0);
        Assert.Equal(MathF.Sin(618 * turn), first.M12, 5);
        Assert.Equal(MathF.Sin(55 * turn), second.M12, 5);
        Assert.Equal(340, Sample(112, 0).M42);
        Assert.Equal(1438, Sample(112, 1).M42);
        Assert.Equal(778, Sample(112, 2).M42);
        Assert.Equal(MathF.Sin(24 * 30 * turn), Sample(171, 0).M12, 5);

        Matrix4x4 Sample(int arena, int index) => Ff9BattleRenderer.ObjectTransform(profiles.Animation(arena, index), 30);
    }

    [Theory]
    [InlineData(316)]
    [InlineData(317)]
    [InlineData(318)]
    [InlineData(865)]
    [InlineData(866)]
    [InlineData(867)]
    [InlineData(892)]
    [InlineData(893)]
    [InlineData(934)]
    public void SeveralTargetsShareOneDrawnModelAndDistinctBones(int id)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleRenderer renderer = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, new byte[2048], 1);
        for (int tick = 0; tick < 600 && renderer.AdvanceOpening(battle); tick++)
        {
        }
        Assert.False(renderer.Opening);
        BattleUnit owner = battle.Units.Single(unit => unit.Slot == 4);
        BattleUnit[] parts = battle.Units.Where(unit => unit.MasterSlot != unit.Slot).ToArray();
        Assert.NotEmpty(parts);
        var rig = battle.Rig;
        var model = rig.Model(owner);
        var idle = rig.Clip(owner, 0);
        var all = model.Transforms(idle, 0.125f);
        Sink together = new();
        renderer.Draw(together, battle, 640, 440);
        HashSet<Vector2> anchors = [];
        foreach (BattleUnit part in parts)
        {
            Assert.Equal(owner.Slot, part.MasterSlot);
            Assert.True(anchors.Add(renderer.ActorCenter(part.Slot)));
            Assert.NotEqual(renderer.ActorCenter(owner.Slot), renderer.ActorCenter(part.Slot));
            int bone = model.FindNode($"bone{part.TargetBone:D3}");
            Assert.True(bone >= 0);
            Assert.Equal(all[bone], model.TransformNode(bone, idle, 0.125f));
            BattleAction action = new(0, BattleActionKind.Attack, 0, part.Mask, 0, 0, 0, false, false);
            Ff9BattleEffectNative native = new(resources, rig, battle, action, default);
            Ff9BattleEffectNative.Actor root = new(rig, owner, 4, battle.Resources.Scene.Patterns[battle.PatternIndex], 0, battle.OpeningFrame);
            Assert.Equal(root.Joint(part.TargetBone), native.Target);
            part.Active = false;
        }
        Sink alone = new();
        renderer.Draw(alone, battle, 640, 440);
        Assert.True(alone.Count > 0);
        Assert.Equal(together.Count, alone.Count);
        Assert.Equal(together.Checksum, alone.Checksum);
    }

    [Fact]
    public void BattleIdleSamplesTheEndpointBeforeTheCounterRestarts()
    {
        const int frames = 31;
        Assert.Equal(0, Ff9BattleEffectRig.SampleTime(0, frames, 1, loop: true));
        Assert.Equal(1f / frames, Ff9BattleEffectRig.SampleTime(1, frames, 1, loop: true));
        Assert.Equal(30f / frames, Ff9BattleEffectRig.SampleTime(30, frames, 1, loop: false));
        Assert.Equal(1, Ff9BattleEffectRig.SampleTime(31, frames, 1, loop: true));
        Assert.Equal(1f / frames, Ff9BattleEffectRig.SampleTime(32, frames, 1, loop: true));
        Assert.Equal(1, Ff9BattleEffectRig.SampleTime(32, frames, 1, loop: false));
        Assert.Equal(0, Ff9BattleEffectRig.SampleTime(100, 1, 0, loop: true));
    }

    [Fact]
    public void InstalledRowCommandMovesBeforeChangingThePhysicalRow()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources on Windows.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer renderer = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], 1, 1);
        Memoria.FF9.Events.IBattleEventHost script = battle;
        foreach (BattleUnit unit in battle.Units)
        {
            script.WriteMember(unit.Slot, 40, unit.IsPlayer ? 65535 : 0);
        }
        for (int tick = 0; tick < 30 && battle.ReadySlot == null; tick++)
        {
            battle.Tick();
        }
        BattleUnit actor = battle.Units[0];
        int row = actor.Row;
        Press(Ff9Session.MenuButton);
        Press(0x80);
        Assert.Equal(7, battle.SelectedCommand);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(1, battle.SelectedMask);
        Press(Ff9Session.ConfirmButton);
        BattleCommandTiming timing = BattleTestInput.WaitForCommand(battle, "The row change did not begin after the ready pose.");
        renderer.Prepare(battle);
        Ff9BattleEffectPose initial = Assert.IsType<Ff9BattleEffectPose>(renderer.ActorPose(0));
        Assert.Equal(9, initial.Motion);
        while (battle.Frame < timing.Impact)
        {
            battle.Tick();
        }
        renderer.Prepare(battle);
        Ff9BattleEffectPose step = Assert.IsType<Ff9BattleEffectPose>(renderer.ActorPose(0));
        Assert.Equal(29 + row, step.Motion);
        Assert.Equal(row, actor.Row);
        Assert.Equal(row == 0 ? 400 : -400, step.Position.Z - initial.Position.Z);
        battle.Tick();
        renderer.Prepare(battle);
        Assert.Equal(32, renderer.ActorPose(0)?.Motion);
        Assert.Equal(row ^ 1, actor.Row);
        Assert.Equal(row, progress.Party.Members[0].Row);

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
    }

    [Theory]
    [InlineData(336)]
    [InlineData(338)]
    public void InstalledFormationUsesOpeningTrackAndAnimatedPartyWithoutAdvancingCommands(int id)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources on Windows.");
        using Ff9Resources resources = new(path);
        using Ff9BattleRenderer renderer = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 5, 6, 7];
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, new byte[2048], 1);
        GameProgress reference = new();
        PartyState.Initialize(resources.Party, reference);
        reference.Party.Slots = [.. progress.Party.Slots];
        Ff9Battle headless = new(battle.Resources, reference, resources.Party, new byte[2048], 1, retainEffectGraphics: false);
        int frames = 0;
        while (renderer.AdvanceOpening(battle))
        {
            Assert.True(++frames < 4096);
        }
        Assert.True(frames > 0);
        Assert.False(renderer.Opening);
        Assert.Equal(3, battle.Frame);
        Assert.Equal(frames, battle.Frame + battle.OpeningFrame);
        Assert.Equal(id == 336 ? 2 : 0, battle.Units.Count(unit => unit.Hidden));
        Assert.False(battle.Entering);
        Assert.Empty(battle.Actions);
        while (headless.Frame < battle.Frame)
        {
            headless.Tick();
        }
        ulong random = reference.Random.State;
        Assert.Equal(random, progress.Random.State);
        Assert.Equal(headless.ActiveMask, battle.ActiveMask);
        Assert.Equal(headless.Units.Select(unit => unit.Atb), battle.Units.Select(unit => unit.Atb));

        Sink first = new();
        renderer.Draw(first, battle, 640, 440);
        Assert.True(first.Completed);
        Assert.True(first.Textures.Count > 10);
        Assert.True(first.Count > 1000);
        Assert.Equal(random, progress.Random.State);
        Sink repeated = new();
        renderer.Draw(repeated, battle, 640, 440);
        Assert.Equal(first.Checksum, repeated.Checksum);
        Assert.True(first.Textures.SetEquals(repeated.Textures));

        battle.Tick();
        Assert.False(renderer.AdvanceOpening(battle));
        Sink next = new();
        renderer.Draw(next, battle, 640, 440);
        Assert.NotEqual(first.Checksum, next.Checksum);
        Assert.True(first.Textures.Overlaps(next.Textures));
        headless.Tick();
        Assert.Equal(headless.Frame, battle.Frame);
        Assert.Equal(reference.Random.State, progress.Random.State);
        Assert.Equal(headless.ReadySlot, battle.ReadySlot);
        Vector2 center = renderer.ActorCenter(0);
        renderer.Unload();
        renderer.Unload();
        Assert.Null(renderer.FigureAnchor(0));
        Assert.Equal(Vector2.Zero, renderer.ActorCenter(0));
        Sink resumed = new();
        renderer.Draw(resumed, battle, 640, 440);
        Assert.Equal(next.Checksum, resumed.Checksum);
        Assert.Equal(center, renderer.ActorCenter(0));
        Assert.Equal(reference.Random.State, progress.Random.State);
    }

    private sealed class Sink : ITriangleRenderer
    {
        public readonly HashSet<PixelImage> Textures = new(ReferenceEqualityComparer.Instance);
        public bool Completed { get; private set; }
        public int WipeTriangles { get; private set; }
        public int Count { get; private set; }
        public double Checksum { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Assert.Equal(0f, clearDepth);
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (material.Texture == null && material.Blend == TriangleBlend.Subtract && material.DepthComparison == TriangleDepthComparison.Always)
            {
                WipeTriangles++;
            }
            if (material.Texture is not { } texture || !material.DepthWrite)
            {
                return;
            }
            Assert.Equal(TriangleDepthComparison.GreaterEqual, material.DepthComparison);
            Vector2 ab = b.Position - a.Position;
            Vector2 ac = c.Position - a.Position;
            Assert.True(ab.X * ac.Y >= ab.Y * ac.X);
            Assert.InRange(a.Depth, 0, 1.001f);
            Assert.True(float.IsFinite(a.Uv.X + a.Uv.Y));
            Textures.Add(texture);
            Count++;
            Checksum += a.Position.X + a.Position.Y + b.Position.X + c.Position.Y;
        }

        public void End()
        {
            Completed = true;
        }
    }
}
