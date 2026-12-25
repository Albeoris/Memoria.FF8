using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeSandstormTests
{
    public static void Run()
    {
        VerifyTimeline(1);
        VerifyTimeline(3);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x0C, 105, 35, Age, [(227, 0x1F1)], sourcePan: true, checkResult: battle => battle.Actors[0].Actor.HitPoints < 9999 && (battle.Actors[0].Actor.Statuses & Ff7NativeBattleActionResolver.Darkness) != 0);
            NativeSceneEffectTests.CheckInstalled(installation, 0x0C, 105, 35, Age, [(524, 0x1F1)], sourcePan: true, checkResult: battle => battle.LastHit is { AttackId: 0x1F1, Damage.Missed: true } && battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0 });
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimarySandstormController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline(ushort targets)
    {
        int random = 0;
        int samples = 0;
        Vector3 Joint(int actor, int index)
        {
            samples++;
            return (actor, index) switch
            {
                (0, 0) => new(425, -825, -721),
                (1, 0) => new(-320, -960, -1350),
                _ => throw new InvalidOperationException()
            };
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = Joint
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSandstorm(new(), targets, new(-1100, -680, 1100), new(425, -825, -721), owner: 7);
        int count = BitOperations.PopCount(targets);
        int points = 0;
        int blasts = 0;
        for (int tick = 0; tick <= 64; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 64) && state.Pollen is null, $"Sandstorm changed its owner lifetime or touched Pollen on pass {tick}.");
            Check(state.ImpactTargets == (tick == 35 ? targets : 0), $"Sandstorm changed its contact order on pass {tick}.");
            Ff7BattlePrimaryPollenDraw[] batch = state.Draws.Cast<Ff7BattlePrimaryPollenDraw>().ToArray();
            Check(batch.All(draw => draw.Sandstorm && draw.Resource is 0 or 1 or 3), "Sandstorm requested a Pollen asset.");
            blasts += batch.Count(draw => draw.Resource == 1);
            Ff7BattlePrimaryPollenDraw? field = batch.SingleOrDefault(draw => draw.Resource == 3);
            if (field is not null)
            {
                points += field.Particles.Count(particle => particle.Age > 0);
            }
            if (tick == 31)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 32)
            {
                Ff7BattlePrimaryPollenDraw blast = batch.First(draw => draw.Resource == 1);
                Check(blast.Variant == 1 && blast.Position == new Ff7BattleBraverPoint(366, -787, -586), "Sandstorm changed its random stream or descriptor selection.");
            }
            if (tick == 52)
            {
                Ff7BattlePrimaryPollenDraw model = batch.Single(draw => draw.Resource == 0);
                Check(model.Basis?.Right == new Ff7BattleBraverPoint(9465, -12353, 7938) && model.Weight == 64, $"Sandstorm changed its last spin or fade {model}.");
            }
            if (tick == 63 && count == 1)
            {
                Vector3 last = field!.ParticlePosition(field.Particles.Last(particle => particle.Age > 0));
                Check(last == new Vector3(1264, 246, -631), $"Sandstorm changed its final point {last}.");
            }
        }
        Check(random == 624 + 56 * count && samples == 14 * count && blasts == 112 * count && points == 7488, $"Sandstorm consumed {random} draws, sampled {samples} joints and submitted {blasts} blasts and {points} points.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
