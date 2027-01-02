using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeDarkDragonBreathTests
{
    public static void Run()
    {
        CheckSequence();
        if (Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") is { Length: > 0 } path)
        {
            Ff7Installation installation = Ff7Installation.Discover(path);
            NativeSceneEffectTests.CheckInstalled(installation, 0x75, null, 40, Age, [(870, 0x34D), (924, 0x3BC)], maxTicks: 2048, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 9);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryDragonFangController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => 126, random.NextCrt);
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleDarkDragonBreath(new() { DragonFangDecay = 15 }, 0x13, 5);
        Ff7BattleSecondaryState secondary = new();
        Span<int> counts = stackalloc int[18];
        counts.Clear();
        int waves = 0;
        for (int tick = 0; tick < 50; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasOwner(5) == (tick < 49) && primary.ImpactTargets == (tick == 40 ? 0x13 : 0), $"Dark Dragon Breath changed contact or timing at {tick}.");
            Check(primary.CameraFocusYDelta == (tick < 30 ? ((tick & 1) == 0 ? 32 : -32) : 0), $"Dark Dragon Breath changed camera displacement at {tick}.");
            Check(tick == 0 ? primary.PositionedSounds is [{ Sound: 356, Actor: -1, FallbackPan: 64 }] : primary.PositionedSounds.Count == 0, "Dark Dragon Breath changed its centered sound.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                if (draw is Ff7BattlePrimaryDragonFangMeshDraw { DarkBreath: true } mesh)
                {
                    counts[mesh.Model]++;
                }
                else if (draw is Ff7BattlePrimaryDragonFangSpriteDraw { DarkBreath: true } sprite)
                {
                    counts[sprite.Sprite]++;
                    if (sprite.Sprite == 16)
                    {
                        Check(sprite.Frame is >= 0 and <= 6 && (tick > 0 || sprite.Frame == 6), "HAHEN1 did not clamp the native out-of-range frame.");
                    }
                }
                else
                {
                    Check(draw is Ff7BattlePrimaryGeyserFlashDraw, "Dark Dragon Breath used a foreign bank.");
                }
            }
            Ff7BattlePrimaryGeyserFlashDraw? tint = primary.Draws.OfType<Ff7BattlePrimaryGeyserFlashDraw>().SingleOrDefault();
            Check((tint is not null) == (tick is >= 12 and <= 43), "Dark Dragon Breath changed the overlay lifetime.");
            if (tick is 28 or 29 or 43)
            {
                Check(tick == 43 ? tint is { Red: 30, Green: 7, Blue: 0 } : tint is { Red: 240, Green: 60, Blue: 0 }, "Dark Dragon Breath changed the overlay peak or tail.");
            }
            Check(primary.SecondaryCallbacks.Count == (tick < 12 ? 4 : 0), "Dark Dragon Breath changed the number of wave spawns.");
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, (_, _, _) => default, _ => default, random.NextCrt);
            waves += secondary.Billboards.Count;
            Check(secondary.Billboards.All(draw => draw is { Bank: Ff7BattleBillboardBank.DarkDragonBreath, Resource: >= 18 and <= 24, Frame: 0, Age: < 12 }), "Dark Dragon Breath changed the ONPA bank or frame.");
            if (tick == 0)
            {
                Check(secondary.Billboards[0] is { Resource: 24, Velocity: { X: 21, Y: -398, Z: -25 } }, "Dark Dragon Breath changed the first wave.");
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
            if (tick == 1)
            {
                Check(secondary.Billboards[1] is { Resource: 20, Position: { X: 361, Y: -1033, Z: -32 } }, "Dark Dragon Breath changed its restored wave velocity.");
            }
            if (tick == 11)
            {
                Check(secondary.Billboards.Count == 48 && secondary.Billboards[^1] is { Resource: 20, Velocity: { X: 397, Y: 42, Z: 0 } }, "Dark Dragon Breath changed the last wave.");
                Check(primary.Draws.OfType<Ff7BattlePrimaryDragonFangMeshDraw>().Any(draw => draw is { Model: 6, Scale: 11264, Weight: 255 }), "Dragon Fang's retained decay leaked into the separate Dark Dragon bank.");
            }
        }
        Check(counts.SequenceEqual([20, 20, 30, 4, 4, 4, 4, 4, 4, 3, 3, 15, 60, 60, 15, 30, 300, 960]), "Dark Dragon Breath changed the model or sprite totals.");
        Check(waves == 576 && secondary.IsIdle && primary.DragonFangDecay == 15 && primary.StageTransparency == 0 && random.Capture().CrtSeed == 0x8EA9021B, "Dark Dragon Breath leaked a callback, random draw or stage state.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
