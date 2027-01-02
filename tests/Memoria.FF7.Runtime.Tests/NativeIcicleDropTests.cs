using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeIcicleDropTests
{
    public static void Run()
    {
        VerifyTimeline();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x4E, 366, 30, Age, [(644, 0x27A)], sourcePan: true);
            NativeSceneEffectTests.CheckInstalled(installation, 0x4E, 366, 30, Age, [(716, 0x2A9)], sourcePan: true, sourceSlot: 8);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryIcicleDropController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline()
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (actor, index) => (actor, index) switch
            {
                (4, 0) => new(-1100, -680, 1100),
                (0, 0) => new(425, -825, -721),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleIcicleDrop(new(), 4, 1, owner: 7);
        Ff7BattleSecondaryState secondary = new();
        int models = 0;
        int sprites = 0;
        int shards = 0;
        for (int tick = 0; tick <= 54; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException());
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 45), $"Icicle Drop changed the release callback on pass {tick}.");
            Check(state.ImpactTargets == (tick == 30 ? 1 : 0), $"Icicle Drop changed the contact on pass {tick}.");
            Check(state.StageBlue == 64 && state.StageRed == 0 && state.StageGreen == 0, "Icicle Drop lost its stage tint.");
            Check(tick is >= 10 and <= 13 ? state.SecondaryCallbacks is [Ff7BattleTimedBillboard { Resource: 5 }, Ff7BattleTimedBillboard { Resource: 6 }] : state.SecondaryCallbacks.Count == 0, $"Icicle Drop changed the debris on pass {tick}.");
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, state.SecondaryCallbacks);
            models += state.Draws.Count(draw => draw is Ff7BattlePrimaryIcicleDropDraw { Resource: < 4 });
            sprites += state.Draws.Count(draw => draw is Ff7BattlePrimaryIcicleDropDraw { Resource: 4 });
            shards += secondary.Billboards.Count;
            if (tick == 0)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryIcicleDropDraw { Resource: 0, Position: { X: 919, Y: -3194, Z: -647 }, Basis.Right: { X: 4050, Y: 0, Z: -607 } }, "Icicle Drop changed the first stone.");
            }
            if (tick == 10)
            {
                Check(state.Draws[6] is Ff7BattlePrimaryIcicleDropDraw { Resource: 4, Position: { X: 97, Y: 0, Z: -493 } }, "Icicle Drop changed the first explosion.");
                Check(state.SecondaryCallbacks[0] is Ff7BattleTimedBillboard { Position: { X: 25, Y: 0, Z: -717 }, Velocity: { X: -100, Y: -434, Z: 1 } }, "Icicle Drop changed the first crystal.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
            if (tick == 12)
            {
                Check(secondary.Billboards[0] is { Frame: 0, Roll: 256, Position: { X: -75, Y: -394, Z: -716 } }, "Icicle Drop changed the order of gravity and movement.");
            }
            if (tick == 15)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryIcicleDropDraw { Position.Y: 556, Basis.Up: { X: 286, Y: 3612, Z: 1909 } }, "Icicle Drop lost the resting spin.");
                Check(state.Draws[5] is Ff7BattlePrimaryIcicleDropDraw { Resource: 3, Weight: 170, Basis.Right.X: 10000 }, "Icicle Drop changed the ring fade or scale.");
            }
        }
        Check(state.StageTransparency == 0 && !state.HasCallbacks, "Icicle Drop did not restore the stage.");
        Check(random == 48 && models == 140 && sprites == 128 && shards == 160, $"Icicle Drop consumed {random} draws, with {models} models, {sprites} sprites and {shards} crystals.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
