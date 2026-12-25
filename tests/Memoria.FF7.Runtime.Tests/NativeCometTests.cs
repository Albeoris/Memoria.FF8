using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeCometTests
{
    public static void Run()
    {
        CheckSequence(false, 60, 0x0B937F9F, 336, 160, 360);
        CheckSequence(true, 107, 0x71CA6BD3, 971, 720, 1440);
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed Comet and Stardust. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        NativeSharedEffectTests.CheckMagic(0x2D, (ushort?)null, 76, 19, state => state.Slots.OfType<Ff7BattlePrimaryCometController>().SingleOrDefault()?.Age - 1, (_, primary, age) =>
        {
            if (age == 19)
            {
                Check(primary.Draws.OfType<Ff7BattlePrimaryCometMeshDraw>().Count(draw => draw.Resource is 4 or 5) == 10, "Comet must scatter ten stones at the target joint.");
            }
        }, fixedPan: 64, cachedSecond: 77);
        NativeSharedEffectTests.CheckMagic(0x2E, (ushort?)0x28, 148, 28, state => state.Slots.OfType<Ff7BattlePrimaryCometShower>().SingleOrDefault()?.Age - 1, (battle, primary, age) =>
        {
            if (age is 28 or 36 or 44 or 52)
            {
                int row = (age - 28) / 8;
                Ff7BattlePrimaryReactionReceipt receipt = primary.TargetReactions.Single();
                Check(receipt.Row == row && battle.DisplayedHit?.Target == receipt.Target, $"Row {row} must reach its ordered damage display.");
            }
        }, requiresContact: false, cachedSecond: 412);
    }

    private static void CheckSequence(bool multiple, int last, uint seed, int expectedStones, int expectedExplosions, int expectedSparks)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => new(0, 1024, 0), _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + 250 * slot, -700, 900)) { ActorRoot = _ => default };
        byte[] targets = [4, 5, 5, 4];
        Ff7BattlePrimaryState state = multiple ? Ff7BattlePrimaryEffects.ScheduleComet2(new(), 0, default, [.. targets]) : Ff7BattlePrimaryEffects.ScheduleComet(new(), 0, 0x10);
        int stones = 0;
        int explosions = 0;
        int sparks = 0;
        int flights = 0;
        int impacts = 0;
        int peak = 0;
        for (int tick = 0; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            peak = Math.Max(peak, state.Slots.Count(slot => slot is not null));
            Check(state.HasCallbacks == (tick < last), $"Comet release at {tick}, expected {last}.");
            if (multiple)
            {
                bool contact = tick is 28 or 36 or 44 or 52;
                int row = (tick - 28) / 8;
                Check(state.TargetReactions.Count == (contact ? 1 : 0) && (!contact || state.TargetReactions[0] is { } receipt && receipt.Row == row && receipt.Target == targets[row]), $"Comet2 row changed at {tick}.");
            }
            else
            {
                Check(state.ImpactTargets == (tick == 19 ? 0x10 : 0), $"Unexpected Comet contact at {tick}.");
            }
            if (tick == (multiple ? 68 : 39))
            {
                ushort[] sounds = multiple ? [148, 412] : [76, 77];
                Check(state.SoundReleases.Select(cue => cue.Sound).SequenceEqual(sounds) && state.SoundReleases.All(cue => cue.QueueBank == 15), "Comet did not release its cached sound pair.");
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryCometMeshDraw { Resource: >= 4 }:
                        stones++;
                        break;
                    case Ff7BattlePrimaryCometMeshDraw { Resource: 0 }:
                        flights++;
                        break;
                    case Ff7BattlePrimaryCometMeshDraw { Resource: 2 }:
                        impacts++;
                        break;
                    case Ff7BattlePrimaryCometSparkDraw:
                        sparks++;
                        break;
                    case Ff7BattlePrimaryCometExplosionDraw:
                        explosions++;
                        break;
                }
            }
        }
        Check(state.StageTransparency == 0 && flights == (multiple ? 60 : 15) && impacts == (multiple ? 120 : 25), "Incorrect Comet flight, impact or arena fade.");
        Check(random.Capture().CrtSeed == seed && stones == expectedStones && explosions == expectedExplosions && sparks == expectedSparks, $"Unexpected Comet sequence. Seed {random.Capture().CrtSeed:X8}, stones {stones}, explosions {explosions}, sparks {sparks}, peak slots {peak}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
