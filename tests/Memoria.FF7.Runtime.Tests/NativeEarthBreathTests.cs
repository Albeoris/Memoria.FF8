using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeEarthBreathTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt, JointPoint: (slot, _) => slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleEarthBreath(new(), 48, 17);
        int sparks = 0;
        int segments = 0;
        for (int tick = 0; tick <= 53; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 53) && state.ImpactTargets == (tick == 15 ? 48 : 0), $"Breath of the Earth changed lifetime or contact at {tick}.");
            if (tick == 14)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryEarthBreathDraw draw in state.Draws)
            {
                if (draw.Resource == 0)
                {
                    sparks += draw.Points.Length;
                    if (tick == 0)
                    {
                        Check(draw.Points[0] == new Ff7BattleParticlePoint(2650, 167, -34), "Breath of the Earth changed the first spark.");
                    }
                }
                else
                {
                    segments += draw.Segments;
                }
            }
            if (tick is 0 or 15 or 44)
            {
                Ff7BattlePrimaryEarthBreathDraw first = (Ff7BattlePrimaryEarthBreathDraw)state.Draws.First();
                Ff7BattleParticlePoint expected = tick switch
                {
                    0 => new(3000, 0, 0),
                    15 => new(1303, 0, -1301),
                    _ => new(135, -1934, -208)
                };
                Check(first.Points[first.Frame] == expected, $"Breath of the Earth changed the oldest point at {tick}.");
            }
        }
        Check(sparks == 1800 && segments == 2840 && random.Capture().CrtSeed == 0xD94260CD, "Breath of the Earth changed sprite counts or its random stream.");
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
        bool cured = false;
        InstalledBattleCatalogTests.CheckLimit(0x90, battle =>
        {
            cured |= (battle.Actors[1].Actor.Statuses & 8) == 0;
            if (battle.PrimaryEffects is not { } state || state.Tick == previous || state.Slots.OfType<Ff7BattlePrimaryEarthBreathController>().FirstOrDefault() is not { } controller)
            {
                return;
            }
            previous = state.Tick;
            foreach (Ff7BattlePrimaryEarthBreathDraw draw in state.Draws.OfType<Ff7BattlePrimaryEarthBreathDraw>())
            {
                layers |= 1 << draw.Resource;
            }
            if (controller.Age == 1)
            {
                byte pan = Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, NativeSharedEffectTests.TargetCenter(battle, controller.Targets));
                Check(battle.Action is { Animation: 0x3E } && battle.Capture().SoundRequests.Any(sound => sound.Sound == 475 && sound.Pan == pan), "Breath of the Earth lost its Limit animation or group sound.");
                sounds++;
            }
            if (state.ImpactTargets != 0)
            {
                Check(controller.Age == 16 && state.ImpactTargets == 3, "Breath of the Earth missed an ally.");
                contacts++;
            }
        }, actors =>
        {
            actors[1] = actors[1] with { Actor = actors[1].Actor with { Statuses = 8 } };
        });
        Check(cured && layers == 3 && contacts == 1 && sounds == 1, "Installed Breath of the Earth did not cure poison or resolve its effects.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
