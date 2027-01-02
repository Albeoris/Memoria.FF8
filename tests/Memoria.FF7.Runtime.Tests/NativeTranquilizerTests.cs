using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeTranquilizerTests
{
    public static void Run()
    {
        DropSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Tranquilizer and Howling. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        NativeSharedEffectTests.CheckItem(0x0E, 286, 30, AgeFromFirstDraw<Ff7BattlePrimaryTranquilizerDraw>(), (_, primary, frame) =>
        {
            if (frame == 0)
            {
                Check(primary.Draws.OfType<Ff7BattlePrimaryTranquilizerDraw>().Count() == 3, "Tranquilizer must emit three drops on entry.");
            }
        }, finish: (battle, _, _) => Check((battle.Actors[0].Actor.Statuses & Ff7NativeBattleStatuses.Sadness) != 0, "Tranquilizer did not cause Sadness."));
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x72, 286, 30, AgeFromFirstDraw<Ff7BattlePrimaryTranquilizerDraw>(), [(386, 0x143)]);
        NativeSceneEffectTests.CheckInstalled(installation, 0x72, 286, 30, AgeFromFirstDraw<Ff7BattlePrimaryTranquilizerDraw>(), [(888, 0x337)], checkResult: battle => battle.LastHit is { AttackId: 0x337, Target: 0, Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999);
        NativeSceneEffectTests.CheckInstalled(installation, 0x5E, 358, 29, AgeFromFirstDraw<Ff7BattlePrimaryCureDraw>(), [(169, 0x257)], checkResult: battle => battle.LastHit is { AttackId: 0x257, Target: 0, Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999);
        NativeSceneEffectTests.CheckInstalled(installation, 0x5E, 358, 29, AgeFromFirstDraw<Ff7BattlePrimaryCureDraw>(), [(556, 0x232)], checkResult: battle => (battle.Actors[0].Actor.Statuses & Ff7NativeBattleStatuses.Silence) != 0);
    }

    private static Func<Ff7BattlePrimaryState, int?> AgeFromFirstDraw<T>() where T : Ff7BattlePrimaryDraw
    {
        int? first = null;
        return state =>
        {
            if (!state.Draws.Any(draw => draw is T))
            {
                first = null;
                return null;
            }
            first ??= state.Tick;
            return state.Tick - first;
        };
    }

    private static void DropSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleTranquilizer(new(), 1);
        int packets = 0;
        for (int tick = 0; tick < 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == (tick == 30 ? 1 : 0), $"Unexpected Tranquilizer contact at {tick}.");
            packets += state.Draws.Count;
            if (tick == 0)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryTranquilizerDraw(154, -2066, 1365, 4, 0), "Unexpected first drop.");
                Check(state.Draws[1] is Ff7BattlePrimaryTranquilizerDraw(-530, -2022, 591, 6, 0), "Unexpected second drop.");
            }
        }
        Check(state.Draws[^1] is Ff7BattlePrimaryTranquilizerDraw(-65, -71, 784, 5, 128), "Unexpected last drop.");
        Check(!state.HasCallbacks && packets == 1891 && random.Capture().CrtSeed == 0x8871F849, "Tranquilizer changed lifetime, packet count or random consumption.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
