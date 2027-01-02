using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeFrogSongTests
{
    public static void Run()
    {
        CheckCallbacks();
        NativeSharedEffectTests.CheckInstalled(0, null, 155, 30, state => state.Slots.OfType<Ff7BattlePrimaryFrogSongController>().SingleOrDefault()?.Age - 1, CheckInstalled, finish: CheckResult, verifyPointSounds: true);
    }

    private static void CheckInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 17)
        {
            Check(state.PositionedSounds.Single().Sound == 308, "Frog Song lost its second sound.");
        }
        if (age == 30)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryFrogSongDraw>().Count(draw => !draw.Note) == 12, "Frog Song lost a burst before contact.");
        }
    }

    private static void CheckResult(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleAiActor target = battle.Actors.Single(value => value.Actor.Slot == 4).Actor;
        const uint expected = Ff7NativeBattleStatuses.Frog | Ff7NativeBattleActionResolver.Sleep;
        Check(targets == 0x10 && (target.Statuses & expected) == expected, $"Frog Song left unexpected statuses {target.Statuses:X8}.");
    }

    private static void CheckCallbacks()
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => 999, random.NextCrt,
            JointPoint: (slot, joint) => slot == 4 && joint == 0 && tick == 0 ? new(100, -800, 300) : throw new InvalidOperationException())
        {
            BaseCollisionRadius = _ => 510,
            ScriptCamera = () => tick <= 21 ? new(new(2500 + tick * 50, 0, -5000), Vector3.Zero) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFrogSong(new(), 0x50, 8);
        int frogs = 0;
        int notes = 0;
        for (; tick <= 65; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 65) && state.ImpactTargets == (tick == 30 ? 0x10 : 0), $"Frog Song changed contact or retirement at {tick}.");
            Check(state.PositionedSounds.Count == (tick == 17 ? 1 : 0), "Frog Song changed its second sound timing.");
            if (tick == 17)
            {
                Check(state.PositionedSounds.Single() is { Sound: 308, Point: { X: 100, Y: -800, Z: 300 } }, "Frog Song lost its original sound source.");
            }
            Ff7BattlePrimaryFrogSongDraw[] draws = state.Draws.Cast<Ff7BattlePrimaryFrogSongDraw>().ToArray();
            foreach (Ff7BattlePrimaryFrogSongDraw draw in draws)
            {
                Check(draw.Owner == 8, "Frog Song changed draw owner.");
                if (draw.Note)
                {
                    Check(draw.Sprites.Single().Scale == 2004 && draw.Frame == 0, "Frog Song changed a note scale or frame.");
                    notes++;
                }
                else
                {
                    Check(draw.Sprites.Length == 4 && draw.Frame is >= 0 and < 12 && draw.Brightness == 128, "Frog Song changed its burst size or frame.");
                    frogs += draw.Sprites.Length;
                }
            }
            if (tick is 1 or 9 or 21 or 24 or 30)
            {
                Ff7BattleBraverPoint expected = tick switch
                {
                    1 => new(-66, -800, 224),
                    9 => new(-455, -2321, 3),
                    21 => new(1290, -446, 1074),
                    24 => new(1403, 475, 1147),
                    _ => new(-1007, -2776, -420)
                };
                Ff7BattleBraverPoint actual = draws.First(value => value.Note).Sprites.Single().Position;
                Check(actual == expected, $"Frog Song changed its camera-facing arc at {tick}, {actual}.");
            }
            if (tick == 24)
            {
                Check(draws.Where(value => value.Note).Select(value => (int)value.Brightness).SequenceEqual([64, 96, 128, 128, 0, 32, 32, 32, 32]), "Frog Song changed its shared note color after callback reuse.");
            }
            if (tick is 18 or 64)
            {
                Ff7BattleFrogSongSprite expected = tick == 18 ? new(new(217, -1534, -358), 3407) : new(new(617, -1469, -433), 4425);
                Check(draws.First(draw => !draw.Note).Sprites[0] == expected, "Frog Song changed a boundary frog position or scale.");
            }
        }
        Check(notes == 260 && frogs == 1728 && state.FrogSongBrightness == 0 && random.Capture().CrtSeed == 0x91D53941, "Frog Song changed its draw count, retained tint or random stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
