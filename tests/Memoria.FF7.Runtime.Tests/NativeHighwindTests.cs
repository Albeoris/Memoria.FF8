using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeHighwindTests
{
    public static void Run()
    {
        CheckSequence();
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Highwind. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        int lastTick = -1;
        int contacts = 0;
        int sprites = 0;
        bool cleared = false;
        InstalledBattleCatalogTests.CheckLimit(0xA2, battle =>
        {
            if (battle.PrimaryEffects is not { } primary || primary.Tick == lastTick)
            {
                return;
            }
            lastTick = primary.Tick;
            if (primary.Slots.OfType<Ff7BattlePrimaryHighwindController>().SingleOrDefault() is { } controller)
            {
                foreach (var reaction in primary.TargetReactions)
                {
                    if (reaction.Row is byte row)
                    {
                        Check(row == contacts && controller.Rows[row] == reaction.Target, "Highwind changed the next target after restoration.");
                        contacts++;
                    }
                }
                sprites += primary.Draws.OfType<Ff7BattlePrimaryHighwindSpriteDraw>().Count();
                if (controller.Age == 141)
                {
                    Check(controller.Targets == primary.ImpactTargets && battle.Capture().Camera?.Scripts.ActiveAction == 1, "Highwind lost its final mask or camera ownership.");
                }
            }
            if (primary.ClearCameraActiveAction)
            {
                cleared = battle.Capture().Camera?.Scripts.ActiveAction == 0;
            }
        });
        Check(cleared && contacts == 18 && sprites == 3104, $"Highwind did not finish through the installed animation. Cleared {cleared}, contacts {contacts}, sprites {sprites}.");
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 510, random.NextCrt) { ActorRoot = _ => default };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleHighwind(new(), 0, 0x10, new(500, 0, 7400), Enumerable.Repeat((byte)4, 18).ToImmutableArray(), context);
        int[] counts = new int[5];
        int contacts = 0;
        int pulses = 0;
        for (int tick = 0; tick < 170; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 169) && state.ClearCameraActiveAction == (tick == 169) && state.ImpactTargets == (tick == 140 ? 0x10 : 0), "Highwind changed the camera or final mask.");
            foreach (var reaction in state.TargetReactions)
            {
                if (reaction.Row.HasValue)
                {
                    Check(reaction.Row == contacts && tick == 69 + contacts * 3 + (contacts < 9 ? 0 : 15), "Highwind changed the indexed reaction schedule.");
                    contacts++;
                }
            }
            foreach (var draw in state.Draws)
            {
                if (draw is Ff7BattlePrimaryHighwindModelDraw model)
                {
                    if (++counts[model.Resource] == 1 && model.Resource == 0)
                    {
                        Matrix4x4 transform = model.Transform();
                        Check(tick == 61 && transform.Translation == new Vector3(62, -4000, 997) && transform.M11 * 4096 == 616 && transform.M12 * 4096 == -5144 && transform.M13 * 4096 == -6344, $"Highwind changed the initial missile transform. {transform}");
                    }
                }
                else if (draw is Ff7BattlePrimaryHighwindSpriteDraw sprite)
                {
                    if (++counts[sprite.Resource] == 1 && sprite.Resource == 2)
                    {
                        Check(tick == 63 && sprite is { Frame: 0, Position: { X: -10, Y: -3400, Z: 1737 } }, "Highwind changed its trailing fire delay.");
                    }
                }
                else if (draw is Ff7BattlePrimaryMindblowPulseDraw pulse)
                {
                    Check(tick == 140 + pulses && pulse.Brightness == 240 - pulses * 15, "Highwind changed the screen flash.");
                    pulses++;
                }
            }
            int sound = tick switch { 53 => 539, 69 or 111 => 547, 140 => 124, _ => -1 };
            Check(sound == -1 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ Actor: -1, FallbackPan: 64, Routing: Ff7BattleSoundRouting.PreloadedChannel } cue] && cue.Sound == sound && cue.Channel == (tick == 53 ? 2 : 1), "Highwind changed the sound pan or preloaded channel.");
        }
        Check(contacts == 18 && pulses == 16 && counts.SequenceEqual([400, 20, 2400, 384, 320]) && random.Capture().CrtSeed == 0x30040731, "Highwind changed the geometry counts or random stream.");
        Check(state.SoundReleases is [{ Sound: 547, QueueBank: 15 }, { Sound: 124, QueueBank: 15 }, { Sound: 539, QueueBank: 15 }], "Highwind leaked a cached sound.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
