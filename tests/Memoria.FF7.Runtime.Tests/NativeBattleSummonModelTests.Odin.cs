using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunOdin()
    {
        CheckGungnirPasses();
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII Odin because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7BattleSummonModelResources models = Ff7PcExecutableData.LoadSummonModels(installation);
        Ff7BattleSummonCameraResources cameras = Ff7PcExecutableData.LoadBattleActorModelResources(installation).SummonCameras!;
        foreach (int miss in new[] { 4, 5 })
        {
            int layers = 0;
            int last = -1;
            int slices = 0;
            bool missed = false;
            RunCast(installation, original, models, cameras, 0x3D, battle =>
            {
                if (battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryOdinController>().FirstOrDefault() is not { } odin)
                {
                    return;
                }
                int t = odin.Age - 1;
                if (last == t)
                {
                    return;
                }
                last = t;
                int hit = 9 - miss;
                int contact = 259 + 15 * (hit - 4);
                Check(odin.Hits == (1 << hit) && odin.Targets == 0x30, $"Odin target masks are {odin.Hits:X}/{odin.Targets:X}, expected {1 << hit:X}/30.");
                Check(battle.PrimaryEffects.HideScene == (t is >= 9 and < 170), $"Odin backdrop at {t}.");
                Check((odin.PausedMask != 0) == (t is >= 223 and <= 228 or >= 238 and <= 243 or >= 253 and <= 258), $"Odin pose pause at {t}.");
                foreach (var draw in battle.PrimaryEffects.Draws.OfType<Ff7BattlePrimaryOdinDraw>())
                {
                    layers |= 1 << draw.Resource;
                    if (draw.Resource == 8)
                    {
                        Check(draw.Frame == t - contact - 3 && draw.Target == hit, $"Odin cut the wrong target at {t}.");
                        slices++;
                    }
                }
                if (t is >= 259 and < 289)
                {
                    int target = t < 274 ? 4 : 5;
                    int level = (t - contact) switch
                    {
                        3 => 255,
                        4 => 170,
                        5 => 85,
                        _ => 0
                    };
                    var pulse = battle.PrimaryEffects.Draws.OfType<Ff7BattlePrimaryMindblowPulseDraw>().SingleOrDefault();
                    Check((pulse?.Brightness ?? 0) == level, $"Odin cut flash at {t} was {pulse?.Brightness ?? 0}, expected {level}.");
                    Check(odin.Target == target && battle.Action?.Summon?.CameraView is { } view && view.Position == new Ff7BattleCameraPoint(odin.Eye!.X, odin.Eye.Y, odin.Eye.Z) && view.Focus == new Ff7BattleCameraPoint(odin.Focus!.X, odin.Focus.Y, odin.Focus.Z), $"Odin did not follow target {target} at {t}.");
                    if (t == contact + 3)
                    {
                        Check(battle.Capture().ActorModels.Single(model => model.Slot == hit).Modifiers is { Visible: false, ScaleOverride: false }, $"Odin missed the hide write at {t}.");
                    }
                    Check(battle.ActorModelOutput(hit).Visible == (t < contact + 4), $"Odin did not hide the next submission of model {hit} at {contact + 4}, observed {t}.");
                    Check(battle.ActorModelOutput(miss).Visible && !battle.DamagePopups().Any(p => p.Hit.Target == hit), $"Odin duplicated the successful status row at {t}.");
                    if (t == 259 + 15 * (miss - 4))
                    {
                        missed = battle.DamagePopups().Any(p => p.Hit.Target == miss && p.Hit.Damage.Missed);
                    }
                }
            }, protectedTarget: miss);
            Check(layers == 511 && slices == 9 && missed, $"Odin layer set {layers:X}, slices {slices}, miss {missed}.");
        }
        int observed = 0;
        RunCast(installation, original, models, cameras, 0x61, battle =>
        {
            if (battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryGungnirController>().FirstOrDefault() is not { } lance)
            {
                return;
            }
            int time = lance.Age - 1;
            foreach (var draw in battle.PrimaryEffects.Draws.OfType<Ff7BattlePrimaryGungnirDraw>())
            {
                observed |= 1 << draw.Resource;
                if (draw.Resource == 3)
                {
                    Check(draw.Position.Y == lance.TargetY, "Odin's flash must follow the target joint.");
                }
            }
            if (time is 261 or 278 or 279 or 339 or 353 or 354)
            {
                int focal = time is 261 or 278 ? 128 : time is 339 or 353 ? 256 : 512;
                Check(battle.RenderCameraOutput.FocalLength == focal, $"Gungnir lens at {time} is {battle.RenderCameraOutput.FocalLength}.");
            }
        });
        Check(observed == 0xFFDF, $"Gungnir drew layer mask {observed:X4}.");
        Console.WriteLine("PASS installed FFVII Odin");
    }
    private static void CheckGungnirPasses()
    {
        int calls = 0;
        int Next() => (++calls * 97) & 32767;
        Next();
        Ff7BattlePrimaryContext context = new((_, _, point) => point, _ => default, _ => 100, Next)
        {
            SummonPoint = (_, point) => new System.Numerics.Vector3(425, 0, 2679) + point
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGungnir(new(), 425, 2679, 2048, 52, -825);
        for (int time = 0; time <= 395; time++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            if (time == 20)
            {
                var drops = state.Draws.OfType<Ff7BattlePrimaryGungnirDraw>().Single(draw => draw.Resource == 6).Particles!.Value;
                Check(calls == 60 && drops.Length == 5 && drops[0].Position == new Ff7BattleParticlePoint(22, -2081, -2984) && drops[0].Velocity == new Ff7BattleParticlePoint(30, -73, 71), $"Gungnir first cloud has {drops[0]} after {calls} CRT calls.");
            }
            if (time is 99 or 129 or 249)
            {
                var controller = state.Slots.OfType<Ff7BattlePrimaryGungnirController>().Single();
                Check(calls == (time == 99 ? 1750 : time == 129 ? 2452 : 7952) && controller.RainSlot == (time == 99 ? 47 : 161), $"Gungnir weather changed at {time}, cursor {controller.RainSlot}, CRT {calls}.");
            }
            if (time is 265 or 280 or 290 or 364)
            {
                var draw = state.Draws.OfType<Ff7BattlePrimaryGungnirDraw>().Single(draw => draw.Resource == 9);
                Ff7BattleGungnirPoint expected = time switch
                {
                    265 => new(425, -2490, 2477),
                    280 => new(425, 248584, -95210),
                    290 => new(425, -19475, 3660),
                    _ => new(425, -2700, -721)
                };
                Check(draw.Position == expected, $"Gungnir at {time} has {draw.Position} and {draw.Basis}.");
            }
            if (time is 315 or 339 or 359)
            {
                Check(!state.Draws.OfType<Ff7BattlePrimaryGungnirDraw>().Any(draw => draw.Resource is 9 or 11 or 12), $"Gungnir drew the hidden lance at {time}.");
            }
            if (time == 365)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryGungnirDraw>().Count(draw => draw.Resource == 7) == 20, "Odin lost the impact smoke ring.");
            }
        }
        Check(calls == 8101 && !state.HasCallbacks && state.Draws.Count == 0 && state.StageTransparency == 0, $"Gungnir has {calls} CRT reads or stale state.");
    }
}
