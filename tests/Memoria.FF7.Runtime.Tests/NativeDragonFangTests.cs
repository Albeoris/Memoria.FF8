using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeDragonFangTests
{
    public static void Run()
    {
        CheckSequence();
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Dragon Fang. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
        NativeSharedEffectTests.CheckItem(0x3C, 371, 60, Age, CheckItem, fixedPan: 64);
        NativeSceneEffectTests.CheckInstalled(installation, 0x6A, 371, 60, Age, [(740, 0x2C3), (740, 0x2C4), (714, 0x2B9)], fixedPan: 64);
        NativeSceneEffectTests.CheckInstalled(installation, 0x6A, 371, 60, Age, [(740, 0x2CA), (740, 0x2CB)], sourceSlot: 5, fixedPan: 64);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryDragonFangController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckItem(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 20)
        {
            Check(state.PositionedSounds.Single() is { Sound: 356, Actor: -1, FallbackPan: 64 }, "Dragon Fang did not play its secondary sound at center.");
        }
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt);
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleDragonFang(new(), 0x10);
        Ff7BattleSecondaryState secondary = new();
        Span<int> counts = stackalloc int[21];
        counts.Clear();
        int arcs = 0;
        for (int tick = 0; tick <= 69; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 69), $"Dragon Fang release changed at {tick}.");
            Check(primary.ImpactTargets == (tick == 60 ? 0x10 : 0), $"Wrong Dragon Fang impact at {tick}.");
            Check(primary.CameraFocusYDelta == (tick is >= 20 and < 50 ? ((tick & 1) == 0 ? 32 : -32) : 0), $"Dragon Fang shake at {tick}.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                counts[draw is Ff7BattlePrimaryDragonFangMeshDraw model ? model.Model : ((Ff7BattlePrimaryDragonFangSpriteDraw)draw).Sprite]++;
            }
            Check(primary.SecondaryCallbacks.Count == (tick is < 8 or >= 20 and < 32 ? 1 : 0), $"Wrong arc count at {tick}.");
            if (tick is 0 or 7 or 20 or 31)
            {
                Ff7BattleTimedBillboard arc = (Ff7BattleTimedBillboard)primary.SecondaryCallbacks.Single();
                Check(tick switch
                {
                    0 => arc is { Position: { X: -2959, Z: -2533 }, Resource: 21 },
                    7 => arc is { Position: { X: -396, Z: 902 }, Resource: 22 },
                    20 => arc is { Roll: 672, Resource: 23 },
                    31 => arc is { Roll: 3047, Resource: 24 },
                    _ => false
                }, $"Wrong Dragon Fang arc at {tick}.");
            }
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => default, _ => default, random.NextCrt);
            arcs += secondary.Billboards.Count;
            if (tick < 28)
            {
                Check(secondary.Billboards[0].Frame == (tick < 14 ? tick : tick - 12), "Dragon Fang skipped the second arc cycle.");
            }
        }
        Check(counts.SequenceEqual([20, 20, 30, 4, 4, 4, 4, 4, 4, 3, 3, 15, 45, 45, 45, 224, 224, 300, 960, 30, 224]), "Incorrect Dragon Fang layer totals.");
        Check(arcs == 392 && secondary.IsIdle && primary.DragonFangDecay == 15 && primary.StageTransparency == 0 && random.Capture().CrtSeed == 0x5005D03B, "Dragon Fang lost an arc or changed its final state.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
