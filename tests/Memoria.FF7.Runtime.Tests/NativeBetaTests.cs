using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBetaTests
{
    public static void Run()
    {
        VerifyTimeline();
        NativeSharedEffectTests.CheckInstalled(0x0C, null, 140, 60, Age, CheckFrame, finish: CheckDamage);
    }

    private static void VerifyTimeline()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        bool installed = !string.IsNullOrWhiteSpace(root);
        Ff7BattleBetaField field = installed
            ? Ff7PcExecutableData.LoadBattleBeta(Ff7Installation.Discover(root!))
            : new(ImmutableArray.CreateRange(Enumerable.Repeat(new Ff7BattleBetaVector(new(0, 0, 0), new(2400, 1200, -1800)), 16)));
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            TargetMaskCenter = mask => mask == 0x50 ? new(355, 0, -580) : throw new InvalidOperationException(),
            BetaField = () => field
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBeta(new(), 0x50, owner: 6);
        for (int tick = 0; tick <= 73; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(6) == (tick < 73) && state.ImpactTargets == (tick == 60 ? 0x50 : 0), $"Beta changed its impact or release on pass {tick}.");
            Check(random == 360 + Math.Clamp(tick - 13, 0, 12) * 10, $"Beta consumed {random} draws by pass {tick}.");
            Check(state.StageTransparency == (tick < 14 || tick >= 72 ? 0 : tick <= 33 ? (tick - 14) * 204 : tick < 64 ? 3876 : (72 - tick) * 512), $"Beta changed its stage envelope on pass {tick}.");
            Ff7BattlePrimaryBetaDraw[] draws = state.Draws.Cast<Ff7BattlePrimaryBetaDraw>().ToArray();
            Ff7BattlePrimaryBetaDraw? flash = draws.SingleOrDefault(draw => draw.Part == Ff7BattleBetaPart.Flash);
            Check((flash is not null) == (tick < 50), "Beta changed the white flash lifetime.");
            if (tick == 14)
            {
                Check(draws is [{ Part: Ff7BattleBetaPart.Flash, Weight: 248 }, { Part: Ff7BattleBetaPart.Lower, Center.Y: 0 }, { Part: Ff7BattleBetaPart.Upper, Center.Y: -2500 }], "Beta did not schedule its mesh layers after the initial flash.");
                Check(draws[1].Basis?.Right.X == 9532 && draws[2].Basis?.Right.X == 8737, "Beta lost its asymmetric initial scales.");
            }
            if (tick == 15)
            {
                Ff7BattleBetaSpark first = draws[^1].Sparks[0];
                Check(first is { PreviousX: -3548, PreviousY: -291, PreviousZ: -4386 } && draws[^1].Sparks.Count(spark => spark.Drawn) == 10, "Beta changed the first ten sparks.");
                Check(!installed || first is { X: -3506, Y: -303, Z: -4510 }, "Beta changed the first field step.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 30)
            {
                Check(draws[^1].Sparks.Count(spark => spark.Drawn) == 120, "Beta did not reach the full spark count.");
                Check(!installed || draws[^1].Sparks[0] is { X: -2484, Y: -851, Z: -6170 }, "Beta changed its field scan after restoration.");
            }
            if (tick == 60)
            {
                Check(draws is [{ Weight: 128 }, { Weight: 128 }, { Part: Ff7BattleBetaPart.Sparks }] && draws[0].Basis?.Right == new Ff7BattleBraverPoint(4074, 0, 8615) && draws[1].Basis?.Right == new Ff7BattleBraverPoint(5786, 0, 6544), "Beta changed its two rotations on contact.");
                Check(draws[^1].Sparks.Count(spark => spark.Drawn) == 35, "Beta changed its spark lifetimes.");
            }
        }
        state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        state = Ff7BattlePrimaryEffects.Advance(Ff7BattlePrimaryEffects.ScheduleBeta(state, 0x50), context);
        Check(state.BetaOffset == new Ff7BattleBraverPoint(710, 0, -1160), "Beta lost its accumulated field translation on the next cast.");
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryBetaController>().SingleOrDefault()?.Age - 1;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 30)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryBetaDraw>().Count() == 4 && state.StageTransparency == 3264, "Beta did not reach all four layers in battle.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState previous in initial.Actors)
        {
            if ((targets & 1 << previous.Actor.Slot) != 0)
            {
                Ff7BattleActorState current = battle.Actors.Single(actor => actor.Actor.Slot == previous.Actor.Slot);
                Check(current.Actor.HitPoints < previous.Actor.HitPoints, "Beta missed a selected enemy.");
            }
        }
        Check(battle.PrimaryEffects is { StageTransparency: 0 }, "Beta left the stage tinted.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
