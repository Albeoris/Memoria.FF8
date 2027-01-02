using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeHyperJumpTests
{
    public static void Run()
    {
        CheckSequence();
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Hyper Jump. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        int lastTick = -1;
        int contacts = 0;
        int models = 0;
        int fragments = 0;
        int releases = 0;
        InstalledBattleCatalogTests.CheckLimit(0x9E, battle =>
        {
            if (battle.PrimaryEffects is not { } primary || primary.Tick == lastTick)
            {
                return;
            }
            lastTick = primary.Tick;
            if (primary.ImpactTargets > 0)
            {
                Check(primary.Slots.OfType<Ff7BattlePrimaryHyperJumpController>().Single().Age == 81, "Hyper Jump lost the impact delay after restoration.");
                contacts++;
            }
            models += primary.Draws.OfType<Ff7BattlePrimaryHyperJumpModelDraw>().Count();
            fragments += primary.Draws.OfType<Ff7BattlePrimaryHyperJumpBurstDraw>().Sum(draw => draw.Fragments.Length);
            releases += primary.SoundReleases.Count;
        });
        Check(contacts == 1 && models == 466 && fragments == 3520 && releases == 4, $"Hyper Jump did not finish through the installed animation. Contacts {contacts}, models {models}, fragments {fragments}, releases {releases}.");
    }

    private static void CheckSequence()
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 510, random.NextCrt, JointPoint: (_, _) => new(-500 + 3 * tick, -200 - 40 * tick, 6200 + 7 * tick));
        var state = Ff7BattlePrimaryEffects.ScheduleHyperJump(new(), 0, 0x30, random.NextCrt);
        int[] counts = new int[10];
        for (; tick < 100; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 99) && state.ImpactTargets == (tick == 80 ? 0x30 : 0), "Hyper Jump changed the contact mask or duration.");
            int sound = tick switch { 28 => 48, 54 => 212, 60 or 79 => 152, 80 => 250, _ => -1 };
            Check(sound == -1 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ } cue] && cue.Sound == sound, "Hyper Jump changed sound placement.");
            foreach (var draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryHyperJumpModelDraw model:
                        counts[model.Resource]++;
                        if (tick == 54)
                        {
                            Check(model.Position == new Ff7BattleBraverPoint(-338, -2360, 6578) && model.Basis.Right == new Ff7BattleBraverPoint(7532, 0, -3220) && model.Basis.Up == new Ff7BattleBraverPoint(602, -8046, 1408), $"Hyper Jump changed the spear orientation. {model}");
                        }
                        if (model.Resource == 1 && counts[1] == 1)
                        {
                            Check(model.Basis.Forward == new Ff7BattleBraverPoint(0, -17376, 17376), "Hyper Jump changed its outer ray scale.");
                        }
                        break;
                    case Ff7BattlePrimaryHyperJumpBurstDraw burst:
                        counts[7]++;
                        Check(burst.Fragments.Length == 176 && tick is >= 79 and <= 98, "Hyper Jump lost the dome fragments.");
                        if (tick == 98)
                        {
                            Check(burst.Fragments[0].Offset == new Ff7BattleParticlePoint(-779, -544, -57), "Hyper Jump lost the fragment bounce.");
                        }
                        break;
                    case Ff7BattlePrimaryCidJumpSpriteDraw { Hyper: true } sprite:
                        counts[sprite.Hit ? 9 : 8]++;
                        break;
                }
            }
            if (tick is 53 or 88)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(state.SoundReleases.Count == 4 && counts.SequenceEqual([6, 320, 20, 20, 60, 20, 20, 20, 480, 6]) && random.Capture().CrtSeed == 0x026200E9, $"Hyper Jump changed the final stream or draw counts. {random.Capture().CrtSeed:X8} {string.Join(',', counts)}");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
