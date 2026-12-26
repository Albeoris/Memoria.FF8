using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff9BattleEffectRenderingTests
{
    [Theory]
    [InlineData(336, 1, 362)]
    [InlineData(338, 1, 293)]
    [InlineData(338, 2, 159)]
    [InlineData(337, 1, 418)]
    public void InstalledTheatreEffectsAdvanceWithBattleAndReachScene(int id, int seed, int expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_THEATRE_EFFECTS") == "1", "Select the installed FFIX theatre effect checks.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        using Ff9BattleRenderer scene = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = id == 337 ? [0, 2, 7, -1] : [0, 5, 6, 7];
        byte[] globals = new byte[2048];
        BattleResources encounter = resources.LoadBattle(id);
        Ff9Battle battle = new(encounter, progress, resources.Party, globals, seed);
        GameProgress headlessProgress = new();
        PartyState.Initialize(resources.Party, headlessProgress);
        headlessProgress.Party.Slots = [.. progress.Party.Slots];
        byte[] headlessGlobals = new byte[2048];
        Ff9Battle headless = new(encounter, headlessProgress, resources.Party, headlessGlobals, seed);
        BattleCommandTiming? previous = null;
        bool delayed = false;
        Sink sink = new();
        bool camera = false;
        bool motion = false;
        bool integrated = false;
        int seen = 0;
        int visibleFrames = 0;
        int start = -1;
        bool sequence = false;
        HashSet<int> issued = [];
        for (int tick = 0; tick < 1200 && !battle.Finished; tick++)
        {
            // Let both guards take their first turn before selecting party attacks.
            FieldInput input = id == 338 && tick < 225 ? default : battle.AutoPlayInput();
            headless.Tick(input);
            battle.Tick(input);
            if (previous != null && tick < previous.End)
            {
                Assert.Same(previous, battle.CurrentTiming);
            }
            previous = battle.CurrentTiming;
            if (previous != null && tick < previous.Impact)
            {
                Assert.Equal(seen, battle.Actions.Count);
                delayed = true;
            }
            while (seen < battle.Actions.Count)
            {
                BattleAction action = battle.Actions[seen++];
                Assert.Equal(tick, action.Frame);
                Assert.NotNull(previous);
                Assert.InRange(tick, previous.Impact, previous.End - 1);
                if (action.Kind is BattleActionKind.EnemyCommand or BattleActionKind.ScriptSequence &&
                    resources.ReadBattleEffectCue(id, action.Ability) is { } cue)
                {
                    issued.Add(cue.Id);
                    if (cue.Id == expected)
                    {
                        start = action.Frame;
                    }
                }
            }

            ulong random = progress.Random.State;
            int frame = battle.Frame;
            byte script = globals[199];
            ReadOnlyMemory<float> view = effects.Prepare(battle);
            if (!view.IsEmpty)
            {
                Assert.Equal(13, view.Length);
                Assert.True(view.Span[12] > 0);
                camera = true;
            }
            motion |= battle.Units.Any(unit => effects.ActorPose(unit.Slot) is { Motion: > 0 });
            sequence |= battle.Units.Any(unit => effects.ActorPose(unit.Slot) is { AnimationId: not null, MotionFrame: > 0 });
            sink.Clear();
            effects.Draw(sink, battle, 320, 220, Center);
            if (sink.Colored > 0)
            {
                visibleFrames++;
                if (!integrated && start >= 0 && (expected == 362 || !view.IsEmpty))
                {
                    int triangles = sink.Effects;
                    sink.Clear();
                    effects.Draw(sink, battle, 320, 220, Center);
                    Assert.Equal(triangles, sink.Effects);
                    sink.Clear();
                    scene.Draw(sink, battle, 320, 220);
                    Assert.True(sink.Scene > 0 && sink.Effects > 0 && sink.Colored > 0);
                    integrated = true;
                }
            }

            Assert.Equal(random, progress.Random.State);
            Assert.Equal(frame, battle.Frame);
            Assert.Equal(script, globals[199]);
            Assert.Equal(headless.CurrentTiming, battle.CurrentTiming);
            Assert.Equal(headless.Frame, battle.Frame);
            Assert.Equal(headless.Actions.Count, battle.Actions.Count);
            Assert.Equal(headlessProgress.Random.State, progress.Random.State);
            Assert.Equal(headlessGlobals[199], script);
            Assert.Equal(headless.Units.Select(unit => (unit.Hp, unit.Mp, unit.Status, unit.Atb)), battle.Units.Select(unit => (unit.Hp, unit.Mp, unit.Status, unit.Atb)));
            if (id == 337 && start >= 0)
            {
                if (tick - start == 20)
                {
                    Assert.True(effects.ActorPose(4) is { AnimationId: not null, MotionFrame: 20 });
                }
                if (tick - start == 129)
                {
                    Assert.True(effects.ActorPose(0)?.Hidden);
                    Assert.Equal(0, effects.ActorPose(5)?.HiddenMeshes);
                    Assert.Equal(ushort.MaxValue, battle.Units.Single(unit => unit.Slot == 5).HiddenMeshes);
                }
                Assert.Equal(tick >= start + 224, (script & 16) != 0);
            }
        }

        Assert.True(battle.Finished && headless.Finished);
        Assert.True(delayed);
        Assert.Equal(headless.Result, battle.Result);
        Assert.Equal(headless.Actions, battle.Actions);
        Assert.Equal(id == 337 ? 5 : 1, battle.Result);
        Assert.Contains(expected, issued);
        Assert.True(visibleFrames > 4);
        Assert.True(integrated);
        Assert.True(motion);
        Assert.True(sequence);
        Assert.True(camera);
        if (id == 338 && seed == 1)
        {
            Assert.Contains(469, issued);
            Assert.Contains(347, issued);
        }
    }

    [Fact]
    public void InstalledResidentEffectsOverlapBeforeOneImpact()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_484") == "1", "Select the installed FFIX overlapping effect check.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, -1];
        Ff9Battle battle = new(resources.LoadBattle(104), progress, resources.Party, new byte[2048], 1);
        Sink sink = new();
        int overlap = 0;
        int visibleBefore = 0;
        int visibleAfter = 0;
        bool approached = false;
        Vector3? origin = null;
        for (int tick = 0; tick < 100; tick++)
        {
            battle.Tick();
            if (battle.CurrentTiming is not { Slot: 4 } timing)
            {
                continue;
            }

            sink.Clear();
            int projections = 0;
            effects.Draw(sink, battle, 320, 220, slot =>
            {
                Assert.Equal(1, slot);
                projections++;
                return Center(slot);
            });
            overlap = Math.Max(overlap, projections);
            if (effects.ActorPose(4) is { } actor)
            {
                origin ??= actor.Position;
                approached |= Vector3.DistanceSquared(origin.Value, actor.Position) > 1;
            }
            if (sink.Colored == 0)
            {
                continue;
            }
            if (tick < timing.Impact)
            {
                visibleBefore++;
            }
            else
            {
                visibleAfter++;
            }
        }
        Assert.Equal(3, overlap);
        Assert.True(approached);
        Assert.True(visibleBefore > 0 && visibleAfter > 0);
        Assert.Single(battle.Actions);
    }

    [Fact]
    public void InstalledScriptCameraAndGuardFadesAdvanceTogether()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_335") == "1", "Select the installed FFIX guard retreat check.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        using Ff9BattleRenderer renderer = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, -1];
        Ff9Battle battle = new(resources.LoadBattle(335), progress, resources.Party, new byte[2048], 1);
        Sink sink = new();
        int projections = 0;
        Dictionary<int, List<int>> fades = [];
        for (int tick = 0; tick < 1600 && !battle.Finished; tick++)
        {
            // Strike the officer directly so both guards use their scripted retreat.
            FieldInput input = battle.ReadySlot == null ? battle.AutoPlayInput()
                : battle.SelectedTarget == 5 ? new FieldInput(Ff9Session.ConfirmButton) : new FieldInput(0, tick % 2, 0);
            battle.Tick(input);
            ReadOnlyMemory<float> view = effects.Prepare(battle);
            if (!view.IsEmpty && battle.CurrentTiming?.Kind == BattleActionKind.ScriptSequence)
            {
                projections++;
                Assert.True(view.Span[12] > 0);
            }

            foreach (BattleUnit guard in battle.Units.Where(unit => unit.SequenceFade != null))
            {
                if (!fades.TryGetValue(guard.Slot, out List<int>? values))
                {
                    fades.Add(guard.Slot, values = []);
                }
                if (values.LastOrDefault(-1) == 0)
                {
                    continue;
                }

                int level = guard.SequenceFade!.Value;
                values.Add(level);
                Assert.Equal(level == 0, guard.Hidden);
                if (level == 16)
                {
                    sink.Clear();
                    renderer.Draw(sink, battle, 320, 220);
                    Assert.True(sink.Scene > 0);
                }
            }
        }
        Assert.Equal(1, battle.Result);
        Assert.True(projections > 0);
        Assert.Equal([4, 6], fades.Keys.OrderBy(slot => slot));
        foreach (List<int> values in fades.Values)
        {
            Assert.Equal(Enumerable.Range(1, 12).Select(tick => (12 - tick) * 32 / 12), values);
        }
    }

    private static Vector2 Center(int slot)
    {
        return new Vector2(160, 110);
    }

    private sealed class Sink : ITriangleRenderer
    {
        public int Scene { get; private set; }
        public int Effects { get; private set; }
        public int Colored { get; private set; }

        public void Clear()
        {
            Scene = 0;
            Effects = 0;
            Colored = 0;
        }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (material.DepthComparison != TriangleDepthComparison.Always)
            {
                Scene++;
                return;
            }

            Effects++;
            Vector2 point = (a.Position + b.Position + c.Position) / 3;
            Assert.True(float.IsFinite(point.X) && float.IsFinite(point.Y));
            if (point.X is < 0 or >= 320 || point.Y is < 0 or >= 220 || material.Texture is not PixelImage texture)
            {
                return;
            }

            Vector2 uv = (a.Uv + b.Uv + c.Uv) / 3;
            int x = (int)(uv.X * texture.Width) & 255;
            int y = (int)(uv.Y * texture.Height) & 255;
            Rgba32 texel = texture.Pixels[y * texture.Width + x];
            if (texel.A != 0 && (texel.R | texel.G | texel.B) != 0 && a.Color.X + a.Color.Y + a.Color.Z > 0)
            {
                Colored++;
            }
        }

        public void End()
        {
        }
    }
}
