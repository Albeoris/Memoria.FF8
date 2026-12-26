using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativePeacockTests
{
    public static void Run()
    {
        VerifyTimeline(1);
        VerifyTimeline(3);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") is { Length: > 0 } path)
        {
            Ff7Installation installation = Ff7Installation.Discover(path);
            NativeSceneEffectTests.CheckInstalled(installation, 0x6F, 286, 70, Age, [(121, 0x210), (125, 0x210)], sourcePan: true, prepare: Prepare, checkResult: CheckMagicLoss);
            NativeSceneEffectTests.CheckInstalled(installation, 0x6F, 286, 70, Age, [(127, 0x210)], sourceSlot: 6, sourcePan: true, prepare: Prepare, checkResult: CheckMagicLoss);
        }
    }

    private static void Prepare(Ff7BattleSnapshot initial)
    {
        initial.Actors[0] = initial.Actors[0] with { Actor = initial.Actors[0].Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
    }

    private static bool CheckMagicLoss(Ff7BattleSession battle) => battle.LastHit is { Damage.Damage: > 0 } hit && battle.Actors[0].Actor.HitPoints == 9999 && battle.Actors[0].Actor.MagicPoints == 999 - hit.Damage.Damage;

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryPeacockController>().SingleOrDefault()?.Age - 1;

    private static void VerifyTimeline(ushort targets)
    {
        int calls = 0;
        uint seed = 1;
        int Next()
        {
            calls++;
            seed = unchecked(seed * 214013 + 2531011);
            return (int)(seed >> 16) & 32767;
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), Next)
        {
            JointPoint = (actor, joint) => (actor, joint) switch
            {
                (4, 9) => new(100, -800, 300),
                (0, 0) => new(1900, -350, -2000),
                (1, 0) => new(-1900, -650, -2000),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.SchedulePeacock(new(), 4, targets, 7);
        int[] counts = new int[4];
        int targetCount = targets == 3 ? 2 : 1;
        for (int tick = 0; tick <= 100; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int contact = tick == 70 ? 1 : tick == 74 && targets == 3 ? 2 : 0;
            Check(state.HasOwner(7) == (tick < 100) && state.ImpactTargets == contact, $"Peacock changed contact or lifetime at {tick}.");
            int actor = tick == 48 ? 0 : tick == 52 && targets == 3 ? 1 : -1;
            Check(actor < 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ Sound: 411 } sound] && sound.Actor == actor, $"Peacock lost a target sound at {tick}.");
            if (tick == 15)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            Ff7BattlePrimaryPeacockDraw[] draws = state.Draws.OfType<Ff7BattlePrimaryPeacockDraw>().ToArray();
            foreach (Ff7BattlePrimaryPeacockDraw draw in draws)
            {
                counts[draw.Resource]++;
            }
            if (tick == 0)
            {
                Check(draws.Length == 0, "Peacock must defer the initial spray to the next pass.");
            }
            if (tick == 16)
            {
                Check(draws[1] is { Resource: 2, Frame: 7, Scale: 7296, Position: { X: 1512, Y: -904, Z: -1125 } }, "Peacock lost the restored 16-to-eight frame clamp.");
            }
            if (tick == 48 && targets == 1)
            {
                Check(draws[^1] is { Resource: 3, Frame: 0, Scale: 12288, Position: { X: 2440, Y: -714, Z: -1740 } }, "Peacock changed its first pink sprite pair.");
            }
        }
        Check(counts[0] == 30 * targetCount && counts[1] == 512 * targetCount && counts[2] == 512 * targetCount && counts[3] == 320 * targetCount && calls == 96 * targetCount && !state.HasCallbacks, "Peacock lost draws, random state or completion.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
