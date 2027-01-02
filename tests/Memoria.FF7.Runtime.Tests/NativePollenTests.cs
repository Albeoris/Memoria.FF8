using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativePollenTests
{
    public static void Run()
    {
        VerifyTimeline(1);
        VerifyTimeline(3);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x3E, 105, 40, Age, [(224, 0x1CB)], sourcePan: true, checkResult: battle => (battle.Actors[0].Actor.Statuses & Ff7NativeBattleActionResolver.Sleep) != 0);
            NativeSceneEffectTests.CheckInstalled(installation, 0x3E, 105, 40, Age, [(532, 0x204)], sourcePan: true, sourceSlot: 6, checkResult: battle => battle.LastHit is { AttackId: 0x204, Damage.Missed: true } && battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0 });
            NativeSceneEffectTests.CheckInstalled(installation, 0x3E, 105, 40, Age, [(606, 0x268), (795, 0x290)], sourcePan: true);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryPollenController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline(ushort targets)
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (actor, joint) => (actor, joint) switch
            {
                (4, 8) => new(-1100, -680, 1100),
                (0, 0) => new(425, -825, -721),
                (1, 0) => new(-320, -960, -1350),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.SchedulePollen(new(), 4, targets, owner: 7);
        int count = BitOperations.PopCount(targets);
        int last = count == 1 ? 58 : 62;
        int points = 0;
        int blasts = 0;
        for (int tick = 0; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < last), $"Pollen changed its owner lifetime on pass {tick}.");
            int mask = tick == 40 ? 1 : tick == 44 && count == 2 ? 2 : 0;
            Check(state.ImpactTargets == mask, $"Pollen changed its contact order on pass {tick}.");
            Ff7BattlePrimaryPollenDraw[] batch = state.Draws.Cast<Ff7BattlePrimaryPollenDraw>().ToArray();
            blasts += batch.Count(draw => draw.Resource == 1);
            foreach (Ff7BattlePrimaryPollenDraw cloud in batch.Where(draw => draw.Resource == 3))
            {
                points += cloud.Particles.Count(particle => particle.Age > 0);
                if (tick == 2)
                {
                    Vector3 lastPoint = cloud.ParticlePosition(cloud.Particles[^1]);
                    Check(cloud.Particles.Length == 8 && lastPoint == new Vector3(-1014, -662, 1017), $"Pollen changed its first ring {lastPoint}.");
                }
            }
            if (tick == 4 && count == 2)
            {
                Check(batch.Single(draw => draw.Resource == 3).Particles is { Length: 8 } particles && particles[0].Age == 1, "The next target did not clear the shared field.");
            }
            if (tick == 12)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 24 && count == 1)
            {
                Ff7BattlePrimaryPollenDraw cloud = batch.Single(draw => draw.Resource == 0);
                Check(cloud.Basis?.Right == new Ff7BattleBraverPoint(8923, 0, 7484) && cloud.Weight == 255, $"Pollen lost the restored spin or scale {cloud.Basis}.");
                Check(batch.Single(draw => draw.Resource == 2) is { Weight: 192, Position.X: 144 }, "Pollen changed its camera-space fog.");
            }
            if (tick == 33 && count == 1)
            {
                Check(batch.First(draw => draw.Resource == 1).Position == new Ff7BattleBraverPoint(102, -1051, -850), "Pollen changed the random stream before its impact.");
            }
        }
        Check(state.Pollen is null && random == 450 * count && blasts == 352 * count && points == (count == 1 ? 4608 : 8664), $"Pollen consumed {random} draws, submitted {blasts} blasts and {points} points.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
