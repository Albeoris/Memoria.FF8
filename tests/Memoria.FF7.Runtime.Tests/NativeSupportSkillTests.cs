using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeSupportSkillTests
{
    public static void Run()
    {
        VerifyWind(2, 0x04, 2, 6);
        VerifyWind(0, 0x07, 0, 3);
        VerifyWind(2, 0x1B0, 5, 3);
        VerifyDeathForce();
        NativeSharedEffectTests.CheckInstalled(0x03, null, 129, 10, WindAge, CheckWind);
        NativeSharedEffectTests.CheckInstalled(0x07, null, 361, 55, ForceAge, CheckForce, finish: CheckImmunity);
    }

    private static void VerifyWind(int source, ushort targets, int expectedCenter, int count)
    {
        int calls = 0;
        int anchors = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => calls++ < 4 ? 0 : 32767);
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleWhiteWind(new(), source, targets, slot =>
        {
            Check(slot == expectedCenter, "White Wind selected the wrong target joint.");
            anchors++;
            return new(100, -500, -200);
        }, owner: 8);
        Check(anchors == 1 && calls == 0 && primary.Slots[0] is Ff7BattlePrimaryWhiteWindController, "White Wind did not freeze the source joint at entry.");
        int draws = 0;
        for (int tick = 0; tick <= 26; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 26) && primary.ImpactTargets == (tick == 10 ? targets : 0), $"White Wind callback or whole-mask contact changed at {tick}.");
            Check(calls == Math.Min(tick + 1, 10) * (1 + 3 * count), $"White Wind changed the CRT stream at {tick}.");
            Check(primary.Draws.All(value => value is Ff7BattlePrimaryRecoveryDraw { Family: Ff7BattlePrimaryFamily.WhiteWind, Owner: 8 }), "White Wind lost its particle family or owner.");
            draws += primary.Draws.Count;
            if (tick == 0)
            {
                Check(primary.Draws.Count == count && primary.Draws[0] is Ff7BattlePrimaryRecoveryDraw { Scale: 1024, Position: { X: 100, Y: 0, Z: -200 } }, "White Wind started at the wrong height or scale.");
                Check(primary.Draws[1] is Ff7BattlePrimaryRecoveryDraw { Scale: 3071 }, "White Wind scale modulus changed.");
            }
            if (tick == 8)
            {
                Check(primary.Draws[0] is Ff7BattlePrimaryRecoveryDraw { Frame: 8, Position: { X: 998, Y: -406, Z: -66 } }, "White Wind speed or YXZ roll changed.");
            }
            if (tick == 16)
            {
                Check(primary.Draws[0] is Ff7BattlePrimaryRecoveryDraw { Brightness: 64, Position: { X: 1130, Y: -630, Z: 175 } }, "White Wind last visible particle step changed.");
            }
        }
        Check(anchors == 1 && draws == 170 * count, "White Wind did not drain all ten bursts from one frozen origin.");
    }

    private static void VerifyDeathForce()
    {
        int calls = 0;
        int anchors = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => calls++)
        {
            BaseCollisionRadius = _ => 311,
            JointPoint = (target, selector) =>
            {
                Check(target == 4 && selector == 0, "Death Force did not select the lowest physical target.");
                anchors++;
                return new(100, -500, -200);
            }
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleDeathForce(new(), 0x90, owner: 5);
        Check(anchors == 0 && primary.Slots[0] is Ff7BattlePrimaryResourceRelease, "Death Force sampled its joint before the first pass.");
        int lights = 0;
        int sparks = 0;
        for (int tick = 0; tick <= 71; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 71) && primary.ImpactTargets == (tick == 55 ? 0x10 : 0), $"Death Force callback or contact changed at {tick}.");
            Check(calls == Math.Clamp(tick - 20, 0, 20) * 16, $"Death Force changed the CRT stream at {tick}.");
            Ff7BattlePrimaryDeathForceDraw[] draws = primary.Draws.Cast<Ff7BattlePrimaryDeathForceDraw>().ToArray();
            Check(draws.All(value => value.Owner == 5), "Death Force lost its owner.");
            sparks += draws.Count(value => value.Part == Ff7BattleDeathForcePart.Spark);
            lights += draws.Count(value => value.Part == Ff7BattleDeathForcePart.Light);
            if (tick == 5)
            {
                Check(draws[0] is { Part: Ff7BattleDeathForcePart.Screen, Scale: 118, Weight: 80 } && primary.StageTransparency == 1280, "Death Force entry distortion changed.");
            }
            if (tick == 21)
            {
                Check(draws.Length == 6 && draws[1] is { Part: Ff7BattleDeathForcePart.Light, Frame: 0, Scale: 3558, Weight: 0 }, "Death Force did not start its light and sparks together.");
                Check(draws[2] is { Part: Ff7BattleDeathForcePart.Spark, Position: { X: -595, Y: -1194, Z: -893 } }, "Death Force changed the order of its random components.");
            }
            if (tick == 62)
            {
                Check(draws.Single() is { Scale: 206, Weight: 176 } && primary.StageTransparency == 3072, "Death Force exit distortion changed.");
            }
        }
        Check(anchors == 1 && lights == 25 && sparks == 640 && primary.StageTransparency == 0, "Death Force did not drain every light and spark or restore the stage.");
    }

    private static int? WindAge(Ff7BattlePrimaryState primary) => primary.Draws.OfType<Ff7BattlePrimaryRecoveryDraw>().Max(draw => (int?)draw.Frame);

    private static int? ForceAge(Ff7BattlePrimaryState primary) => primary.Slots.OfType<Ff7BattlePrimaryDeathForceController>().SingleOrDefault()?.Age - 1;

    private static void CheckWind(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 0)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryRecoveryDraw>().All(draw => draw.Family == Ff7BattlePrimaryFamily.WhiteWind && draw.Position.Y == 0), "White Wind did not use the recovery billboard at ground level.");
        }
    }

    private static void CheckForce(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 30)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryDeathForceDraw>().Count(draw => draw.Part == Ff7BattleDeathForcePart.Spark) == 32, "Death Force did not reach a full spark field.");
        }
    }

    private static void CheckImmunity(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleActorState target = battle.Actors.Single(value => (targets & 1 << value.Actor.Slot) != 0);
        Check((target.Actor.Statuses & Ff7NativeBattleStatuses.DeathForce) != 0, "Death Force did not grant immunity to the selected target.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
