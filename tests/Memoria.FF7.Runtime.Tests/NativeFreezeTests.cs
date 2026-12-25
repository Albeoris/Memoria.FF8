using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeFreezeTests
{
    public static void Run()
    {
        CheckSequence();
        NativeSharedEffectTests.CheckMagic(0x2F, (ushort?)null, null, 79, Age, CheckFrame, finish: CheckDamage, verifyPointSounds: true);
    }

    private static int? Age(Ff7BattlePrimaryState primary)
    {
        return primary.Slots.OfType<Ff7BattlePrimaryFreezeController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 79)
        {
            int[] models = state.Draws.OfType<Ff7BattlePrimaryFreezeMeshDraw>().Select(draw => draw.Resource).Order().ToArray();
            Check(models.SequenceEqual([2, 4, 7]), "Freeze lost the two fading models or its first ring at contact.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState actor in battle.Actors)
        {
            int slot = actor.Actor.Slot;
            if (slot >= 4)
            {
                uint original = initial.Actors.Single(value => value.Actor.Slot == slot).Actor.HitPoints;
                Check((actor.Actor.HitPoints < original) == ((targets & 1 << slot) != 0), $"Freeze did not preserve the damage mask {targets:X} at slot {slot}.");
            }
        }
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 490, random.NextCrt, JointPoint: (slot, selector) => slot == 4 && selector == 0 ? new Vector3(500, -300, 7400) : throw new InvalidOperationException());
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleFreeze(new(), 0x10, owner: 5);
        int[] counts = new int[9];
        for (int tick = 0; tick <= 98; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 98), $"Freeze changed its completion pass at {tick}.");
            Check(primary.ImpactTargets == (tick == 79 ? 0x10 : 0), "Freeze changed contact timing or mask.");
            int opacity = Math.Clamp(Math.Min(tick + 1, 97 - tick), 0, 4) * 256;
            Check(primary.StageTransparency == opacity && primary.StageBlue == 128, $"Freeze changed the blue stage fade at {tick}.");
            if (tick == 4)
            {
                Check(primary.PositionedSounds is [{ Sound: 452, PlayCached: true, Point: { X: 500, Y: -300, Z: 7400 } }, { Sound: 453, PlayCached: true }], "Freeze changed the sound pair.");
            }
            else
            {
                Check(primary.PositionedSounds.Count == 0, "Freeze replayed a sound.");
            }
            Check(tick == 94 ? primary.SoundReleases is [{ Sound: 452, QueueBank: 15 }, { Sound: 453, QueueBank: 15 }] : primary.SoundReleases.Count == 0, "Freeze changed the sound release timing.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Freeze lost its draw owner.");
                if (draw is Ff7BattlePrimaryFreezeMeshDraw model)
                {
                    counts[model.Resource]++;
                }
                else if (draw is Ff7BattlePrimaryFreezeSpriteDraw sprite)
                {
                    counts[sprite.Resource]++;
                }
            }
            if (tick == 4)
            {
                Ff7BattlePrimaryFreezeSpriteDraw flake = primary.Draws.OfType<Ff7BattlePrimaryFreezeSpriteDraw>().First();
                Check(flake is { X: 295, Y: -2330, Z: 7410, Scale: 4484, Brightness: 0 }, $"Freeze first snowflake changed. {flake}");
            }
            if (tick is 29 or 48)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
            if (tick == 33)
            {
                Ff7BattlePrimaryFreezeSpriteDraw flake = primary.Draws.OfType<Ff7BattlePrimaryFreezeSpriteDraw>().Last();
                Check(flake is { X: 502, Y: -300, Z: 7402, Scale: 3588, Brightness: 255 }, $"Freeze lost its five-pass convergence. {flake}");
            }
            if (tick == 39)
            {
                Ff7BattlePrimaryFreezeSpriteDraw mist = primary.Draws.OfType<Ff7BattlePrimaryFreezeSpriteDraw>().First();
                Check(mist is { X: 690, Y: -1190, Z: 6236, Scale: 13273, Frame: 0 }, $"Freeze changed the first mist frame. {mist}");
            }
            if (tick == 68)
            {
                Check(primary.Draws.OfType<Ff7BattlePrimaryFreezeMeshDraw>().Any(draw => draw is { Resource: 5, Scale: 3840, VerticalScale: 1928, Weight: 51 }), "Freeze changed the wind growth or fade.");
            }
            if (tick == 97)
            {
                Ff7BattlePrimaryFreezeMeshDraw ring = primary.Draws.OfType<Ff7BattlePrimaryFreezeMeshDraw>().Single();
                Check(ring is { Resource: 7, Position.Y: -1272, Scale: 3121, VerticalScale: 0, Weight: 25 }, $"Freeze changed the last ring. {ring}");
            }
        }
        Check(counts.SequenceEqual([1230, 40, 20, 35, 15, 15, 2880, 39, 8]), "Freeze mesh and sprite counts changed.");
        Check(random.Capture().CrtSeed == 0x1C6E4900, "Freeze changed its visual CRT stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
