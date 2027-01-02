using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeDiamondFlashTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Diamond Flash. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x9B, null, 80, Age, [(980, 0x3D6), (981, 0x3D6)]);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryDiamondFlashController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: (slot, joint) => slot == 0 && joint == 9 ? new(-500, -200, 6200) : throw new InvalidOperationException())
        {
            ActorRoot = _ => new(-500, 0, 6200),
            TargetMaskCenter = _ => new(500, 0, 7400)
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleDiamondFlash(new(), 0, 0x10, context, 5);
        Ff7BattleSecondaryState secondary = new();
        int[] counts = new int[21];
        for (int tick = 0; tick <= 99; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 99) && primary.ImpactTargets == (tick == 80 ? 0x10 : 0), $"Diamond Flash changed timing at {tick}.");
            if (tick is 0 or 30 or 70 or 80)
            {
                var sound = primary.PositionedSounds.Single();
                int expected = tick switch
                {
                    0 => 680,
                    30 => 302,
                    70 => 374,
                    _ => 0
                };
                Check(sound.Sound == expected && sound.Channel == (tick is 30 or 80 ? 2 : 1) && (tick == 80 ? sound.FallbackPan == 0 : sound.Point is { Y: 0, Z: 6200 }), "Diamond Flash changed the source sounds.");
            }
            if (tick is 19 or 88 or 99)
            {
                Check(primary.StageTransparency == (tick == 99 ? 0 : 3583), $"Diamond Flash changed stage opacity on {tick}. {primary.StageTransparency}");
            }
            foreach (var draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Diamond Flash lost its resource owner.");
                if (draw is Ff7BattlePrimaryDiamondFlashModelDraw model)
                {
                    if (++counts[model.Model] == 1)
                    {
                        bool first = model.Model switch
                        {
                            1 => tick == 0 && model.Position is { X: -90, Y: 3454, Z: 7773 },
                            3 => tick == 10 && model.Position is { X: -777, Y: 964, Z: 14108 } && model.Basis.Right is { X: 23898, Y: 5712, Z: 0 },
                            7 => tick == 30 && model.Position is { X: -502, Y: 399, Z: 6200 } && model.Basis.Right is { X: -2565, Y: 0, Z: -3192 },
                            10 => tick == 60 && model.Basis.Right is { X: 14157, Y: 0, Z: -11794 },
                            15 => tick == 63 && model.Position is { X: 216, Y: -630, Z: 7060 },
                            _ => true
                        };
                        Check(first, $"Diamond Flash changed model {model.Model} on {tick}. {model}");
                    }
                }
                else if (draw is Ff7BattlePrimaryDiamondFlashSpriteDraw sprite)
                {
                    if (++counts[sprite.Resource] == 1 && sprite.Resource == 16)
                    {
                        Check(tick == 40 && sprite.Position is { X: 1141, Y: -387, Z: 7300 }, $"Diamond Flash changed the first smoke. {sprite}");
                    }
                }
                else
                {
                    counts[20]++;
                    Check(draw is Ff7BattlePrimaryMindblowPulseDraw && tick >= 70, "Diamond Flash emitted an unexpected packet.");
                }
            }
            foreach (var burst in secondary.Billboards)
            {
                Check(burst is { Bank: Ff7BattleBillboardBank.DiamondFlash, Resource: 18 }, "Diamond Flash selected the wrong secondary sprite.");
                if (++counts[18] == 1)
                {
                    Check(tick == 36 && burst.Position is { X: 223, Y: -37, Z: 7285 }, $"Diamond Flash changed the first burst. {burst}");
                }
            }
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            if (tick is 26 or 44 or 64)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
        }
        Check(counts.SequenceEqual([60, 300, 80, 900, 199, 199, 199, 212, 212, 212, 6, 6, 6, 20, 20, 102, 140, 496, 720, 6, 30]) && random.Capture().CrtSeed == 0x976AD713, $"Diamond Flash changed packet counts or random stream. {string.Join(',', counts)}");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
