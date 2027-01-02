using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeFuryBrandTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, slot => 126 + slot * 50, random.NextCrt, JointPoint: (slot, _) => slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000))
        {
            TargetMaskCenter = _ => new(1000, 0, -850)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFuryBrand(new(), 48, 17);
        int[] counts = new int[5];
        for (int tick = 0; tick <= 96; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 96) && state.ImpactTargets == (tick == 85 ? 48 : 0), $"Fury Brand changed lifetime or contact at {tick}.");
            Check(state.PositionedSounds.Count == (tick is 55 or 75 ? 1 : 0) && state.SoundReleases.Count == (tick == 75 ? 2 : 0), $"Fury Brand changed sound timing at {tick}.");
            if (tick == 70)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            Check(state.Draws.OfType<Ff7BattlePrimaryMindblowPulseDraw>().Any(draw => draw.Brightness == 255) == (tick is 55 or 57 or 59), "Fury Brand changed its three white flashes.");
            foreach (Ff7BattlePrimaryFuryBrandDraw draw in state.Draws.OfType<Ff7BattlePrimaryFuryBrandDraw>())
            {
                counts[draw.Resource]++;
            }
            if (tick == 65)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryFuryBrandDraw>().Any(draw => draw is { Resource: 4, Frame: 0, Position: { X: 78, Y: -334, Z: -100 }, Scale: 6144 }), "Fury Brand changed its first ascending spark.");
            }
            if (tick == 83)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryFuryBrandDraw>().Any(draw => draw is { Resource: 0, Scale: 2184, Position: { X: 100, Y: 0, Z: 300 } }) && state.Draws.OfType<Ff7BattlePrimaryFuryBrandDraw>().Any(draw => draw is { Resource: 1, Scale: 159, Position: { X: 100, Y: -10, Z: 300 } }), "Fury Brand changed its two model layers.");
            }
        }
        Check(counts.SequenceEqual([30, 480, 60, 112, 128]) && random.Capture().CrtSeed == 0xC0807F19, "Fury Brand changed sprite counts or its random stream.");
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
        bool charged = false;
        InstalledBattleCatalogTests.CheckLimit(0x91, battle =>
        {
            charged |= battle.Actors[0].LimitGauge == 0 && battle.Actors[1].LimitGauge == 255;
            if (battle.PrimaryEffects is not { } state || state.Tick == previous)
            {
                return;
            }
            previous = state.Tick;
            foreach (Ff7BattlePrimaryFuryBrandDraw draw in state.Draws.OfType<Ff7BattlePrimaryFuryBrandDraw>())
            {
                layers |= 1 << draw.Resource;
            }
            if (state.Slots.OfType<Ff7BattlePrimaryFuryBrandController>().FirstOrDefault() is { Age: 56 or 76 } controller)
            {
                byte pan = Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, controller.Center!.Position);
                ushort id = (ushort)(controller.Age == 56 ? 314 : 372);
                Check(battle.Action is { Animation: 0x3F, EffectRowCount: 2, Command.TargetMask: 3 } && battle.Capture().SoundRequests.Any(sound => sound.Sound == id && sound.Pan == pan && sound.ReleaseQueueBank is null), "Fury Brand lost its Limit animation or group sound.");
                if (controller.Age == 76)
                {
                    Check(state.SoundReleases.SequenceEqual([new(314, 15), new(372, 15)]), "Fury Brand did not release its two sounds.");
                }
                sounds++;
            }
            if (state.ImpactTargets != 0)
            {
                Check(state.ImpactTargets == 3, "Fury Brand missed an ally.");
                contacts++;
            }
        }, actors =>
        {
            actors[1] = actors[1] with { LimitGauge = 5 };
        });
        Check(charged && layers == 31 && contacts == 1 && sounds == 2, $"Fury Brand ended with charge {charged}, layers {layers}, contacts {contacts} and sounds {sounds}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
