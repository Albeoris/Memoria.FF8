using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeShadyBreathTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Shady Breath. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x4D, 162, 40, Age, [(457, 0x18D), (556, 0x233), (564, 0x233)], checkResult: CheckResult);
        NativeSceneEffectTests.CheckInstalled(installation, 0x4D, 162, 40, Age, [(560, 0x233)], checkResult: battle => battle.LastHit is { AttackId: 0x233, Damage.Missed: true } && battle.Actors[0].Actor.Statuses == 0);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryBadBreathController>().SingleOrDefault()?.Age - 1;

    private static bool CheckResult(Ff7BattleSession battle)
    {
        if (battle.LastHit is not { AttackId: 0x18D or 0x233, Damage: { Missed: false, Damage: 0 }, SuppressNumericPopup: true } hit)
        {
            return false;
        }
        uint expected = hit.AttackId == 0x18D ? Ff7NativeBattleActionResolver.Poison : Ff7NativeBattleStatuses.Confusion;
        return battle.Actors[0].Actor.Statuses == expected;
    }

    private static void CheckSequence()
    {
        const ushort mask = 0x232;
        int reads = 0;
        int[] first = [0, 0, 0, 0, 4095, 4479, 2015, 4479];
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, () => first[reads++ % first.Length])
        {
            TargetMaskCenter = targets => targets == mask ? new(-100, 0, 500) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleShadyBreath(new(), mask, owner: 9);
        Check(state.OccupiedSlotCount == 1 && state.Slots[0] is Ff7BattlePrimaryBadBreathInitializer { Shady: true }, "Shady Breath has an unexpected release slot.");
        int draws = 0;
        for (int tick = 0; tick <= 48; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(9) == (tick < 48) && state.ImpactTargets == (tick == 40 ? mask : 0), $"Shady Breath changed owner or contact at {tick}.");
            foreach (Ff7BattlePrimaryBadBreathDraw cloud in state.Draws.Cast<Ff7BattlePrimaryBadBreathDraw>())
            {
                Check(cloud.Shady && cloud.Sprites.Length == 4 && cloud.Sprites[1] == new Ff7BattleBadBreathSprite(new(2139, -2015, 2739), 15288), "Shady Breath lost its page or changed particle order.");
                draws += cloud.Sprites.Length;
            }
            if (tick == 14)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(draws == 1488 && reads == 496 && !state.HasCallbacks, "Shady Breath changed its final packet count or random sequence.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
