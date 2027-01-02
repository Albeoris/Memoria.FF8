using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeTrineTests
{
    public static void Run()
    {
        VerifyTimeline();
        NativeSharedEffectTests.CheckInstalled(0x0E, null, 160, 49, Age, CheckFrame, finish: CheckDamage);
    }

    private static void VerifyTimeline()
    {
        int centers = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException())
        {
            TargetMaskCenter = mask =>
            {
                Check(mask == 0x50, "Trine sampled the wrong target roots.");
                centers++;
                return new(355, -207, -580);
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleTrine(new(), 0x50, owner: 8);
        for (int tick = 0; tick <= 61; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(8) == (tick < 61) && state.ImpactTargets == (tick == 49 ? 0x50 : 0), $"Trine changed its lifetime or impact on pass {tick}.");
            int transparency = tick < 8 ? tick * 384 : tick <= 52 ? 3072 : Math.Max(0, 60 - tick) * 384;
            Check(state.StageTransparency == transparency && state.StageRed == (tick < 60 ? 48 : 0) && state.StageGreen == state.StageRed && state.StageBlue == 0, $"Trine changed its stage envelope on pass {tick}.");
            if (tick == 61)
            {
                Check(centers == 1 && state.Draws.Count == 0, "Trine resampled the target or drew past release.");
                continue;
            }

            Ff7BattlePrimaryTrineDraw[] draws = state.Draws.Cast<Ff7BattlePrimaryTrineDraw>().ToArray();
            Check(draws is [{ Slot: 2, Outer: true }, { Slot: 3, Outer: false }] && draws[0].Center == new Ff7BattleBraverPoint(355, -896, -580) && draws[1].Center == draws[0].Center, "Trine lost its two centered model draws.");
            if (tick == 18)
            {
                Check(draws[0].Basis.Right == new Ff7BattleBraverPoint(4135, -4616, 7106) && draws[1].Basis.Right == new Ff7BattleBraverPoint(1720, 1230, 3304), $"Trine changed the expansion axes {draws[0].Basis.Right} and {draws[1].Basis.Right}.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 49)
            {
                Check(draws.All(draw => draw.Weight == 156) && draws[0].Basis.Right == new Ff7BattleBraverPoint(-7704, 1968, -5068), "Trine changed its rotation or fade on contact.");
            }
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryTrineController>().SingleOrDefault(controller => controller.Outer)?.Age - 1;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 0)
        {
            Ff7BattlePrimaryTrineController outer = state.Slots.OfType<Ff7BattlePrimaryTrineController>().Single(controller => controller.Outer);
            Check(outer.Center!.Position == (NativeSharedEffectTests.TargetCenter(battle, outer.Targets) with { Y = -896 }), "Trine was not centered above the selected actors.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState previous in initial.Actors)
        {
            if ((targets & 1 << previous.Actor.Slot) != 0)
            {
                Ff7BattleActorState current = battle.Actors.Single(actor => actor.Actor.Slot == previous.Actor.Slot);
                Check(current.Actor.HitPoints < previous.Actor.HitPoints, "Trine did not damage a selected enemy.");
            }
        }
        Check(battle.PrimaryEffects is { StageRed: 0, StageGreen: 0, StageTransparency: 0 }, "Trine left the stage tinted.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
