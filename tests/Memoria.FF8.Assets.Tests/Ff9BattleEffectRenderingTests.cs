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
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, globals, seed);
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
            battle.Tick(id == 338 && tick < 225 ? default : battle.AutoPlayInput());
            while (seen < battle.Actions.Count)
            {
                BattleAction action = battle.Actions[seen++];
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

        Assert.True(battle.Finished);
        Assert.Equal(id == 337 ? 5 : 1, battle.Result);
        Assert.Contains(expected, issued);
        Assert.True(visibleFrames > 4);
        Assert.True(integrated);
        Assert.True(motion);
        Assert.True(sequence);
        Assert.Equal(id != 336, camera);
        if (id == 338 && seed == 1)
        {
            Assert.Contains(469, issued);
            Assert.Contains(347, issued);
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
