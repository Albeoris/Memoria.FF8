using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeGreatGospelTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => new(0, -2048, 0), _ => 0, random.NextCrt, JointPoint: (slot, _) => slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000))
        {
            ActorRoot = _ => Vector3.Zero
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGreatGospel(new(), 0, 48, context, 17);
        int[] counts = new int[8];
        for (int tick = 0; tick <= 166; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 166) && state.ClearCameraActiveAction == (tick == 166) && state.ImpactTargets == (tick == 149 ? 48 : 0), $"Great Gospel changed lifetime, camera release or contact at {tick}.");
            Check(tick == 0 ? state.PositionedSounds is [{ Sound: 578, FallbackPan: 64 }] : state.PositionedSounds.Count == 0, "Great Gospel changed its opening sound.");
            if (tick is 34 or 114 or 140)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryGreatGospelDraw draw in state.Draws)
            {
                counts[draw.Resource] += draw.Drops?.Length ?? 1;
            }
            if (tick == 3)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryGreatGospelDraw>().Single().Drops![0] is { X: 467, Y: -4166, Z: 450 }, "Great Gospel changed the first rain line.");
            }
            if (tick == 105)
            {
                Ff7BattlePrimaryGreatGospelDraw first = state.Draws.OfType<Ff7BattlePrimaryGreatGospelDraw>().First(draw => draw.Resource == 0);
                Check(first.Position == new Ff7BattleParticlePoint(117, -8850, 396) && first.Scale == 256, "Great Gospel changed the first moving model.");
            }
            if (tick == 134)
            {
                Check(state.GreatGospelSky?.Right is { X: 4018, Z: 710 }, $"Great Gospel changed its retained sky basis {state.GreatGospelSky?.Right}.");
            }
        }
        Check(state.StageTransparency == 0 && counts.SequenceEqual([90, 425, 40, 30, 75, 240, 3768, 5652]) && random.Capture().CrtSeed == 0x3A2D63EC, $"Great Gospel changed its final stage, draws {string.Join(',', counts)} or random stream.");
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            CheckCameraAndShapes(Ff7Installation.Discover(directory));
            CheckInstalled();
        }
    }

    private static void CheckCameraAndShapes(Ff7Installation installation)
    {
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleEffectModel model = Ff7BattleEffectModel.Read(archive, "ff7/data/battle/limit/eva/", "01.rsd", 200);
        var poses = Ff7PcExecutableData.LoadBattleGreatGospelPoses(installation, model.Mesh);
        Check(poses.Length == 2880 && !poses.AsSpan(0, 288).SequenceEqual(poses.AsSpan(288, 288)), "Great Gospel did not load ten distinct model poses.");
        Ff7BattleActorModelResources resources = Ff7PcExecutableData.LoadBattleActorModelResources(installation);
        Ff7BattleSummonCameraContext context = new(0, Ff7PcExecutableData.LoadBattlePlacement(installation).Angles);
        foreach (IReadOnlyList<short> script in new[] { resources.GreatGospelCamera!.Value, resources.GreatGospelAlternateCamera!.Value })
        {
            Ff7BattleSummonCameraState camera = new();
            for (int tick = 0; tick <= 164; tick++)
            {
                camera = Ff7BattleSummonCamera.Advance(camera, script, context);
                Check(camera.Retired == (tick == 164), $"Great Gospel retired its camera at {tick}.");
                if (tick == 13)
                {
                    Check(camera.Position.Point == new Ff7BattleCameraPoint(619, -877, 446), $"Great Gospel changed the first orbit to {camera.Position.Point}.");
                }
                if (tick == 103)
                {
                    Check(camera.Position.Point == new Ff7BattleCameraPoint(0, -7500, 7000) && camera.Focus.Point == new Ff7BattleCameraPoint(0, -10, 990), "Great Gospel changed its transition into the sky.");
                }
            }
        }
    }

    private static void CheckInstalled()
    {
        int previous = -1;
        int contacts = 0;
        int sounds = 0;
        int layers = 0;
        bool cured = false;
        InstalledBattleCatalogTests.CheckLimit(0x94, battle =>
        {
            cured |= battle.Actors[0].Actor.HitPoints == 9999 && (battle.Actors[0].Actor.Statuses & battle.Actors[1].Actor.Statuses & Ff7NativeBattleStatuses.Peerless) != 0;
            if (battle.PrimaryEffects is not { } state || state.Tick == previous || state.Slots.OfType<Ff7BattlePrimaryGreatGospelController>().FirstOrDefault() is not { } controller)
            {
                return;
            }
            previous = state.Tick;
            foreach (Ff7BattlePrimaryGreatGospelDraw draw in state.Draws.OfType<Ff7BattlePrimaryGreatGospelDraw>())
            {
                layers |= 1 << draw.Resource;
            }
            if (controller.Age == 1)
            {
                Check(battle.Action is { Animation: 0x42 } && battle.Capture().SoundRequests.Any(sound => sound.Sound == 578 && sound.Pan == 64), "Great Gospel lost its Limit animation or opening sound.");
                sounds++;
            }
            if (controller.Age == 105)
            {
                Ff7BattleParticlePoint eye = controller.Space.Transform(0, -5000, -1000);
                Check(battle.CameraOutput.Position == new Vector3(eye.X, eye.Y, eye.Z), "Great Gospel lost the actor-relative camera after restoration.");
            }
            if (state.ImpactTargets != 0)
            {
                Check(controller.Age == 150 && state.ImpactTargets == 3, "Great Gospel missed an ally.");
                contacts++;
            }
        });
        Check(cured && layers == 255 && contacts == 1 && sounds == 1, $"Great Gospel ended with recovery {cured}, layers {layers}, contacts {contacts} and sounds {sounds}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
