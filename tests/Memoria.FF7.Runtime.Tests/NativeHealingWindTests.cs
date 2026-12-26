using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeHealingWindTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((slot, bone, local) => new Vector3(100 + bone, -800, 300) + local, _ => default, slot => 126 + slot * 50, random.NextCrt)
        {
            ActorRoot = slot => new(100 + slot * 300, 0, 300)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleHealingWind(new(), 0, 7, 17);
        int[] counts = new int[4];
        for (int tick = 0; tick <= 107; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 107) && state.ImpactTargets == (tick == 81 ? 7 : 0), $"Healing Wind changed timing at {tick}.");
            Check(tick == 0 ? state.PositionedSounds is [{ Sound: 34, Point: { X: 100, Y: 0, Z: 300 } }] : state.PositionedSounds.Count == 0, "Healing Wind lost its root-positioned sound.");
            if (tick == 51)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryHealingWindDraw draw in state.Draws)
            {
                if (draw.Resource == 3)
                {
                    counts[3] += draw.Trails!.Sum(trail => Math.Max(0, trail.Count - 1));
                    if (tick == 12)
                    {
                        Ff7BattleHealingWindTrail first = draw.Trails![0];
                        Check(first.Point(0) == new Ff7BattleParticlePoint(-897, -967, 598) && first.Point(1) == new Ff7BattleParticlePoint(-587, -846, 670), "Healing Wind changed the rotating ribbon.");
                    }
                }
                else
                {
                    counts[draw.Resource]++;
                }
                if (draw.Resource == 0)
                {
                    Check(draw.Position == new Ff7BattleParticlePoint(114, -800, 150) && (tick != 52 || draw.Scale == 1844), "Healing Wind changed the hand midpoint or the falling scale.");
                }
            }
            if (tick == 52)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryHealingWindDraw>().First(draw => draw.Resource == 2) is { Frame: 0, Position: { X: 51, Y: -1000, Z: 185 } }, "Healing Wind changed the first restored spiral.");
            }
        }
        Check(counts.SequenceEqual([50, 315, 360, 1540]) && random.Capture().CrtSeed == 0x5E14F28A, "Healing Wind changed its particle totals or random state.");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled();
        }
    }

    private static void CheckInstalled()
    {
        int previous = -1;
        int contacts = 0;
        int sounds = 0;
        int layers = 0;
        bool healed = false;
        InstalledBattleCatalogTests.CheckLimit(0x8E, battle =>
        {
            healed |= battle.Actors[0].Actor.HitPoints > 4000;
            if (battle.PrimaryEffects is not { } state || state.Tick == previous || state.Slots.OfType<Ff7BattlePrimaryHealingWindController>().FirstOrDefault() is not { } controller)
            {
                return;
            }
            previous = state.Tick;
            foreach (Ff7BattlePrimaryHealingWindDraw draw in state.Draws.OfType<Ff7BattlePrimaryHealingWindDraw>())
            {
                layers |= 1 << draw.Resource;
            }
            if (controller.Age == 1)
            {
                Check(battle.Action is { Animation: 0x3C } && state.PositionedSounds is [{ Sound: 34, Point: { } point }] && battle.Capture().SoundRequests.Any(sound => sound.Sound == 34 && sound.Pan == Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, point.Position)), "Healing Wind lost its Limit animation or projected sound.");
                sounds++;
            }
            if (state.ImpactTargets != 0)
            {
                Check(controller.Age == 82 && state.ImpactTargets == 3, "Healing Wind did not contact both party members at age 81.");
                contacts++;
            }
        });
        Check(layers == 15 && contacts == 1 && sounds == 1 && healed, "Installed Healing Wind did not resolve all layers, sound or recovery.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
