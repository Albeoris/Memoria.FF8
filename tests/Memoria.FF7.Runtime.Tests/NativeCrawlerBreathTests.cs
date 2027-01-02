using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeCrawlerBreathTests
{
    public static void Run()
    {
        int calls = 0;
        uint seed = 1;
        int Next()
        {
            calls++;
            seed = unchecked(seed * 214013 + 2531011);
            return (int)(seed >> 16) & 32767;
        }

        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), Next)
        {
            JointPoint = (actor, joint) => (actor, joint) switch
            {
                (4, 8) => new(100, -800, 300),
                (0, 0) => new(1900, -350, -2000),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleCrawlerBreath(new(), 4, 1, 7);
        int[] counts = new int[4];
        for (int tick = 0; tick <= 58; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 58) && state.ImpactTargets == (tick == 40 ? 1 : 0), $"Crawler Breath contact or owner changed at {tick}.");
            Check(tick == 40 ? state.PositionedSounds is [{ Sound: 149, Actor: 0 }] : state.PositionedSounds.Count == 0, "Crawler Breath lost the impact sound.");
            if (tick == 15)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryCrawlerBreathDraw draw in state.Draws.OfType<Ff7BattlePrimaryCrawlerBreathDraw>())
            {
                counts[draw.Resource] += draw.Resource == 3 ? draw.Flakes.Length : 1;
                if (tick == 2 && draw.Resource == 0)
                {
                    Check(draw.Basis?.Right == new Ff7BattleBraverPoint(-2005, 6149, -1569), "Crawler Breath wind basis changed.");
                }
                if (tick == 16 && draw.Resource == 3)
                {
                    Check(draw.Flakes.Length == 120 && draw.FlakePosition(draw.Flakes[0]) == new Ff7BattleParticlePoint(1428, -793, -1442), "Crawler Breath lost the restored snow spiral.");
                }
                if (tick == 34 && draw.Resource == 1)
                {
                    Check(draw.Weight == 223 && draw.Scale == 6720 && draw.Position == new Ff7BattleBraverPoint(1824, 610, -1908), "Crawler Breath ice motion or transparency changed.");
                }
                if (draw.Resource == 2 && counts[2] == 1)
                {
                    Check(tick == 37 && draw.Frame == 0 && draw.Position == new Ff7BattleBraverPoint(1825, -295, -2066), "Crawler Breath changed its first blast.");
                }
            }
        }
        Check(counts is [33, 20, 224, 3648] && calls == 346 && state.CrawlerBreath is null && !state.HasCallbacks, "Crawler Breath lost draws, random state or completion.");

        if (Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") is { Length: > 0 } path)
        {
            Ff7Installation installation = Ff7Installation.Discover(path);
            NativeSceneEffectTests.CheckInstalled(installation, 8, 176, 40, Age, [(475, 0x1BD), (476, 0x1BD), (479, 0x1BD)], sourcePan: true);
            NativeSceneEffectTests.CheckInstalled(installation, 8, 176, 40, Age, [(473, 0x1BD)], sourcePan: true, sourceSlot: 5);
            NativeSceneEffectTests.CheckInstalled(installation, 8, 176, 40, Age, [(478, 0x1BD)], sourcePan: true, sourceSlot: 7);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryCrawlerBreathController>().SingleOrDefault()?.Age - 1;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
