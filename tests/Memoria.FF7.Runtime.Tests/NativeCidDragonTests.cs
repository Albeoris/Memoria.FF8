using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeCidDragonTests
{
    public static void Run()
    {
        CheckSequence();
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Dragon. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        int lastTick = -1;
        int contacts = 0;
        int releases = 0;
        int returns = 0;
        InstalledBattleCatalogTests.CheckLimit(0x9D, battle =>
        {
            if (battle.PrimaryEffects is not { } primary || primary.Tick == lastTick)
            {
                return;
            }
            lastTick = primary.Tick;
            if (primary.ImpactTargets > 0)
            {
                var controller = primary.Slots.OfType<Ff7BattlePrimaryCidDragonController>().Single();
                Check(controller.Age == controller.Arrival + 21 && primary.ImpactTargets == 16, "Dragon changed its impact after restoration.");
                contacts++;
            }
            releases += primary.SoundReleases.Count;
            returns += primary.Draws.OfType<Ff7BattlePrimaryCidDragonSpriteDraw>().Count(draw => draw.Resource is 23 or 24);
        });
        Check(contacts == 1 && releases == 4 && returns == 960, $"Dragon did not finish through the installed animation. Contacts {contacts}, releases {releases}, returns {returns}.");
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 510, random.NextCrt, JointPoint: (_, _) => new(-500, -200, 6200)) { ActorRoot = _ => new(500, 0, 7400) };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleCidDragon(new(), 0, 0x10);
        int[] counts = new int[7];
        for (int tick = 0; tick <= 139; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 139), "Dragon released the stage fade at the wrong time.");
            Check(state.ImpactTargets == (tick == 61 ? 16 : 0), "Dragon changed the flight delay.");
            int sound = tick switch { 34 => 105, 41 => 577, 81 => 31, 101 => 8, _ => -1 };
            Check(sound == -1 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ Routing: Ff7BattleSoundRouting.PreloadedChannel } cue] && cue.Sound == sound && cue.Channel == (tick == 41 ? 2 : 1) && cue.Point?.X == (tick == 41 ? 500 : -500), "Dragon changed point pan, timing or preloaded channel.");
            foreach (var draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryCidDragonBodyDraw body:
                        if (++counts[0] == 1)
                        {
                            Matrix4x4 transform = body.Transform(0);
                            Check(tick == 25 && transform.Translation == new Vector3(-1661, -846, 4804) && body.Tongue == 17 && body.Weight == 0, $"Dragon lost the head's trajectory. {transform}");
                        }
                        break;
                    case Ff7BattlePrimaryCidDragonLightDraw:
                        counts[1]++;
                        break;
                    case Ff7BattlePrimaryCidDragonSpriteDraw sprite:
                        counts[sprite.Resource - 19]++;
                        if (sprite.Resource == 25 && counts[6] == 1)
                        {
                            Check(tick == 47 && sprite.Position == new Ff7BattleParticlePoint(-277, -1525, 7388), "Dragon changed the first trail particle.");
                        }
                        break;
                }
            }
        }
        Check(!state.HasCallbacks && counts.SequenceEqual([83, 60, 600, 1320, 480, 480, 488]) && random.Capture().CrtSeed == 0xF020C4B5, $"Dragon changed the visual counts or final stream. {string.Join(',', counts)}");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
