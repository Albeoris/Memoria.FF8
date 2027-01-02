using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeSelfDestructTests
{
    public static void Run()
    {
        CheckSequence(0x10, 24, 160, 0x4DB793AF, new(341, -482, 1295));
        CheckSequence(0x30, 28, 320, 0x830A2C6D, new(366, -671, 1178));
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Self-destruct. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
        NativeSceneEffectTests.CheckInstalled(installation, 0x1C, 124, 0, Age, [(446, 0x184), (449, 0x184), (453, 0x184), (516, 0x1ED), (520, 0x1ED)], sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 0x1C, 124, 0, Age, [(572, 0x240)], sourcePan: true, sourceSlot: 5, restoreWhen: FirstLinkedJump);
    }

    private static bool FirstLinkedJump(Ff7BattleSession battle)
    {
        Ff7BattleActorModelState? linked = battle.Capture().ActorModels.SingleOrDefault(model => model.LinkedAction && model.Motion?.VerticalSteps is not null);
        if (linked?.Motion is not { VerticalSteps: { } heights } jump)
        {
            return false;
        }
        Check(jump.Remaining == heights.Length - 1 && jump.Position == linked.Position, "The linked jump did not consume exactly one sample on entry.");
        short next = heights[1];
        heights[1]++;
        Ff7BattleMotion saved = battle.Capture().ActorModels.Single(model => model.Slot == linked.Slot).Motion!;
        Check(saved.VerticalSteps![1] == next && saved.Advance().Position.Y == jump.Position.Y + next, "A snapshot retained a mutable alias of the jump samples.");
        return true;
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Tick - state.Slots.OfType<Ff7BattlePrimarySelfDestructController>().SingleOrDefault()?.Start;
    }

    private static void CheckSequence(ushort targets, int last, int count, uint finalSeed, Ff7BattleBraverPoint end)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, joint) => slot == 0 && joint == 0 ? new(125, -700, 900) : throw new InvalidOperationException("Self-destruct used the wrong anchor."));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSelfDestruct(new(), 0, targets);
        int draws = 0;
        for (int tick = 0; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < last), "Self-destruct lost its last burst.");
            Check(state.ImpactTargets == (tick == 0 ? 0x10 : tick == 4 ? targets & 0x20 : 0), "Self-destruct did not hit on the first target pass.");
            if (tick == 0)
            {
                Check(state.Draws.Single() is Ff7BattlePrimarySelfDestructDraw { Frame: 0, Position: { X: -334, Y: -733, Z: 734 } }, "Unexpected first Self-destruct burst.");
            }
            draws += state.Draws.Count;
        }
        Check(state.Draws.Single() is Ff7BattlePrimarySelfDestructDraw { Frame: 15 } final && final.Position == end, "Unexpected last Self-destruct burst.");
        Check(draws == count && random.Capture().CrtSeed == finalSeed, "Self-destruct lost an emission or changed the CRT stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
