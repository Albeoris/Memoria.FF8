using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeBigBrawlTests
{
    public static void Run()
    {
        CheckSequence();
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Big Brawl. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        int lastTick = -1;
        int contacts = 0;
        int draws = 0;
        InstalledBattleCatalogTests.CheckLimit(0xA1, battle =>
        {
            if (battle.PrimaryEffects is not { } primary || primary.Tick == lastTick)
            {
                return;
            }
            lastTick = primary.Tick;
            draws += primary.Draws.OfType<Ff7BattlePrimaryBigBrawlDraw>().Count();
            if (primary.Slots.OfType<Ff7BattlePrimaryBigBrawlController>().SingleOrDefault() is not { } controller || primary.ActorWrites.SingleOrDefault(write => write.WorldYaw.HasValue) is not { } point)
            {
                return;
            }
            Check(primary.TargetReactions is [{ } cue] && cue.Row == contacts && controller.Rows[contacts] == cue.Target && primary.PositionedSounds is [{ Sound: 346 } sound] && sound.Actor == cue.Target, "Big Brawl changed its indexed row, sound or target.");
            var placement = battle.VisualPlacement(controller.Source);
            Check(placement.Position == new Vector3(point.WorldX!.Value, point.WorldY!.Value, point.WorldZ!.Value) && placement.Yaw == point.WorldYaw, "The Big Brawl attacker stayed at its previous position.");
            contacts++;
        });
        Check(contacts == 8 && draws == 1920, $"Big Brawl did not complete through the installed animation. Contacts {contacts}, smoke {draws}.");
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 actor = default;
        Vector3 target = new(500, 0, 7400);
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 510, random.NextCrt) { ActorRoot = slot => slot == 0 ? actor : target };
        Ff7BattlePrimaryState state = new();
        CheckStrikeCycle(true);
        Check(random.Capture().CrtSeed == 0xE41B06C9, "Big Brawl changed the first CRT sequence.");
        state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        CheckStrikeCycle(false);
        Check(random.Capture().CrtSeed == 0xC6D42529, "Big Brawl replayed its spent row counter.");

        void CheckStrikeCycle(bool first)
        {
            state = Ff7BattlePrimaryEffects.ScheduleBigBrawl(state, 0, target, [4, 4, 4, 4, 4, 4, 4, 4]);
            ReadOnlySpan<int> strikes = [31, 35, 41, 46, 52, 57, 63, 68];
            int smoke = 0;
            for (int tick = 0; tick <= 81; tick++)
            {
                state = Ff7BattlePrimaryEffects.Advance(state, context);
                int row = first ? strikes.IndexOf(tick) : -1;
                Check(state.HasCallbacks == (tick < 81) && state.ImpactTargets == 0, "Big Brawl changed the smoke lifetime or target-mask handoff.");
                Check(row < 0 ? state.TargetReactions.Count == 0 : state.TargetReactions is [{ Target: 4 } hit] && hit.Row == row, "Big Brawl changed its contact schedule.");
                if (row >= 0)
                {
                    var point = state.ActorWrites.Single();
                    actor = new(point.WorldX!.Value, point.WorldY!.Value, point.WorldZ!.Value);
                    if (row == 0)
                    {
                        Check(actor == new Vector3(626, 0, 9405) && point.WorldYaw == 41, "Big Brawl lost the initial offset or facing.");
                    }
                    if (row == 7)
                    {
                        Check(actor == new Vector3(263, 0, 5404) && point.WorldYaw == 2125, "Big Brawl lost its final offset or facing.");
                    }
                }
                smoke += state.Draws.Count;
            }
            Check(state.BigBrawlRow == 8 && smoke == 1920, "Big Brawl changed the number of smoke packets or strikes.");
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
