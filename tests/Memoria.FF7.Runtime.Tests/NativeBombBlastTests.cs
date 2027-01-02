using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeBombBlastTests
{
    public static void Run()
    {
        VerifyTimeline();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x43, 318, 40, Age, [(500, 0x1EA), (513, 0x1EA), (720, 0x1EA)], sourcePan: true, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 18);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryBombBlastController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline()
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (actor, index) => (actor, index) == (4, 0) ? new(-1100, -680, 1100) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBombBlast(new(), 4, 1, owner: 7);
        Ff7BattleSecondaryState secondary = new();
        int[] counts = new int[11];
        for (int tick = 0; tick <= 60; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException());
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 53), $"Bomb Blast changed owner lifetime on pass {tick}.");
            Check(state.ImpactTargets == (tick == 40 ? 1 : 0), $"Bomb Blast changed target contact on pass {tick}.");
            Check(tick == 15 ? state.PositionedSounds is [{ Actor: 4, Sound: 152 }] : state.PositionedSounds.Count == 0, $"Bomb Blast changed the secondary sound on pass {tick}.");
            Check(state.SecondaryCallbacks.Count == (tick == 15 ? 24 : 0), $"Bomb Blast changed the debris launch on pass {tick}.");
            foreach (Ff7BattlePrimaryBombBlastDraw draw in state.Draws)
            {
                counts[draw.Resource]++;
            }
            foreach (Ff7BattleTimedBillboard billboard in secondary.Billboards)
            {
                Check(billboard.Bank == Ff7BattleBillboardBank.BombBlast && billboard.IsValid, "Bomb Blast emitted invalid debris.");
                counts[billboard.Resource]++;
            }
            if (tick == 0)
            {
                Check(state.Draws is [Ff7BattlePrimaryBombBlastDraw { Resource: 1, Position: { X: -1603, Y: -1086, Z: 791 }, Scale: 8192 }], "Bomb Blast changed the first sprite.");
            }
            if (tick == 15)
            {
                Check(state.SecondaryCallbacks[0] is Ff7BattleTimedBillboard { Resource: 8, Position: { X: -983, Y: 0, Z: 914 }, Velocity: { X: 170, Y: -320, Z: -105 }, FixedFrame: 2 }, $"Bomb Blast changed the first fragment {state.SecondaryCallbacks[0]}.");
                Check(state.SecondaryCallbacks[13] is Ff7BattleTimedBillboard { Resource: 9, Velocity: { X: 84, Y: -178, Z: -35 }, Basis.Right: { X: 3353, Y: 1897, Z: -1389 } }, $"Bomb Blast changed the second spark {state.SecondaryCallbacks[13]}.");
                secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, state.SecondaryCallbacks);
            }
            if (tick == 17)
            {
                Check(secondary.Billboards[0] is { Frame: 2, Roll: 512, Position: { X: -813, Y: -320, Z: 809 }, Velocity.Y: -300 }, "Bomb Blast changed the first fragment movement.");
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 20)
            {
                Check(state.StageTransparency == 4095 && state.Draws.Any(draw => draw is Ff7BattlePrimaryBombBlastDraw { Resource: 0, Position: { X: -1100, Y: 0, Z: 2300 }, Basis.Right: { X: 12298, Y: 0, Z: -5092 }, Weight: 224 }), "Bomb Blast changed the first mesh or stage fade.");
            }
        }
        Check(state.StageTransparency == 0 && !state.HasCallbacks, "Bomb Blast retained the stage fade after retirement.");
        Check(random == 350 && counts is [90, 180, 0, 0, 0, 88, 640, 88, 180, 96, 480], $"Bomb Blast consumed {random} draws, with layers {string.Join(',', counts)}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
