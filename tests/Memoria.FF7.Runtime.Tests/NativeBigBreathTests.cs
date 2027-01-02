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

    public static void CheckArtillery()
    {
        CheckSequence(0x6D);
        CheckSequence(0x45);
        if (Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") is { Length: > 0 } path)
        {
            Ff7Installation installation = Ff7Installation.Discover(path);
            NativeSceneEffectTests.CheckInstalled(installation, 0x6D, null, 40, Age, [(460, 0x19B), (462, 0x19B), (894, 0x29C)], restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 38);
            NativeSceneEffectTests.CheckInstalled(installation, 0x45, null, 40, Age, [(849, 0x32B)], restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 38);
        }
    }

    private static void CheckSequence(byte scene = 0x6E)
    {
        bool breath = scene == 0x6E;
        bool dragon = scene == 0x45;
        int duration = dragon ? 75 : 70;
        Ff7BattleBillboardBank bank = breath ? Ff7BattleBillboardBank.BigBreath : dragon ? Ff7BattleBillboardBank.DragonCannon : Ff7BattleBillboardBank.WaveArtillery;
        int tick = -1;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 4 ? selector == 8 && tick == (breath ? 4 : -1) : slot == 0 && selector == 0 && tick is -1 or >= 37 and <= 43, "Beam sampled a joint on the wrong pass.");
            return slot == 4 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 999, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState Schedule(Ff7BattlePrimaryState start) => breath
            ? Ff7BattlePrimaryEffects.ScheduleBigBreath(start, 4, 1, context, 5)
            : Ff7BattlePrimaryEffects.ScheduleWaveArtillery(start, 4, 1, context, scene, 5);
        Ff7BattlePrimaryState primary = Schedule(new());
        Ff7BattleSecondaryState secondary = new();
        int[] counts = new int[16];
        for (tick = 0; tick < duration; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < duration - 1) && primary.ImpactTargets == (tick == 40 ? 1 : 0), $"Beam changed contact or retirement at {tick}.");
            Check(primary.CameraFocusYDelta == (tick > 20 ? 16 - (tick & 1) * 32 : 0), "Beam changed its camera shake.");
            int sound = tick switch
            {
                0 when !breath => 372,
                4 when breath => 372,
                20 => breath ? 356 : 374,
                40 when !breath => 250,
                _ => -1
            };
            Check(sound < 0 ? primary.PositionedSounds.Count == 0 : primary.PositionedSounds.Single() is { FallbackPan: 64 } cue && cue.Sound == sound && cue.Actor == (tick == 40 ? -1 : 4), "Beam changed a sound cue.");
            Check(primary.UltimaBeam is null && (primary.BigBreath is null) == (breath && tick < 4), "Beam changed the wrong beam's counters or sampled the caster too early.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Beam lost its owner.");
                switch (draw)
                {
                    case Ff7BattlePrimaryUltimaBeamModelDraw { BigBreath: true } model when model.Bank == bank:
                        counts[model.Model]++;
                        if (tick == 20 && model.Model == 7)
                        {
                            Check(model.Basis.Right == new Ff7BattleBraverPoint(dragon ? (short)5120 : (short)12288, 0, 0) && model.Position == new Ff7BattleBraverPoint(383, 0, 7828), "Beam changed its first stone.");
                        }
                        if (tick == 39 && model.Model == 4)
                        {
                            Check(model.Position == new Ff7BattleBraverPoint(6777, -941, 14921) && model.Weight == 64, "Beam changed the final core position or brightness.");
                        }
                        break;
                    case Ff7BattlePrimaryUltimaBeamSpriteDraw { BigBreath: true } sprite when sprite.Bank == bank:
                        counts[sprite.Resource]++;
                        if (sprite.Resource == 11 && tick == 20)
                        {
                            Check(sprite.Scale == (sprite.Core ? 16384 : breath ? 19584 : 20352), "Beam lost one of its two light scales.");
                        }
                        break;
                    case Ff7BattlePrimaryGeyserFlashDraw pulse when !breath:
                        counts[15]++;
                        int red = Math.Min(16, Math.Min(tick - 20, 71 - tick)) * 15;
                        Check(pulse.Red == red && pulse.Green == (dragon ? red >> 1 : 0) && pulse.Blue == 0, "Artillery changed the red and orange pulses.");
                        break;
                    case Ff7BattlePrimaryUltimaBeamFlashDraw flash when breath:
                        counts[15]++;
                        Check(flash.Blue == Math.Min(16, Math.Min(tick - 20, 71 - tick)) * 15, "Beam changed its blue pulse.");
                        break;
                    default:
                        throw new InvalidDataException("Beam emitted an unknown packet.");
                }
            }
            Check(primary.SecondaryCallbacks.Count == (tick is >= 37 and <= 43 ? 1 : 0), "Beam changed its secondary allocation window.");
            foreach (Ff7BattleTimedBillboard billboard in secondary.Billboards)
            {
                Check(billboard.Bank == bank && billboard.Resource == 14, "Beam selected another beam's burst.");
                counts[14]++;
                if (tick == 39 && billboard.Frame == 1)
                {
                    Check(billboard.Position == new Ff7BattleBraverPoint(576, -277, 7404), $"Beam changed the burst motion. {billboard.Position}");
                }
            }
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            if (tick is 3 or 38)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
        }
        Check(counts.SequenceEqual([20, dragon ? 0 : 20, 20, 20, 20, dragon ? 190 : 170, 20, 20, 20, 40, 60, dragon ? 22 : 60, 0, 400, 112, 50]), $"Beam changed packet totals. {string.Join(',', counts)}");
        Check(random.Capture().CrtSeed == 0x15A13FF6 && primary.StageTransparency == 0 && primary.BigBreath is { Core: 1, Wave: 1, Blue: 15 }, "Beam changed the random stream, stage fade or counters.");
        tick = -1;
        primary = Schedule(primary);
        for (tick = 0; tick <= 4; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
        }
        Check(primary.BigBreath is { Core: 8, Wave: 8, Blue: 0 }, "Beam retained counters from the preceding cast.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
