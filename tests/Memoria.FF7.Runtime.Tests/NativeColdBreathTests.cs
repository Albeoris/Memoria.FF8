using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeColdBreathTests
{
    public static void Run()
    {
        VerifyTimeline(1);
        VerifyTimeline(3);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x3B, null, 45, Age, [(208, 0x2A4), (679, 0x37B), (876, 0x37B)]);
            NativeSceneEffectTests.CheckInstalled(installation, 0x3B, null, 45, Age, [(645, 0x37B)], sourceSlot: 6);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryColdBreathController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline(ushort targets)
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (actor, joint) => (actor, joint) switch
            {
                (4, 8) => new(-1100, -680, 1100),
                (0, 0) => new(425, -825, -721),
                (1, 0) => new(-320, -960, -1350),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleColdBreath(new(), 4, targets, owner: 7);
        int count = targets == 1 ? 1 : 2;
        int blasts = 0;
        int draws = 0;
        for (int tick = 0; tick <= 73; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < (count == 1 ? 64 : 68)), $"Cold Breath changed its owner lifetime on pass {tick}.");
            int mask = tick == 45 ? 1 : tick == 49 && count == 2 ? 2 : 0;
            Check(state.ImpactTargets == mask, $"Cold Breath changed its target order on pass {tick}.");
            Check(state.HideScene == (tick is >= 8 and < 64), $"Cold Breath changed its visibility on pass {tick}.");
            if (tick == 8 || tick == 12 && count == 2)
            {
                Check(state.PositionedSounds is [{ Sound: 176, Actor: -1, FallbackPan: 64 }], "Cold Breath changed its unpositioned cue.");
            }
            else
            {
                Check(mask == 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ Sound: 149, Actor: var actor }] && actor == mask - 1, $"Cold Breath changed its target sound on pass {tick}.");
            }
            foreach (Ff7BattleTimedBillboard blast in state.SecondaryCallbacks)
            {
                Check(blast is { Bank: Ff7BattleBillboardBank.ColdBreath, Resource: 3, Duration: 16, Age: 0 }, "Cold Breath changed its secondary animation.");
                blasts++;
            }
            Ff7BattlePrimaryColdBreathDraw[] batch = state.Draws.Cast<Ff7BattlePrimaryColdBreathDraw>().ToArray();
            draws += batch.Length;
            if (tick == 0)
            {
                Check(batch is [{ Resource: 4, Weight: 0 }, { Resource: 0, Weight: 0 }] && batch[0].Flakes[0] == new Ff7BattleColdBreathFlake(97, 34), "Cold Breath changed its first snow field.");
                Check(batch[1].Basis?.Right == new Ff7BattleBraverPoint(-18398, 0, -15404), $"Cold Breath changed the initial aimed matrix {batch[1].Basis}.");
            }
            if (tick == 4 && count == 2)
            {
                Ff7BattlePrimaryColdBreathDraw[] snow = batch.Where(draw => draw.Resource == 4).ToArray();
                Check(snow is [{ Drift: 0, Weight: 64 }, { Drift: 1, Weight: 80 }] && snow[0].Flakes == snow[1].Flakes, "Cold Breath did not share the replacement field across targets.");
            }
            if (tick == 16 && count == 1)
            {
                Ff7BattlePrimaryColdBreathDraw ice = batch.Single(draw => draw.Resource == 1);
                Check(ice.Scale == 480 && ice.Position == new Ff7BattleBraverPoint(776, -385, -1126), $"Cold Breath changed the ice step {ice.Position}.");
                Check(batch.Single(draw => draw.Resource == 2) is { Weight: 255, Position.X: -68 }, "Cold Breath changed its camera-space fog.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 17 && count == 1)
            {
                Ff7BattlePrimaryColdBreathDraw wind = batch.Single(draw => draw.Resource == 0);
                Check(wind.Basis?.Right == new Ff7BattleBraverPoint(7896, 2023, 6451), $"Cold Breath changed the restored wind matrix {wind.Basis}.");
            }
        }
        Check(random == 842 * count && blasts == 14 * count && draws == 185 * count, $"Cold Breath consumed {random} random numbers, {blasts} blasts and {draws} draws.");
        Check(state.ColdBreath is null && state.StageTransparency == 0 && !state.HasCallbacks, "Cold Breath did not release its particle field or restore the stage.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
