using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff9BattleRenderingTests
{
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
        BattleCommandTiming timing = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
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
        ulong random = progress.Random.State;
        int frames = 0;
        while (renderer.AdvanceOpening(battle))
        {
            Assert.True(++frames < 4096);
        }
        Assert.True(frames > 0);
        Assert.False(renderer.Opening);
        Assert.Equal(0, battle.Frame);
        Assert.Empty(battle.Actions);
        Assert.Equal(random, progress.Random.State);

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
        Assert.Equal(1, battle.Frame);
    }

    private sealed class Sink : ITriangleRenderer
    {
        public readonly HashSet<PixelImage> Textures = new(ReferenceEqualityComparer.Instance);
        public bool Completed { get; private set; }
        public int Count { get; private set; }
        public double Checksum { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Assert.Equal(0f, clearDepth);
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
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
