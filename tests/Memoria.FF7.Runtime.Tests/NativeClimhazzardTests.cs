using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;

internal static class NativeClimhazzardTests
{
    public static void Run()
    {
        int tick = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 120, () => throw new InvalidOperationException(), WeaponPoint: (_, point) => new Vector3(tick * 100, -300, point.Z));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleClimhazzard(new(), 0, 0x30, 17);
        int segments = 0;
        int sparks = 0;
        for (; tick < 80; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 79) && state.ImpactTargets == (tick == 79 ? 0x30 : 0), $"Climhazzard timing changed at {tick}.");
            Check(tick switch
            {
                37 => state.PositionedSounds is [{ Sound: 18, Point: { X: 3700, Y: -300, Z: -500 } }],
                59 => state.PositionedSounds is [{ Sound: 27, Actor: 0 }],
                _ => state.PositionedSounds.Count == 0
            }, $"Climhazzard sound changed at {tick}.");
            int flash = 0;
            foreach (Ff7BattlePrimaryDraw packet in state.Draws)
            {
                switch (packet)
                {
                    case Ff7BattlePrimaryMindblowPulseDraw pulse:
                        flash = pulse.Brightness;
                        break;
                    case Ff7BattlePrimaryClimhazzardSparkDraw spark:
                        Check(tick == 37 + sparks && spark.Frame == sparks && spark.Position == new Ff7BattleBraverPoint(3700, -300, -500), "Climhazzard spark did not stay at the weapon contact point.");
                        sparks++;
                        break;
                    case Ff7BattlePrimaryClimhazzardSegmentDraw segment:
                        Check(segment.From.Base.X == tick * 100 - 25 * (segment.Fade + 1) && segment.To.Base.X - segment.From.Base.X == 25 && segment.To.Tip.Z == -1000, "Climhazzard substep changed.");
                        segments++;
                        break;
                }
            }
            Check(flash == (tick is >= 36 and < 41 ? 255 - 51 * (tick - 36) : 0), "Climhazzard overlay changed.");
            if (tick == 63)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(segments == 560 && sparks == 6, "Climhazzard did not finish its weapon trail.");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            int previous = -1;
            int start = -1;
            int hit = -1;
            int drawn = 0;
            InstalledBattleCatalogTests.CheckLimit(0x83, battle =>
            {
                if (battle.PrimaryEffects is not { } primary || primary.Tick == previous)
                {
                    return;
                }
                previous = primary.Tick;
                if (primary.Slots.OfType<Ff7BattlePrimaryClimhazzardController>().FirstOrDefault() is { Age: 1 })
                {
                    start = previous;
                }
                if (start >= 0 && primary.ImpactTargets != 0)
                {
                    hit = previous;
                }
                drawn += primary.Draws.OfType<Ff7BattlePrimaryClimhazzardSegmentDraw>().Count();
            });
            Check(start >= 0 && hit == start + 79 && drawn == 560, $"Installed Climhazzard produced {drawn} segments with start {start} and hit {hit}.");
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
