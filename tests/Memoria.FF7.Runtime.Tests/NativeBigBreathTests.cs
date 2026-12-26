using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBigBreathTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Big Breath. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x6E, null, 40, Age, [(888, 0x338), (889, 0x338), (893, 0x338), (895, 0x338), (902, 0x338)], restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 38);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryUltimaBeamController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence()
    {
        int tick = -1;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 4 ? selector == 8 && tick == 4 : slot == 0 && selector == 0 && tick is -1 or >= 37 and <= 43, "Big Breath sampled a joint on the wrong pass.");
            return slot == 4 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleBigBreath(new(), 4, 1, context, 5);
        Ff7BattleSecondaryState secondary = new();
        int[] counts = new int[16];
        for (tick = 0; tick < 70; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 69) && primary.ImpactTargets == (tick == 40 ? 1 : 0), $"Big Breath changed contact or retirement at {tick}.");
            Check(primary.CameraFocusYDelta == (tick > 20 ? 16 - (tick & 1) * 32 : 0), "Big Breath changed its camera shake.");
            int sound = tick switch { 4 => 372, 20 => 356, _ => -1 };
            Check(sound < 0 ? primary.PositionedSounds.Count == 0 : primary.PositionedSounds.Single() is { Actor: 4, FallbackPan: 64 } cue && cue.Sound == sound, "Big Breath changed a sound cue.");
            Check(primary.UltimaBeam is null && (primary.BigBreath is null) == (tick < 4), "Big Breath changed the wrong beam's counters or sampled the caster too early.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Big Breath lost its owner.");
                switch (draw)
                {
                    case Ff7BattlePrimaryUltimaBeamModelDraw { BigBreath: true } model:
                        counts[model.Model]++;
                        if (tick == 20 && model.Model == 7)
                        {
                            Check(model.Basis.Right == new Ff7BattleBraverPoint(12288, 0, 0) && model.Position == new Ff7BattleBraverPoint(383, 0, 7828), "Big Breath changed its first stone.");
                        }
                        if (tick == 39 && model.Model == 4)
                        {
                            Check(model.Position == new Ff7BattleBraverPoint(6777, -941, 14921) && model.Weight == 64, "Big Breath changed the final core position or brightness.");
                        }
                        break;
                    case Ff7BattlePrimaryUltimaBeamSpriteDraw { BigBreath: true } sprite:
                        counts[sprite.Resource]++;
                        if (sprite.Resource == 11 && tick == 20)
                        {
                            Check(sprite.Scale == (sprite.Core ? 16384 : 19584), "Big Breath lost one of its two light scales.");
                        }
                        break;
                    case Ff7BattlePrimaryUltimaBeamFlashDraw flash:
                        counts[15]++;
                        Check(flash.Blue == Math.Min(16, Math.Min(tick - 20, 71 - tick)) * 15, "Big Breath changed its blue pulse.");
                        break;
                    default:
                        throw new InvalidDataException("Big Breath emitted an unknown packet.");
                }
            }
            Check(primary.SecondaryCallbacks.Count == (tick is >= 37 and <= 43 ? 1 : 0), "Big Breath changed its secondary allocation window.");
            foreach (Ff7BattleTimedBillboard billboard in secondary.Billboards)
            {
                Check(billboard is { Bank: Ff7BattleBillboardBank.BigBreath, Resource: 14 }, "Big Breath selected another beam's burst.");
                counts[14]++;
                if (tick == 39 && billboard.Frame == 1)
                {
                    Check(billboard.Position == new Ff7BattleBraverPoint(576, -277, 7404), $"Big Breath changed the burst motion. {billboard.Position}");
                }
            }
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            if (tick is 3 or 38)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
        }
        Check(counts.SequenceEqual([20, 20, 20, 20, 20, 170, 20, 20, 20, 40, 60, 60, 0, 400, 112, 50]), $"Big Breath changed packet totals. {string.Join(',', counts)}");
        Check(random.Capture().CrtSeed == 0x15A13FF6 && primary.StageTransparency == 0 && primary.BigBreath is { Core: 1, Wave: 1, Blue: 15 }, "Big Breath changed the random stream, stage fade or counters.");
        tick = -1;
        primary = Ff7BattlePrimaryEffects.ScheduleBigBreath(primary, 4, 1, context, 5);
        for (tick = 0; tick <= 4; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
        }
        Check(primary.BigBreath is { Core: 8, Wave: 8, Blue: 0 }, "Big Breath retained counters from the preceding cast.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
