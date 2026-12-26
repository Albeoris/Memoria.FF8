using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeSealEvilTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt, JointPoint: (slot, _) => slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSealEvil(new(), 48, 17);
        int[] counts = new int[2];
        for (int tick = 0; tick <= 36; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 36) && state.ImpactTargets == (tick == 15 ? 48 : 0), $"Seal Evil changed lifetime or contact at {tick}.");
            Check(tick is 25 or 30 ? state.PositionedSounds is [{ Sound: 393, FallbackPan: 64 }] : state.PositionedSounds.Count == 0, "Seal Evil misplaced its flashes' sound.");
            if (tick == 6)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick is >= 25 and < 35)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryMindblowPulseDraw>().Single().Brightness == 255 - tick % 5 * 51, "Seal Evil changed the flash envelope.");
            }
            foreach (Ff7BattlePrimarySealEvilDraw draw in state.Draws.OfType<Ff7BattlePrimarySealEvilDraw>())
            {
                counts[draw.Resource] += draw.Wave.Length / 2;
            }
            if (tick is 1 or 7)
            {
                Ff7BattlePrimarySealEvilDraw first = (Ff7BattlePrimarySealEvilDraw)state.Draws.First();
                Ff7BattleParticlePoint expected = tick == 1 ? new(4255, -1020, 40) : new(-650, -5105, 470);
                Check(first.Wave[0].Position(first.Distance) == expected && first.Wave[0].Scale == (tick == 1 ? 6020 : 5517), "Seal Evil changed its first free particle or restored its position incorrectly.");
            }
        }
        Check(counts.SequenceEqual([1050, 1050]) && random.Capture().CrtSeed == 0xC82F4585, "Seal Evil changed sprite counts or its random stream.");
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
        InstalledBattleCatalogTests.CheckLimit(0x8F, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previous || state.Slots.OfType<Ff7BattlePrimarySealEvilController>().FirstOrDefault() is not { } controller)
            {
                return;
            }
            previous = state.Tick;
            foreach (Ff7BattlePrimarySealEvilDraw draw in state.Draws.OfType<Ff7BattlePrimarySealEvilDraw>())
            {
                layers |= 1 << draw.Resource;
            }
            if (controller.Age == 1)
            {
                byte pan = Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, NativeSharedEffectTests.TargetCenter(battle, controller.Targets));
                Check(battle.Action is { Animation: 0x3D } && battle.Capture().SoundRequests.Any(sound => sound.Sound == 577 && sound.Pan == pan), "Seal Evil lost its Limit animation or group sound.");
                sounds++;
            }
            if (controller.Age is 26 or 31)
            {
                Check(battle.Capture().SoundRequests.Any(sound => sound.Sound == 393 && sound.Pan == 64), "Seal Evil lost a flash sound.");
                sounds++;
            }
            if (state.ImpactTargets != 0)
            {
                Check(controller.Age == 16 && state.ImpactTargets == controller.Targets && (controller.Targets & 0x3F0) != 0, "Seal Evil missed an enemy.");
                contacts++;
            }
        });
        Check(layers == 3 && contacts == 1 && sounds == 3, "Installed Seal Evil did not resolve both layers, sounds and contact.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
