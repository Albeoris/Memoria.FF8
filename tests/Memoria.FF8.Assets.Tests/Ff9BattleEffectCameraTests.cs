using System.Buffers.Binary;
using Memoria.FF8.Rendering;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff9BattleEffectCameraTests
{
    [Fact]
    public void InstalledCameraArgumentsReachTheOpeningScriptAndEnemyShots()
    {
        using Ff9Resources resources = Installed();
        BattleCameraRules rules = resources.BattleCameras;
        Assert.Equal(100, rules.ProjectionOffset(21));
        Assert.Equal(0, rules.ProjectionOffset(305));
        Assert.Equal(240, rules.ScriptArgument(155, 0));
        Assert.Equal(160, rules.ScriptArgument(160, 9));
        Assert.Equal(120, rules.ScriptArgument(163, 9));
        Assert.Equal(120, rules.ScriptArgument(303, 9));
        Assert.Equal(0, rules.ScriptArgument(303, 0));
        Assert.Equal(150, rules.ScriptArgument(155, 2));
        Assert.Equal([4, 73, 83, 163, 299, 302], rules.Enemy.Keys.Order());
        Assert.Equal([200, 200, 140, 150, 200, 150], rules.Enemy.OrderBy(pair => pair.Key).Select(pair => pair.Value));

        var (opening, _, _) = Battle(resources, 21);
        Assert.Equal(2660f, Ff9BattleEffectNative.CaptureCamera(resources, opening)[^1][11]);
        var (scripted, _, _) = Battle(resources, 303);
        Assert.Equal(-1130f, Ff9BattleEffectNative.CaptureActionCamera(scripted, 9, null)[0].Matrix[11]);
        Assert.Equal(4733f, Ff9BattleEffectNative.CaptureActionCamera(scripted, 0, null)[0].Matrix[11]);
        var (enemy, _, _) = Battle(resources, 163);
        BattleCommandTiming timing = new(BattleActionKind.EnemyCommand, 4, 0, 1, 0, 10, 30);
        Assert.Equal(3939f, Ff9BattleEffectNative.CaptureActionCamera(enemy, 0, timing)[0].Matrix[11]);
    }

    [Fact]
    public void RepeatedCapturesDoNotInheritThePreviousCameraOrParticleState()
    {
        using Ff9Resources resources = Installed();
        var (battle, _, _) = Battle(resources, 305);
        IReadOnlyList<Ff9BattleEffectFrame> first = Capture(0);
        _ = Capture(100);
        IReadOnlyList<Ff9BattleEffectFrame> again = Capture(0);
        Assert.Equal(first.Count, again.Count);
        for (int frame = 0; frame < first.Count; frame++)
        {
            Assert.Equal(first[frame].Camera, again[frame].Camera);
            Assert.True(first[frame].Packets.AsSpan().SequenceEqual(again[frame].Packets), $"Packet stream changed at frame {frame}.");
        }

        IReadOnlyList<Ff9BattleEffectFrame> Capture(int id)
        {
            BattleAction action = new(0, BattleActionKind.Spell, 0, 16, 0, 0, 0, false, false);
            Ff9BattleEffectNative native = new(resources, battle.Rig, battle, action, new BattleEffectCue(id));
            return native.Capture(null, 0);
        }
    }

    [Theory]
    [InlineData(305)]
    [InlineData(336)]
    public void OverlayLeavesAndReturnsToTheSelectedScene(int id)
    {
        using Ff9Resources resources = Installed();
        var (battle, _, _) = Battle(resources, id);
        float[] scene = Ff9BattleEffectNative.CaptureCamera(resources, battle)[^1];
        BattleAction action = new(0, BattleActionKind.Spell, 0, 16, 0, 0, 0, false, false);
        Ff9BattleEffectNative native = new(resources, battle.Rig, battle, action, new BattleEffectCue(0));
        IReadOnlyList<Ff9BattleEffectFrame> frames = native.Capture(null, 0);
        Assert.Equal(scene, frames[0].Camera);
        Assert.Contains(frames, frame => frame.Camera[12] != scene[12]);
        Assert.Equal(scene, frames[^1].Camera);
    }

    [Theory]
    [InlineData(4, 4, 459, 188, 237, 372, 128)]
    [InlineData(73, 5, 443, -211, -170, 177, 130)]
    public void EnemyShotsWaitForLoadingAndProjectTheFirstPacket(int id, int routine, int effect, int firstZ, int secondZ, int x, int y)
    {
        using Ff9Resources resources = Installed();
        var (battle, _, _) = Battle(resources, id, new Ff9Battle.Command(BattleActionKind.ScriptSequence, 4, 1, routine));
        using Ff9BattleEffectRenderer renderer = new(resources);
        battle.Tick();
        BattlePerformance.Playback playback = Assert.Single(battle.Performance!.Effects);
        Assert.Equal(effect, playback.EffectId);
        for (int tick = 0; tick <= 90; tick++)
        {
            if (tick > 0)
            {
                battle.Tick();
            }
            ReadOnlySpan<float> view = renderer.Prepare(battle).Span;
            Assert.True(view.SequenceEqual(playback.Frames[tick].Camera));
            if (tick < 36)
            {
                Assert.True(view.SequenceEqual(playback.Frames[0].Camera));
            }
            else if (tick < 66)
            {
                Assert.Equal(firstZ, view[11]);
                Assert.Equal(250f, view[12]);
            }
            else if (tick == 66)
            {
                Assert.Equal(secondZ, view[11]);
            }
        }
        ReadOnlySpan<byte> packet = playback.Frames[90].Packets;
        Assert.Equal(x, BinaryPrimitives.ReadInt16LittleEndian(packet[8..]));
        Assert.Equal(y, BinaryPrimitives.ReadInt16LittleEndian(packet[10..]));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)]
    public void OptionalCameraConsumesOneRollAndKeepsItsDecisionOnResume(int seed, bool selected)
    {
        using Ff9Resources resources = Installed();
        var (battle, progress, globals) = Battle(resources, 101, new Ff9Battle.Command(BattleActionKind.ScriptSequence, 4, 1, 2));
        using Ff9BattleEffectRenderer renderer = new(resources);
        GameplayRandom expected = new() { State = (ulong)seed };
        progress.Random.State = expected.State;
        Assert.Equal(selected, expected.Byte() < 128);
        battle.Tick();
        Assert.Equal(expected.State, progress.Random.State);
        Assert.Equal(selected ? 1082f : 4211f, renderer.Prepare(battle).Span[11]);

        progress.Ticks = battle.Frame;
        Ff9Battle restored = Ff9Battle.Restore(resources, progress, (byte[])globals.Clone(), battle.Capture(false), true);
        Assert.Equal(expected.State, progress.Random.State);
        Assert.Equal(renderer.Prepare(battle).ToArray(), renderer.Prepare(restored).ToArray());
        restored.Tick();
        Assert.Equal(battle.Performance!.Effects[0].Frames[1].Camera, renderer.Prepare(restored).ToArray());
    }

    [Fact]
    public void RestoredSpellKeepsTheOriginalFixedShotWithoutChangingHostPreferences()
    {
        using Ff9Resources resources = Installed();
        var (battle, progress, globals) = Battle(resources, 305, new Ff9Battle.Command(BattleActionKind.Spell, 0, 1, 1));
        using Ff9BattleEffectRenderer renderer = new(resources);
        battle.Configuration.Settings = battle.Configuration.Settings with { FixedCamera = true };
        for (int i = 0; i < 21; i++)
        {
            battle.Tick();
        }
        Assert.Equal(8, Assert.Single(battle.Performance!.Effects).EffectId);
        float[] scene = Ff9BattleEffectNative.CaptureCamera(resources, battle)[^1];
        Assert.Equal(scene, renderer.Prepare(battle).ToArray());
        progress.Ticks = battle.Frame;
        Ff9Battle restored = Ff9Battle.Restore(resources, progress, (byte[])globals.Clone(), battle.Capture(false), true);
        Assert.False(restored.Configuration.Settings.FixedCamera);
        Assert.Equal(scene, renderer.Prepare(restored).ToArray());
        restored.Tick();
        Assert.Equal(scene, renderer.Prepare(restored).ToArray());
    }

    private static Ff9Resources Installed()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources.");
        return new Ff9Resources(path);
    }

    private static (Ff9Battle Battle, GameProgress Progress, byte[] Globals) Battle(Ff9Resources resources, int id, Ff9Battle.Command? command = null)
    {
        GameProgress progress = new() { LastBattle = id };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 3, -1, -1];
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, globals, 1, pattern: 0);
        if (command.HasValue)
        {
            var snapshot = battle.Capture(false) with { Queue = [command.Value] };
            battle = Ff9Battle.Restore(resources, progress, globals, snapshot, true);
        }
        return (battle, progress, globals);
    }
}
