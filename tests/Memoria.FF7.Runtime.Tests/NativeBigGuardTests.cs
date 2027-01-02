using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeBigGuardTests
{
    public static void Run()
    {
        VerifyTimeline(1, 56, 0x6CF4DE50);
        VerifyTimeline(7, 62, 0x6343AB6A);
        NativeSharedEffectTests.CheckInstalled(4, 0x12, 368, 48, state => state.Slots.OfType<Ff7BattlePrimaryBigGuardController>().FirstOrDefault()?.Age - 1, VerifyInstalled, step: 3, finish: VerifyOutcome);
    }

    private static void VerifyTimeline(ushort targets, int finalAge, uint finalSeed)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => new(0, 1024, 0), _ => 999, random.NextCrt, JointPoint: (slot, joint) => joint == 0 ? new(125 + slot * 250, -700, 900) : throw new InvalidOperationException())
        {
            BaseCollisionRadius = _ => 126
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBigGuard(new(), targets, owner: 9);
        Check(state.Slots[0] is Ff7BattlePrimaryResourceRelease && state.Slots[1] is Ff7BattlePrimaryTargetGroup { Step: 3 }, "Big Guard must acquire the packet buffer before enumerating targets.");
        int lights = 0;
        int shields = 0;
        int sparks = 0;
        int count = targets == 1 ? 1 : 3;
        Ff7BattlePrimaryBigGuardSparkDraw? first = null;
        Ff7BattlePrimaryBigGuardSparkDraw? last = null;
        for (int age = 0; age <= finalAge; age++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int impact = age switch
            {
                48 => 1,
                51 => 2,
                54 => 4,
                _ => 0
            };
            Check(state.ImpactTargets == (targets & impact), $"Unexpected contact at Big Guard age {age}.");
            Check(state.HasCallbacks == (age < finalAge), $"Unexpected buffer lifetime at Big Guard age {age}.");
            int previous = -1;
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw.Slot > previous && draw.Owner == 9, "Big Guard packet lost its callback slot or owner.");
                previous = draw.Slot;
                switch (draw)
                {
                    case Ff7BattlePrimaryBigGuardSparkDraw spark:
                        first ??= spark;
                        last = spark;
                        sparks++;
                        break;
                    case Ff7BattlePrimaryBigGuardMeshDraw { Shield: true } shield:
                        if (shields == 0)
                        {
                            Check(age == 26 && shield.Position == new Ff7BattleBraverPoint(-225, -700, 900), "Shield must use the initial yaw and unscaled radius.");
                        }
                        shields++;
                        break;
                    case Ff7BattlePrimaryBigGuardMeshDraw light:
                        if (lights == 2)
                        {
                            Check(age == 8 && light.Scale == 1274 && light.Weight == 255, "Incorrect light growth.");
                        }
                        lights++;
                        break;
                }
            }
        }
        Check(first is { X: -184, Y: -267, Z: 584, Scale: 3972, Frame: 0 }, "A later callback changed the initial spark packet.");
        Check(count == 1 ? last is { X: -126, Y: -981, Z: 1026, Scale: 5364, Frame: 7 } : last is { X: 530, Y: -785, Z: 1076, Scale: 2883, Frame: 7 }, "Incorrect final spark.");
        Check(shields == 17 * count && lights == 33 * count && sparks == 528 * count && random.Capture().CrtSeed == finalSeed, "Big Guard emission or random stream changed.");
    }

    private static void VerifyInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 34)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryBigGuardMeshDraw>().Any(draw => draw.Shield && draw.Weight == 255 && draw.Scale > 0), "Missing Big Guard shield during the action.");
        }
    }

    private static void VerifyOutcome(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        const uint combined = Ff7NativeBattleStatuses.Haste | Ff7NativeBattleStatuses.Barrier | Ff7NativeBattleStatuses.MagicBarrier;
        if (targets == 7)
        {
            Check(battle.Actors.Take(3).All(actor => (actor.Actor.Statuses & combined) == combined && actor.AttackModifier == 0), "Big Guard did not protect the party.");
        }
        else
        {
            Check(targets == 1 && battle.Actors[0] is { AttackModifier: 30, MagicModifier: 30, DefensiveModifier: 30 } && (battle.Actors[0].Actor.Statuses & combined) == 0, "Hero Drink must apply its own stat modifiers.");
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
