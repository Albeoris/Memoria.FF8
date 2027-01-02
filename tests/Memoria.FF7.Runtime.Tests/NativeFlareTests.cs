using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFlareTests
{
    public static void Run()
    {
        VerifyTimeline();
        NativeSharedEffectTests.CheckMagic(0x32, (ushort?)null, 372, 58, Age, CheckFrame, finish: CheckDamage, verifyPointSounds: true);
    }

    private static void VerifyTimeline()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Ff7BattleFlareTables? tables = string.IsNullOrWhiteSpace(root) ? null : Ff7PcExecutableData.LoadBattleFlare(Ff7Installation.Discover(root));
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            BaseCollisionRadius = _ => 313,
            JointPoint = (target, joint) => target == 4 && joint == 0 ? new(425, -1200, -721) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFlare(new(), 0x50, owner: 6);
        int[] counts = new int[7];
        for (int tick = 0; tick <= 71; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(6) == (tick < 71) && state.ImpactTargets == (tick == 58 ? 0x10 : 0), $"Flare changed impact or release on pass {tick}.");
            int expectedRandom = Math.Clamp(tick - 24, 0, 12) * 6 + Math.Clamp(tick - 45, 0, 11) * 4;
            Check(random == expectedRandom, $"Flare consumed {random} draws by pass {tick}.");
            if (tick is 24 or 45)
            {
                Ff7BattlePrimaryPositionedSound sound = state.PositionedSounds.Single();
                Check(sound.Sound == (tick == 24 ? 373 : 374) && sound.Point == new Ff7BattleBraverPoint(425, -825, -721), "Flare missed its lifted sound origin.");
            }
            else
            {
                Check(state.PositionedSounds.Count == 0, "Flare emitted an extra sound.");
            }
            Ff7BattlePrimaryFlareDraw[] draws = state.Draws.Cast<Ff7BattlePrimaryFlareDraw>().ToArray();
            foreach (Ff7BattlePrimaryFlareDraw draw in draws)
            {
                counts[(int)draw.Part]++;
            }
            if (tick == 0)
            {
                Check(draws.Single() is { Part: Ff7BattleFlarePart.Incoming, Radius: 206, Scale: 8192, Weight: 255 }, "Flare changed its incoming scale, radius or intensity.");
                Check(tables is null || draws[0].ParticlePosition(tables) == new Vector3(5625, -825, -721), "Flare changed its first outer point.");
            }
            if (tick == 25)
            {
                Check(draws[0].Position == new Ff7BattleBraverPoint(-778, -1931, -1730) && draws[0].Scale == 6144, "Flare changed the first randomized explosion.");
            }
            if (tick == 56)
            {
                Ff7BattlePrimaryFlareDraw ring = draws.Single(draw => draw is { Part: Ff7BattleFlarePart.Ring, Index: 0 });
                Check(ring.Position.Y == 0 && ring.Basis?.Right == new Ff7BattleBraverPoint(-3325, 0, 3325) && ring.Scale == 4704, "Flare lost its rotating ground ring.");
                Check(draws.Single(draw => draw.Part == Ff7BattleFlarePart.Ground).Scale == 11724 && draws.Single(draw => draw.Part == Ff7BattleFlarePart.Blast).Scale == 8796, "Flare changed its billboard scale increments.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 70 && tables is not null)
            {
                Ff7BattlePrimaryFlareDraw last = draws.Single(draw => draw is { Part: Ff7BattleFlarePart.Outgoing, Index: 43 });
                Vector3 position = last.ParticlePosition(tables);
                Check(position == new Vector3(2721, -3051, -2037) && last.Scale == 5108 && last.Weight == 4, $"Flare changed its last moving billboard to {position}.");
            }
        }
        Check(state.StageTransparency == 0 && state.StageRed == 0 && state.FlareDimmed, "Flare did not retain the last outgoing color or restore the stage.");
        Check(counts.SequenceEqual([144, 288, 660, 52, 50, 25, 25]), $"Flare changed its draw counts {string.Join(',', counts)}.");
        state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        state = Ff7BattlePrimaryEffects.Advance(Ff7BattlePrimaryEffects.ScheduleFlare(state, 0x10), context);
        Check(state.Draws.Single() is Ff7BattlePrimaryFlareDraw { Part: Ff7BattleFlarePart.Incoming, Weight: 4 }, "Flare lost the shared particle shade between casts.");
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryFlareController>().SingleOrDefault(controller => !controller.Explosion)?.Age - 1;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 58)
        {
            Check(state.StageRed == 32 && state.StageTransparency == 3584 && state.Draws.OfType<Ff7BattlePrimaryFlareDraw>().Count(draw => draw.Part == Ff7BattleFlarePart.Outgoing) == 44, "Flare lost its active particles or tint on contact.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        int index = Array.FindIndex(initial.Actors, actor => (targets & 1 << actor.Actor.Slot) != 0);
        Check(battle.LastHit is { Damage: { Missed: false, Damage: > 0 } } hit && initial.Actors[index].Actor.HitPoints - battle.Actors[index].Actor.HitPoints == hit.Damage.Damage, "Flare lost its single HP hit.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
