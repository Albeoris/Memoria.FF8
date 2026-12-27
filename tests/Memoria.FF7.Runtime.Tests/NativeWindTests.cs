using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeWindTests
{
    public static void Run()
    {
        CheckSequence(false, 0x8EDDCABE, 0x05EFCB68, 0x8AAE69A0);
        CheckSequence(true, 0x82A9C89D, 0xC5A80426, 0x6768E905);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII wind effects. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        NativeSharedEffectTests.CheckItem(0x30, 362, 55, Age, (_, state, age) =>
        {
            if (age == 2)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryWindCloudDraw>().Count() == 1, "Bird Wing did not start its cloud.");
            }
        }, finish: (battle, _, targets) =>
        {
            foreach (Ff7BattleActorState actor in battle.Actors)
            {
                if ((targets & 1 << actor.Actor.Slot) != 0)
                {
                    Check(actor.Actor.HitPoints < 200000, "Bird Wing did not damage its target.");
                }
            }
        });
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x56, 362, 55, Age, [(66, 0x1C1), (67, 0x1C1)]);
        NativeSceneEffectTests.CheckInstalled(installation, 0x56, 362, 55, Age, [(868, 0x31E)], checkResult: battle => battle.LastHit is { AttackId: 0x31E, Target: 0, Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999, sourceSlot: 5);
        NativeSceneEffectTests.CheckInstalled(installation, 0x55, 362, 55, Age, [(186, 0x24A), (187, 0x24A)]);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryWindController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence(bool moving, uint seed, uint clouds, uint spirals)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt) { TargetMaskCenter = _ => new(125, 0, 900) };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleWind(new(), 0x12, moving);
        int cloudCount = 0;
        int spiralCount = 0;
        uint cloudPath = 0;
        uint spiralPath = 0;
        for (int tick = 0; tick <= 61; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 61), $"Wind released at the wrong tick {tick}.");
            Check(state.ImpactTargets == (tick == 55 ? 0x12 : 0), $"Unexpected wind impact at {tick}.");
            if (tick is 5 or 48 or 55 or 60)
            {
                int expected = tick switch { 5 => 1280, 48 => 2048, 55 => 858, _ => 0 };
                Check(state.StageTransparency == expected, $"Unexpected wind fade at {tick}.");
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                if (draw is Ff7BattlePrimaryWindCloudDraw cloud)
                {
                    Accumulate(ref cloudPath, tick, cloud.Frame, cloud.Sprites.A);
                    Accumulate(ref cloudPath, tick, cloud.Frame, cloud.Sprites.B);
                    Accumulate(ref cloudPath, tick, cloud.Frame, cloud.Sprites.C);
                    Accumulate(ref cloudPath, tick, cloud.Frame, cloud.Sprites.D);
                    cloudCount += 4;
                }
                else if (draw is Ff7BattlePrimaryWindSpiralDraw spiral)
                {
                    if (!moving && spiralCount == 1573)
                    {
                        Check(tick == 55 && spiral.Frame == 6 && spiral.Sprite == new Ff7BattleCloudSprite(-656, -3978, 1616, 9621), "Stationary wind lost the full-precision cosine before the spiral was projected.");
                    }
                    Accumulate(ref spiralPath, tick, spiral.Frame, spiral.Sprite);
                    spiralCount++;
                }
            }
        }
        Check(random.Capture().CrtSeed == seed && cloudCount == 2064 && spiralCount == 1620, "Wind changed the native sample count or packet lifetime.");
        Check(cloudPath == clouds && spiralPath == spirals, $"Wind path mismatch (moving={moving}), cloud {cloudPath:X8}, spiral {spiralPath:X8}.");
    }

    private static void Accumulate(ref uint path, int tick, int frame, Ff7BattleCloudSprite sprite)
    {
        unchecked
        {
            path = path * 31 + (uint)tick;
            path = path * 31 + (uint)frame;
            path = path * 31 + (uint)sprite.X;
            path = path * 31 + (uint)sprite.Y;
            path = path * 31 + (uint)sprite.Z;
            path = path * 31 + (uint)sprite.Scale;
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
