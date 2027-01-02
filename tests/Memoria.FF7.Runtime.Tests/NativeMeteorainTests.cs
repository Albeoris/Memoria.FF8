using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeMeteorainTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleMeteorain(new(), 0, [4, 4, 4, 4, 4, 4], context);
        int[] counts = new int[10];
        List<int> bursts = [];
        for (int tick = 0; tick <= 82; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(0) == (tick < 82), $"Meteorain lifetime changed at {tick}.");
            int row = tick is >= 51 and <= 66 && tick % 3 == 0 ? (tick - 51) / 3 : -1;
            Check(row < 0 ? state.TargetReactions.Count == 0 : state.TargetReactions is [{ Target: 4 } reaction] && reaction.Row == row, $"Meteorain damage row changed at {tick}.");
            foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds)
            {
                if (sound.Sound == 250)
                {
                    bursts.Add(tick);
                }
                else
                {
                    Check((sound.Sound, sound.Channel, tick) is (539, 1, 1) or (48, 2, 25) or (392, 1, 28), $"Meteorain sound changed at {tick}.");
                }
            }
            if (tick == 75)
            {
                Check(state.StageTransparency == 0 && state.SoundReleases is [{ Sound: 48 }, { Sound: 392 }, { Sound: 250 }], "Meteorain did not restore the stage or release the sound bank.");
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryMeteorainDraw layer:
                        if (layer.Flares is { } flares)
                        {
                            for (int i = 0; i < flares.Length; i++)
                            {
                                if ((uint)(layer.Frame - i / 2) < 8)
                                {
                                    counts[0]++;
                                }
                            }
                        }
                        else
                        {
                            counts[layer.Resource]++;
                        }
                        if (layer.Resource == 6 && tick == 44)
                        {
                            Check(layer.Point == new Ff7BattleCometPoint(125, -700, 900), "Meteorain lost the flight anchor.");
                        }
                        break;
                    case Ff7BattlePrimaryCometSparkDraw:
                        counts[9]++;
                        break;
                }
            }
            if (tick == 51)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(random.Capture().CrtSeed == 0xE7A6ACDD && counts.SequenceEqual([576, 102, 102, 78, 28, 36, 36, 21, 64, 180]) && bursts.SequenceEqual([49, 50, 51, 52, 53, 53]), $"Meteorain layer totals {string.Join(',', counts)}, bursts {string.Join(',', bursts)} or seed {random.Capture().CrtSeed:X8} changed.");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled();
        }
    }

    private static void CheckInstalled()
    {
        int start = -1;
        int previous = -1;
        int rows = 0;
        InstalledBattleCatalogTests.CheckLimit(0x84, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previous)
            {
                return;
            }
            previous = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryMeteorainController>().FirstOrDefault() is { Age: 1 })
            {
                start = state.Tick;
            }
            if (start >= 0 && state.TargetReactions is [{ Row: { } row }])
            {
                Check(row == rows && state.Tick == start + 51 + rows * 3, "Meteorain lost the order of the installed damage rows.");
                rows++;
            }
        });
        Check(rows == 6, $"Meteorain produced {rows} installed damage rows.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
