using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeWLaserTests
{
    public static void Run()
    {
        VerifyTimeline();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x5B, 58, 10, Age, [(460, 0x196), (488, 0x36E)], sourcePan: true);
            NativeSceneEffectTests.CheckInstalled(installation, 0x5B, 58, 10, Age, [(532, 0x203)], sourcePan: true, sourceSlot: 6);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryWLaserController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline()
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (actor, index) => (actor, index) switch
            {
                (4, 6) => new(-1100, -680, 1100),
                (4, 7) => new(-710, -730, 1270),
                (0, 0) => new(425, -825, -721),
                (1, 0) => new(-320, -960, -1350),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleWLaser(new(), 4, 3, owner: 7);
        int draws = 0;
        int bursts = 0;
        for (int tick = 0; tick <= 38; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 38), $"W-Laser changed owner lifetime on pass {tick}.");
            int mask = tick == 10 ? 1 : tick == 14 ? 2 : 0;
            Check(state.ImpactTargets == mask, $"W-Laser changed target contact order on pass {tick}.");
            Check(mask == 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ Sound: 250, Actor: var slot }] && slot == mask - 1, $"W-Laser changed its target sound on pass {tick}.");
            draws += state.Draws.Count;
            foreach (Ff7BattleTimedBillboard billboard in state.SecondaryCallbacks)
            {
                Check(billboard.Bank == Ff7BattleBillboardBank.WLaser && billboard.Duration == (billboard.Resource == 1 ? 3 : billboard.Resource == 2 ? 6 : 16), "W-Laser changed its secondary animation.");
                bursts++;
            }
            if (tick == 0)
            {
                Check(state.Draws is [Ff7BattlePrimaryWLaserDraw { Origin.X: -1100 }, Ff7BattlePrimaryWLaserDraw { Origin.X: -710 }], "W-Laser changed the order of its muzzle selectors.");
                Ff7BattlePrimaryWLaserDraw first = (Ff7BattlePrimaryWLaserDraw)state.Draws[0];
                Check(first.Basis.Right == new Ff7BattleBraverPoint(3121, -296, -3727) && first.Basis.Up == new Ff7BattleBraverPoint(636, 16352, -760), $"W-Laser changed the direction basis {first.Basis}.");
            }
            if (tick == 4)
            {
                Check(state.SecondaryCallbacks is [Ff7BattleTimedBillboard { Resource: 1, Position: { X: 122, Y: -1031, Z: -830 } }], "W-Laser changed the first target scatter.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 8)
            {
                Check(state.SecondaryCallbacks is [Ff7BattleTimedBillboard { Resource: 2 }, Ff7BattleTimedBillboard { Resource: 3, Position: { X: 177, Y: -976, Z: -775 } }, Ff7BattleTimedBillboard { Resource: 1 }], "W-Laser changed its secondary dispatch order.");
            }
        }
        Check(random == 120 && draws == 32 && bursts == 40, $"W-Laser consumed {random} draws, with {draws} beams and {bursts} sprites.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
