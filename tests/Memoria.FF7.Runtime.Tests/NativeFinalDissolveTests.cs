using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFinalDissolveTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII final dissolve. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        CheckInstalledSequence(installation);
        NativeSceneEffectTests.CheckInstalled(installation, 0x93, null, -1, Age, [(924, 0x3C3), (924, 0x3C4), (926, 0x3C3), (926, 0x3C4)], [730, 731], maxTicks: 5000, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 672, observe: Observe, prepare: CheckFreshPresentation, checkResult: battle => battle.Actors[0].Actor.HitPoints == 9999 && !battle.ActorModelOutput(4).Visible && battle.Capture().Camera is { FinalDissolveCamera: null, Scripts.ActiveAction: 0 } && battle.SecondaryEffects!.ScreenPulses.Any(pulse => pulse is { Red: 255, Green: 255, Blue: 255 }));
    }

    private static void CheckFreshPresentation(Ff7BattleSnapshot snapshot)
    {
        JsonElement saved = JsonSerializer.SerializeToElement(snapshot);
        JsonElement camera = saved.GetProperty(nameof(Ff7BattleSnapshot.Camera));
        Check(!camera.TryGetProperty(nameof(Ff7BattleCameraPresentation.FinalDissolveCamera), out _) &&
              !camera.TryGetProperty(nameof(Ff7BattleCameraPresentation.TentacleCamera), out _) &&
              !camera.TryGetProperty(nameof(Ff7BattleCameraPresentation.WhirlsandCamera), out _) &&
              !camera.TryGetProperty(nameof(Ff7BattleCameraPresentation.StigmaCamera), out _), "A fresh battle wrote inactive effect cameras.");
        Ff7BattleSnapshot restored = saved.Deserialize<Ff7BattleSnapshot>()!;
        Check(restored.Camera is { FinalDissolveCamera: null, TentacleCamera: null, WhirlsandCamera: null, StigmaCamera: null } && restored.Camera.Output == snapshot.Camera!.Output, "A snapshot without effect cameras changed the view.");
        Check(restored.ActorModels.Single(model => model.Slot == 0).Modifiers is { Visible: true, Transparency: 0 }, "Final dissolve hid the party in the next battle.");
        Check(restored.SecondaryEffects?.Slots.Any(callback => callback is Ff7BattleFinalDissolveWhite) != true && restored.SecondaryEffects?.ScreenPulses.Count is null or 0, "Final dissolve's white overlay leaked into a new battle.");
        Ff7BattlePrimaryState idle = Ff7BattlePrimaryEffects.Advance(restored.PrimaryEffects!);
        Check(idle is { HasCallbacks: false, Draws.Count: 0, ActorWrites.Count: 0, GrandSpark: null, WaterGun: null, StoneStare: null, UltimaBeam: null }, "Restoring inactive effects replayed presentation state.");
    }

    private static void Observe(Ff7BattleSession battle)
    {
        if (battle.PrimaryEffects is not { } primary || Age(primary) is not int age)
        {
            return;
        }
        if (age == 200)
        {
            Check(!battle.ActorModelOutput(0).Visible && !battle.ActorModelOutput(4).Visible, "Final dissolve did not hide both normal bodies.");
            Check(primary.Draws.OfType<Ff7BattlePrimaryFinalDissolveFragmentsDraw>().Single().Body.Joints.Length == 48, "Final dissolve lost the actor's detached pose.");
        }
        if (age == 680)
        {
            Check(battle.SecondaryEffects!.ScreenPulses.Any(pulse => pulse is { Red: 123, Green: 123, Blue: 123 }), $"Final dissolve changed the white transition. {string.Join(',', battle.SecondaryEffects!.ScreenPulses)}");
        }
    }

    private static void CheckInstalledSequence(Ff7Installation installation)
    {
        var parts = Ff7PcExecutableData.LoadBattleFinalDissolve(installation);
        Check(parts.Length == 48 && parts[47]?.Faces.Length == 90 && parts.Sum(part => part?.Faces.Count(face => face.Textured) ?? 0) == 11, "The selected body or texture groups changed.");
        IReadOnlyList<short> flashes = Ff7PcExecutableData.LoadBattleActorModelResources(installation).FinalDissolveFlashes!.Value;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 800, random.NextCrt, BoneCount: _ => 49, JointPoint: (_, _) => new(500, -300, 7400), ActorModel: _ => new())
        {
            ModelMask = 0x11,
            EffectPose = (_, joints) => joints.Fill(Matrix4x4.Identity),
            FinalDissolveFlashes = () => flashes
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFinalDissolve(new(), context);
        int lines = 0;
        int circles = 0;
        int pulses = 0;
        int fragments = 0;
        for (int tick = 0; tick <= 749; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 749) && state.ClearCameraActiveAction == (tick == 710) && state.ImpactTargets == 0, $"Final dissolve changed camera or contact timing at {tick}.");
            if (tick == 0)
            {
                Check(state.PositionedSounds is [{ Sound: 730, Actor: -1, FallbackPan: 64, PlayCached: true }, { Sound: 731, Actor: -1, FallbackPan: 64, PlayCached: true }], "Final dissolve lost its cached sound pair.");
            }
            if (tick == 100)
            {
                Check(state.ActorWrites.Single(write => write.Target == 4).Modifiers is { Red: 255, Green: 255, Blue: 255, Transparency: 2048 }, "Final dissolve changed the body tint.");
            }
            if (tick == 650)
            {
                Check(state.SecondaryCallbacks is [Ff7BattleFinalDissolveWhite], "Final dissolve lost its secondary white overlay.");
            }
            foreach (var draw in state.Draws)
            {
                if (draw is Ff7BattlePrimaryFinalDissolveModelDraw model)
                {
                    if (model.Line)
                    {
                        Check(model.Position.Z == 7400 - Math.Max(0, tick - 199) * 30, "Final dissolve rays stopped tracking the shared origin.");
                        if (++lines == 1)
                        {
                            Check(tick == 61 && model is { Scale: 1059, Angle: 1065, Offset: -234, Weight: 0 }, $"The first line changed. {model}");
                        }
                    }
                    else if (++circles == 1)
                    {
                        Check(tick == 61 && model is { Position.X: 600, Position.Y: 469, Position.Z: 7924, Scale: 0 }, $"The first circle changed. {model}");
                    }
                }
                else if (draw is Ff7BattlePrimaryMindblowPulseDraw pulse)
                {
                    pulses++;
                    if (tick == 105)
                    {
                        Check(pulse.Brightness == 128, "Final dissolve did not restart the pulse over an earlier decay.");
                    }
                }
                else if (draw is Ff7BattlePrimaryFinalDissolveFragmentsDraw body)
                {
                    Check(tick is >= 200 and < 710 && body.Time == tick - 200 && body.Body.Motion.Length == 4856, "Final dissolve lost a body draw.");
                    fragments++;
                }
            }
        }
        Check(lines == 3915 && circles == 280 && pulses == 122 && fragments == 510 && random.Capture().CrtSeed == 0xBA9C6C14, $"Final dissolve changed its packet counts or random stream. {lines}, {circles}, {pulses}, {fragments}.");
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryFinalDissolveController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        int acceleration = 0;
        Ff7BattleFinalDissolveBody body = new([], [0, 0]);
        for (int time = 0; time <= 60; time++)
        {
            Ff7BattleDissolveMotion sample = body.Sample(0, -3700, time);
            if (time == 0)
            {
                Check(sample is { Steps: 1, White: 0, Shift: -5 } && sample.Shrink(-1) == -1 && sample.Shrink(16) == 15, "Final dissolve lost signed contraction.");
            }
            if (time is >= 40 and < 60)
            {
                Check(sample.Shift == acceleration - 500 && sample.White == 3993 && sample.Steps == 40, "Final dissolve changed the accelerated travel.");
            }
            acceleration = sample.Shift;
            Check(sample.Hidden == (time == 60), "Final dissolve changed the last fragment frame.");
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
