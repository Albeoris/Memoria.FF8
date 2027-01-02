using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunNeoBahamut()
    {
        int calls = 0;
        var random = new Ff7BattleRng(new byte[3988], new(new byte[8]));
        int Next()
        {
            calls++;
            return random.NextCrt();
        }
        Ff7BattleParticlePoint[] rim = [new(0, -4, 750), new(500, -4, 0), new(-500, -4, 0)];
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, Next)
        {
            NeoBahamutRim = () => rim
        };
        var effects = Ff7BattlePrimaryEffects.ScheduleNeoBahamut(new(), 0, 0, 0);
        int[] counts = new int[21];
        int terrain = 0;
        int sky = 0;
        int horizon = 0;
        foreach (var (end, expected) in new[] { (24, 48), (50, 921), (169, 1426), (429, 1742), (489, 1990), (519, 2858), (565, 3298) })
        {
            while (effects.Tick < end)
            {
                int frame = effects.Tick + 1;
                effects = Ff7BattlePrimaryEffects.Advance(effects, context);
                foreach (var draw in effects.Draws)
                {
                    if (draw is Ff7BattlePrimaryNeoBahamutDraw model)
                    {
                        counts[model.Resource]++;
                    }
                    if (draw is Ff7BattlePrimaryNeoBahamutTerrainDraw ground)
                    {
                        terrain++;
                        Check(ground.Frame == frame - 25 && ground.Fragments.Length == (frame < 490 ? 0 : 434), $"Neo Bahamut ground lost its phase at {frame}.");
                        Check((ground.Sky is not null) == (frame is >= 170 and < 540), $"Neo Bahamut sky lifetime changed at {frame}.");
                        if (ground.Sky is { } color)
                        {
                            sky++;
                            if (color.Glow is not null)
                            {
                                horizon++;
                            }
                            Ff7BattleNeoSky expectedSky = frame switch
                            {
                                409 => new(20, 80, 159),
                                429 => new(9, 34, 68),
                                430 => new(8, 32, 64),
                                437 => new(19, 77, 153),
                                444 => new(30, 122, 242),
                                >= 520 => new(32, 128, null),
                                <= 388 or >= 445 => new(32, 128, 255),
                                _ => color
                            };
                            Check(color == expectedSky, $"Neo Bahamut lost the sky transition at {frame}. Expected {expectedSky}, received {color}.");
                        }
                    }
                }
                if (frame is 35 or 408 or 500 or 521)
                {
                    effects = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(effects))!;
                }
            }
            Check(calls == expected, $"Neo Bahamut consumed {calls} random samples by {end}, expected {expected}.");
            if (end is 169 or 519 or 565)
            {
                int stones = end == 169 ? 1370 : end == 519 ? 2570 : 4245;
                Check(counts[5..11].Sum() == stones, $"Neo Bahamut stone count at {end} changed to {string.Join(',', counts[5..11])}.");
            }
        }
        Check(terrain == 540 && counts[..5] is [109, 62, 30, 275, 100] && counts[11..20] is [170, 170, 260, 45, 80, 300, 1320, 128, 300], $"Neo Bahamut terrain {terrain} and layers {string.Join(',', counts)}.");
        Check(sky == 370 && horizon == 350, $"Neo Bahamut retained the background for {sky} passes and the horizon for {horizon}.");
        Check(random.Capture().CrtSeed == 0x5B9F12E3 && !effects.HasCallbacks && !effects.HideScene, "Neo Bahamut exit changed.");
        int last = -1;
        if (CheckSummonLayers(0x43, battle =>
        {
            if (battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryNeoBahamut>().FirstOrDefault() is { } controller)
            {
                last = controller.Age - 1;
                Check(controller.Actors.Length == (last < 24 ? 0 : 2), $"Neo Bahamut lost an actor at {last}.");
            }
        }))
        {
            Check(last == 564, $"Neo Bahamut ended at {last}.");
        }
    }
}
