using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeUltimaTests
{
    public static void Run()
    {
        VerifyTimeline();
        NativeSharedEffectTests.CheckMagic(0x34, (ushort?)null, 310, 80, Age, CheckFrame, finish: CheckDamage, fixedPan: 64, cachedSecond: 311);
    }

    private static void VerifyTimeline()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            var steps = Ff7PcExecutableData.LoadBattleUltimaSteps(Ff7Installation.Discover(root));
            Check(steps.Length == 24 && steps[0] == new Vector3(80, -64, -64) && steps[^1] == new Vector3(64, -32, -48), "Ultima changed its first particle bank.");
        }
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleUltima(new(), 0x50, owner: 6);
        int[] counts = new int[5];
        for (int tick = 0; tick <= 87; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(6) == (tick < 87) && state.ImpactTargets == (tick == 80 ? 0x50 : 0), $"Ultima changed contact or release at {tick}.");
            Check(state.HideScene == (tick is >= 34 and < 77), $"Ultima changed scene visibility at {tick}.");
            int fade = tick is < 34 or >= 86 ? 0 : 4096 - Math.Max(0, tick - 76) * 409;
            Check(state.StageTransparency == fade && random == Math.Min(168, tick * 72 + 24), $"Ultima changed stage or CRT consumption at {tick}.");
            Ff7BattlePrimaryUltimaDraw[] draws = state.Draws.Cast<Ff7BattlePrimaryUltimaDraw>().ToArray();
            foreach (Ff7BattlePrimaryUltimaDraw draw in draws)
            {
                counts[(int)draw.Part]++;
            }
            if (tick == 0)
            {
                Check(draws.Length == 24 && draws[0] is { Index: 0, Scale: 2145 } && draws[0].SparkFrame() == 0, "Ultima changed its first spark.");
            }
            if (tick == 34)
            {
                Check(draws.Single(draw => draw.Part == Ff7BattleUltimaPart.Curtain) is { Frame: 0, Weight: 36 }, "Ultima lost the first curtain gradient.");
                Check(draws.Single(draw => draw.Part == Ff7BattleUltimaPart.Light).Scale == 360, "Ultima changed the final light scale.");
                Ff7BattlePrimaryUltimaDraw[] cylinders = draws.Where(draw => draw.Part == Ff7BattleUltimaPart.Cylinder).ToArray();
                Check(cylinders.Length == 2 && cylinders[0].Basis?.Right == new Ff7BattleBraverPoint(2949, 0, 2842) && cylinders[0].Basis == cylinders[1].Basis, "Ultima must replace both initial cylinder scales with the same yaw.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 41)
            {
                Check(draws.Single(draw => draw.Index == 10).Basis?.Right == new Ff7BattleBraverPoint(2627, 0, 3142) && draws.Single(draw => draw.Index == 4).Basis?.Right == new Ff7BattleBraverPoint(2824, 0, 2966), "Ultima lost its independent cylinder speeds.");
            }
            if (tick == 86)
            {
                Check(state.SoundReleases.SequenceEqual([new(310, 15), new(311, 15)]), "Ultima did not release both cached sounds.");
            }
            else
            {
                Check(state.SoundReleases.Count == 0, "Ultima released a cached sound too early.");
            }
        }
        Check(counts.SequenceEqual([1080, 33, 32, 30, 82]), $"Ultima changed layer counts {string.Join(',', counts)}.");
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryUltimaLayer>().SingleOrDefault(layer => layer.Part == Ff7BattleUltimaPart.Flash)?.Age + 1;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        Check(state.HideScene == (age is >= 34 and < 77), "Ultima did not restore the world before contact.");
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState actor in battle.Actors)
        {
            uint hp = initial.Actors.Single(value => value.Actor.Slot == actor.Actor.Slot).Actor.HitPoints;
            Check((actor.Actor.HitPoints < hp) == ((targets & 1 << actor.Actor.Slot) != 0), "Ultima missed a target or hit an unselected actor.");
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
