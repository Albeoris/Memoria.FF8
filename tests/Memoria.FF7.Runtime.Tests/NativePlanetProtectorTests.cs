using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativePlanetProtectorTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt, JointPoint: (slot, _) => slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000))
        {
            TargetMaskCenter = _ => new(1000, 0, -850)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.SchedulePlanetProtector(new(), 48, 17);
        int[] counts = new int[2];
        for (int tick = 0; tick <= 85; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 85) && state.ImpactTargets == (tick == 70 ? 48 : 0), $"Planet Protector changed lifetime or contact at {tick}.");
            Check(tick == 32 ? state.PositionedSounds is [{ Sound: 125, Point: { X: 1000, Z: -850 } }] : state.PositionedSounds.Count == 0, "Planet Protector changed sound timing.");
            if (tick is 41 or 70)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 9)
            {
                Check(state is { StageRed: 128, StageGreen: 96, StageBlue: 0, StageTransparency: 2047 }, "Planet Protector changed its amber stage fade.");
            }
            foreach (Ff7BattlePrimaryPlanetProtectorDraw draw in state.Draws)
            {
                counts[draw.Burst ? 1 : 0] += draw.Stars.Count(star => star.Remaining > 0);
                if (tick == 26)
                {
                    Check(draw.Stars[0] is { Point: { X: 100, Y: -4541, Z: 5300 }, Remaining: 7, Scale: 4131, Roll: 1924 }, "Planet Protector changed its first spiral.");
                }
                if (tick == 71)
                {
                    Check(draw.Stars[0] is { Point: { X: 225, Y: -1097, Z: 114 }, Velocity: { X: 109, Y: -260, Z: -163 }, Scale: 5379, Roll: 824 }, "Planet Protector changed the burst velocity after restoration.");
                }
            }
        }
        Check(state.StageTransparency == 0 && counts.SequenceEqual([1600, 487]) && random.Capture().CrtSeed == 0x68F52139, "Planet Protector changed the final stage, sprite count or random stream.");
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
        bool protectedParty = false;
        InstalledBattleCatalogTests.CheckLimit(0x92, battle =>
        {
            protectedParty |= (battle.Actors[0].Actor.Statuses & battle.Actors[1].Actor.Statuses & Ff7NativeBattleStatuses.Peerless) != 0;
            if (battle.PrimaryEffects is not { } state || state.Tick == previous || state.Slots.OfType<Ff7BattlePrimaryPlanetProtectorController>().FirstOrDefault() is not { } controller)
            {
                return;
            }
            previous = state.Tick;
            foreach (Ff7BattlePrimaryPlanetProtectorDraw draw in state.Draws.OfType<Ff7BattlePrimaryPlanetProtectorDraw>())
            {
                layers |= draw.Burst ? 2 : 1;
            }
            if (controller.Age == 33)
            {
                byte pan = Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, NativeSharedEffectTests.TargetCenter(battle, controller.Targets));
                Check(battle.Action is { Animation: 0x40 } && battle.Capture().SoundRequests.Any(sound => sound.Sound == 125 && sound.Pan == pan), "Planet Protector lost its Limit animation or group sound.");
                sounds++;
            }
            if (state.ImpactTargets != 0)
            {
                Check(controller.Age == 71 && state.ImpactTargets == 3, "Planet Protector missed an ally.");
                contacts++;
            }
        });
        Check(protectedParty && layers == 3 && contacts == 1 && sounds == 1, "Planet Protector did not protect both allies or resolve its effects.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
