using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBarretTests
{
    public static void Run()
    {
        CheckGrenadeBomb();
        CheckHammerblow(false);
        CheckHammerblow(true);
        CheckSatelliteBeam();
        CheckUngarmax();
        CheckCatastrophe();
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalledGrenadeBomb();
            CheckInstalledHammerblow(false);
            CheckInstalledHammerblow(true);
            CheckInstalledSatelliteBeam();
            CheckInstalledUngarmax();
            CheckInstalledCatastrophe();
        }
    }

    private static void CheckGrenadeBomb()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++calls * 97 & 32767);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGrenadeBomb(new(), 0x30, new(355, 0, -580));
        int[] counts = new int[7];
        List<byte> pulse = [];
        for (int tick = 0; tick <= 65; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 65) && state.ImpactTargets == (tick == 65 ? 0x30 : 0), $"Grenade Bomb changed its lifetime or impact at {tick}.");
            Check(tick == 40 ? state.PositionedSounds is [{ Sound: 250, Point: { X: 355, Y: -10, Z: -580 } }] : state.PositionedSounds.Count == 0, $"Grenade Bomb changed its sound at {tick}.");
            foreach (Ff7BattlePrimaryMindblowPulseDraw flash in state.Draws.OfType<Ff7BattlePrimaryMindblowPulseDraw>())
            {
                pulse.Add(flash.Brightness);
            }
            Ff7BattlePrimaryBarretDraw[] batch = state.Draws.OfType<Ff7BattlePrimaryBarretDraw>().ToArray();
            foreach (Ff7BattlePrimaryBarretDraw draw in batch)
            {
                counts[draw.Resource]++;
            }
            if (tick == 43)
            {
                Check(calls == 64 && batch.Length == 16 && batch[0].Resource == 5 && batch[3].Resource == 6, "Grenade Bomb changed its initial layer order.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 44)
            {
                Ff7BattlePrimaryBarretDraw first = batch.First(draw => draw.Resource == 3);
                Check(first is { Frame: 2, Scale: 4775, Position: { X: -248, Y: -513, Z: -490 }, Rotation: { X: 64, Y: 1616, Z: 3168 } }, $"Grenade Bomb changed the restored fragment {first}.");
            }
            if (tick == 62)
            {
                Check(batch[0] is { Resource: 0, Scale: 486, Weight: 25, Rotation.Y: -1216 } && batch[2] is { Resource: 6, Scale: 1944 } && batch[3] is { Resource: 2, Scale: 972, Weight: 12 }, "Grenade Bomb changed its last expanding shell.");
            }
        }
        Check(state.TargetReactions is [{ Target: 4, RespectDeathMask: true }, { Target: 5, RespectDeathMask: true }], "Grenade Bomb lost its reaction order.");
        Check(calls == 456 && counts is [20, 20, 20, 630, 480, 10, 20] && pulse is [255, 255, 192, 128, 64, 0], $"Grenade Bomb changed CRT {calls}, draw counts {string.Join(',', counts)} or flash {string.Join(',', pulse)}.");
    }

    private static void CheckInstalledGrenadeBomb()
    {
        int fragments = 0;
        int smoke = 0;
        int sound = 0;
        int contacts = 0;
        int previousTick = -1;
        ushort targets = 0;
        InstalledBattleCatalogTests.CheckLimit(0x88, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previousTick)
            {
                return;
            }
            previousTick = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryGrenadeBombController>().FirstOrDefault() is { } controller)
            {
                Check(battle.Action is { Animation: 0x3E }, "Grenade Bomb lost the original action.");
                targets = controller.Targets;
            }
            fragments += state.Draws.Count(draw => draw is Ff7BattlePrimaryBarretDraw { Attack: 0x88, Resource: 3 });
            smoke += state.Draws.Count(draw => draw is Ff7BattlePrimaryBarretDraw { Attack: 0x88, Resource: 4 });
            sound += state.PositionedSounds.Count(receipt => receipt.Sound == 250);
            if (targets != 0 && state.ImpactTargets == targets)
            {
                contacts++;
            }
        });
        Check(targets != 0 && fragments == 630 && smoke == 480 && sound == 1 && contacts == 1, $"Grenade Bomb produced mask {targets:X}, fragments {fragments}, smoke {smoke}, sounds {sound} and contacts {contacts}.");
    }

    private static void CheckHammerblow(bool lethal)
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), slot => slot == 0 ? new(0, 1024, 0) : default, _ => 400, () => ++calls * 97 & 32767)
        {
            JointPoint = (slot, _) => slot == 0 ? new(-300, -440, 1150) : new(425, -825, -721),
            ActorRoot = _ => new(345, 0, -580),
            ActorModel = _ => new(),
            ActorScale = _ => 4096,
            ShadowScale = _ => (1800, 2750)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleHammerblow(new(), 0, 16, lethal ? (ushort)16 : (ushort)0);
        int[] counts = new int[3];
        for (int tick = 0; tick <= 60; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 60) && state.ImpactTargets == (tick == 15 && !lethal ? 16 : 0), $"Hammerblow changed contact or lifetime at {tick}.");
            Check(tick == 15 ? state.PositionedSounds is [{ Sound: 355, Point: { X: -300, Y: -440, Z: 1150 } }] : state.PositionedSounds.Count == 0, "Hammerblow changed its sound.");
            foreach (Ff7BattlePrimaryBarretDraw draw in state.Draws.OfType<Ff7BattlePrimaryBarretDraw>())
            {
                counts[draw.Resource]++;
            }
            Check(state.ActorWrites.Count == (lethal && tick is >= 15 and < 35 ? 1 : 0), $"Hammerblow changed target movement at {tick}.");
            if (tick == 15)
            {
                if (lethal)
                {
                    Check(state.ActorWrites is [{ WorldX: -738, WorldY: -742, WorldZ: -580, ActorScale: 3892, Modifiers: { ShadowSuppressed: true, WorldRotation: { Z: 512 } } }], $"Hammerblow changed its first throw {state.ActorWrites[0]}.");
                    Check(state.Draws.OfType<Ff7BattlePrimaryWhirlsandShadowDraw>().Single() is { Position.X: -155, Shadow: { X: 1710, Z: 2613 } }, "Hammerblow changed the projected shadow.");
                }
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 16)
            {
                Ff7BattlePrimaryBarretDraw[] batch = state.Draws.OfType<Ff7BattlePrimaryBarretDraw>().ToArray();
                Check(batch[0] is { Resource: 0, Position: { X: -800, Y: -500, Z: 1150 }, Scale: 34, Basis.Right: { Y: 1, Z: -33 } }, $"Hammerblow changed its restored blow {batch[0]}.");
                Check(batch[1] is { Resource: 2, Position: { X: -800, Y: -402, Z: 1136 }, Scale: 8192, Frame: 1, Basis.Right: { X: 0, Y: 607, Z: -4050 } }, $"Hammerblow changed the first streak {batch[1]}.");
            }
            if (lethal && tick == 33)
            {
                Check(state.ActorWrites is [{ WorldX: -9738, WorldY: -5778, WorldZ: -580, ActorScale: 205 }], "Hammerblow changed its last throw.");
            }
            if (lethal && tick == 34)
            {
                Check(state.ActorWrites is [{ WorldX: 345, WorldY: 0, WorldZ: -580, ActorScale: 4096, Ready: true, Modifiers: { Visible: false, ShadowSuppressed: false, WorldRotation: null } }], "Hammerblow did not restore the retired target.");
            }
        }
        Check(calls == 20 && counts is [14, 29, 98], $"Hammerblow changed CRT {calls} or its layers {string.Join(',', counts)}.");
        state = Ff7BattlePrimaryEffects.ScheduleHammerblow(state, 0, 16, 0);
        for (int tick = 0; tick <= 15; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
        }
        Check(state.Draws.Count(draw => draw is Ff7BattlePrimaryBarretDraw { Resource: 2 }) == 2, "Hammerblow lost the retained caster frame.");
    }

    private static void CheckInstalledHammerblow(bool lethal)
    {
        int previousTick = -1;
        int stars = 0;
        int sounds = 0;
        int contacts = 0;
        int retired = 0;
        int scriptedReactions = 0;
        InstalledBattleCatalogTests.CheckLimit(0x8A, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previousTick)
            {
                return;
            }
            previousTick = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryHammerblowController>().FirstOrDefault() is { } controller)
            {
                Check(battle.Action is { Animation: 0x3F } && controller.Lethal == lethal, $"Hammerblow changed its original action or KO branch {controller}.");
            }
            stars += state.Draws.Count(draw => draw is Ff7BattlePrimaryBarretDraw { Attack: 0x8A, Resource: 2 });
            sounds += state.PositionedSounds.Count(receipt => receipt.Sound == 355);
            contacts += state.ImpactTargets != 0 ? 1 : 0;
            scriptedReactions += state.TargetReactions.Count(receipt => receipt is { Target: 4, RespectDeathMask: false });
            retired += state.ActorWrites.Count(write => write is { Ready: true, Modifiers.Visible: false, ActorScale: not null });
        }, actors =>
        {
            if (lethal)
            {
                actors[2] = actors[2] with { StatusProtection = 0 };
            }
        });
        Check(scriptedReactions == 1 && stars == 98 && sounds == 1 && contacts == (lethal ? 0 : 1) && retired == (lethal ? 1 : 0), $"Hammerblow produced {scriptedReactions} script reactions, {stars} stars, {sounds} sounds, {contacts} contacts and {retired} removals.");
    }

    private static void CheckSatelliteBeam()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 313, () => ++calls * 97 & 32767)
        {
            JointPoint = (target, _) => target is 4 or 5 ? new(425, -825, -721) : throw new InvalidOperationException(),
            CurrentCamera = () => new(default, System.Numerics.Vector3.UnitZ)
        };
        int[] counts = new int[11];
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSatelliteBeam(new(), 0, 0x30, new(355, 0, -580), 0);
        for (int tick = 0; tick <= 136; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 136) && state.ImpactTargets == (tick == 91 ? 16 : tick == 96 ? 32 : 0), $"Satellite Beam changed lifetime or contact at {tick}.");
            Check(tick == 18 ? state.PositionedSounds is [{ Sound: 582, FallbackPan: 64, Point: null }] : state.PositionedSounds.Count == 0, "Satellite Beam changed its sound.");
            Ff7BattlePrimarySatelliteBeamDraw[] batch = state.Draws.Cast<Ff7BattlePrimarySatelliteBeamDraw>().ToArray();
            foreach (Ff7BattlePrimarySatelliteBeamDraw draw in batch)
            {
                counts[draw.Resource + 2]++;
            }
            if (tick == 22)
            {
                Check(batch.Single(draw => draw.Resource == -2) is { Position: { X: 408, Y: -794, Z: -502 } }, "Satellite Beam changed the crosshair path.");
            }
            if (tick == 23)
            {
                Check(batch.First(draw => draw.Resource == 4) is { OffsetX: 97, OffsetY: 74, Scale: 4096 }, "Satellite Beam changed lock offsets.");
            }
            if (tick == 91)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 92)
            {
                Check(batch.First(draw => draw.Resource == 5) is { Position: { X: 569, Y: -717, Z: -968 }, Rotation: { X: 10, Y: 43 } }, "Satellite Beam changed the first restored rock.");
                Check(batch.First(draw => draw.Resource == 8) is { Position: { X: -2160, Y: 0, Z: -2998 }, Scale: 614 }, "Satellite Beam changed a scattered flash.");
            }
        }
        Check(calls == 484 && counts is [125, 66, 436, 200, 120, 216, 230, 1350, 120, 120, 170], $"Satellite Beam changed CRT {calls} or its layers {string.Join(',', counts)}.");
    }

    private static void CheckInstalledSatelliteBeam()
    {
        int previousTick = -1;
        int shots = 0;
        int sound = 0;
        List<int> targets = [];
        InstalledBattleCatalogTests.CheckLimit(0x8B, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previousTick)
            {
                return;
            }
            previousTick = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimarySatelliteBeamController>().Any())
            {
                Check(battle.Action is { Animation: 0x40 }, "Satellite Beam lost its original action.");
            }
            shots += state.Draws.Count(draw => draw is Ff7BattlePrimarySatelliteBeamDraw { Resource: 1 });
            sound += state.PositionedSounds.Count(receipt => receipt.Sound == 582);
            targets.AddRange(state.TargetReactions.Select(receipt => receipt.Target));
        });
        Check(shots == 200 && sound == 1 && targets is [4, 5], $"Satellite Beam produced {shots} beams, {sound} sounds and contacts {string.Join(',', targets)}.");
    }

    private static void CheckUngarmax()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => new(0, 1024, 0), _ => 313, () => ++calls * 97 & 32767)
        {
            JointPoint = (_, _) => new(425, -825, -721),
            ActorRoot = slot => new(slot * 100, 0, 0),
            WeaponPoint = (_, point) => point + new System.Numerics.Vector3(-100, -340, 500)
        };
        int[] times = [8, 10, 12, 14, 16, 18, 22, 24, 26, 28, 30, 32, 35, 37, 39, 41, 43, 45];
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleUngarmax(new(), 0, [4, 5, 4, 5, 4, 5, 4, 5, 4, 5, 4, 5, 4, 5, 4, 5, 4, 5]);
        int[] counts = new int[5];
        for (int tick = 0; tick <= 53; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int row = Array.IndexOf(times, tick);
            Check(state.HasCallbacks == (tick < 52) && state.ImpactTargets == 0, $"Ungarmax changed lifetime at {tick}.");
            Check(row < 0 ? state.TargetReactions.Count == 0 : state.TargetReactions is [{ RespectDeathMask: false } receipt] && receipt.Row == row && receipt.Target == 4 + row % 2, $"Ungarmax changed row order at {tick}.");
            if (row >= 0)
            {
                Check(state.PositionedSounds[^1] is { Sound: 15, Channel: 2 } hit && hit.Point?.X == (4 + row % 2) * 100, "Ungarmax lost the target pan.");
            }
            if (tick == 8)
            {
                Check(state.PositionedSounds is [{ Sound: 273, Channel: 1 }, { Sound: 15, Channel: 2 }], "Ungarmax changed the initial channel order.");
                Check(state.Draws[0] is Ff7BattlePrimaryBarretDraw { Resource: 2, Position.Z: 350, Basis.Up.Z: -12288 } && state.Draws[1] is Ff7BattlePrimaryBarretDraw { Resource: 1, Position.Z: -150, Basis.Right.Z: -1024 }, "Ungarmax changed the paired weapon geometry.");
                Check(state.Draws[2] is Ff7BattlePrimaryBarretDraw { Resource: 0, Position: { X: 366, Y: -787, Z: -586 }, DepthOffset: 313 }, "Ungarmax lost the target scatter.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 9)
            {
                Check(state.Draws[1] is Ff7BattlePrimaryBarretDraw { Resource: 4, Weight: 204, Position: { X: 472, Y: -520, Z: -340 } }, $"Ungarmax changed its first spark {state.Draws[1]}.");
            }
            if (tick == 46)
            {
                Check(state.PositionedSounds is [{ Sound: 0, Channel: 1, FallbackPan: 64 }], "Ungarmax did not stop the weapon channel.");
            }
            foreach (Ff7BattlePrimaryBarretDraw draw in state.Draws.Cast<Ff7BattlePrimaryBarretDraw>())
            {
                counts[draw.Resource]++;
            }
        }
        Check(calls == 1134 && counts is [18, 18, 18, 144, 1350], $"Ungarmax changed CRT {calls} or its layers {string.Join(',', counts)}.");
    }

    private static void CheckInstalledUngarmax()
    {
        int previousTick = -1;
        int sparks = 0;
        int hits = 0;
        int shots = 0;
        byte[]? rows = null;
        InstalledBattleCatalogTests.CheckLimit(0x8C, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previousTick)
            {
                return;
            }
            previousTick = state.Tick;
            if (rows is null && state.Slots.OfType<Ff7BattlePrimaryUngarmaxController>().FirstOrDefault() is { } controller)
            {
                Check(battle.Action is { Animation: 0x41 }, "Ungarmax lost its original action.");
                rows = controller.Rows.ToArray();
            }
            foreach (Ff7BattlePrimaryReactionReceipt receipt in state.TargetReactions)
            {
                Check(receipt.Row == hits && rows![hits] == receipt.Target, $"Ungarmax repeated or skipped row {hits}.");
                hits++;
            }
            shots += state.PositionedSounds.Count(receipt => receipt is { Sound: 15, Channel: 2 });
            sparks += state.Draws.Count(draw => draw is Ff7BattlePrimaryBarretDraw { Attack: 0x8C, Resource: 4 });
        });
        Check(rows is { Length: 18 } && hits == 18 && shots == 18 && sparks == 1350, $"Ungarmax produced {hits} contacts, {shots} shots and {sparks} sparks.");
    }

    private static void CheckCatastrophe()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 313, () => ++calls * 97 & 32767)
        {
            ActorRoot = _ => default,
            JointPoint = (_, _) => new(425, -825, -721),
            WeaponPoint = (_, point) => point + new System.Numerics.Vector3(-100, -340, 500)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleCatastrophe(new(), 0, 0x30, [5, 4, 5, 4, 5, 4, 5, 4, 5, 4], new(355, 0, -580), default);
        int[] counts = new int[7];
        int hits = 0;
        int dust = 0;
        List<byte> pulse = [];
        for (int tick = 0; tick <= 219; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 219), $"Catastrophe changed its lifetime at {tick}.");
            foreach (Ff7BattlePrimaryCatastropheDraw draw in state.Draws.OfType<Ff7BattlePrimaryCatastropheDraw>())
            {
                counts[draw.Resource]++;
            }
            foreach (Ff7BattlePrimaryMindblowPulseDraw flash in state.Draws.OfType<Ff7BattlePrimaryMindblowPulseDraw>())
            {
                pulse.Add(flash.Brightness);
            }
            dust += state.SecondaryCallbacks.Count;
            foreach (Ff7BattlePrimaryReactionReceipt receipt in state.TargetReactions)
            {
                Check(tick == 102 + hits * 9 && receipt.Target == (hits < 5 ? 4 : 5) && receipt.Row == hits % 5 * 2 + (hits < 5 ? 1 : 0), $"Catastrophe reordered row {hits} at {tick}.");
                hits++;
            }
            if (tick == 30)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryCatastropheDraw { Resource: 5, Position: { X: -100, Y: -340, Z: 350 }, Scale: 2339 }, "Catastrophe changed its first plume.");
            }
            if (tick == 98 || tick == 197)
            {
                Ff7BattlePrimaryCatastropheBeam beam = state.Slots.OfType<Ff7BattlePrimaryCatastropheBeam>().Single();
                Check(tick == 98 ? beam is { Position: { X: -319, Z: -1372 }, Length: 579 } : beam is { Position: { X: 210, Z: -893 }, Length: 434 }, $"Catastrophe changed the beam at {tick} to {beam}.");
            }
            if (tick == 110)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(calls == 3190 && hits == 10 && dust == 16 && state.StageTransparency == 0, $"Catastrophe changed CRT {calls}, hits {hits}, dust {dust} or stage.");
        Check(counts is [115, 8, 30, 2400, 2400, 1680, 3240], $"Catastrophe changed its layers {string.Join(',', counts)}.");
        Check(pulse is [64, 128, 192, 255, 255, 204, 153, 102, 51], $"Catastrophe changed its flash {string.Join(',', pulse)}.");
    }

    private static void CheckInstalledCatastrophe()
    {
        Ff7Installation installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
        IReadOnlyList<short> script = Ff7PcExecutableData.LoadBattleActorModelResources(installation).CatastropheCamera!.Value;
        Ff7BattleSummonCameraContext context = new(0x8D, Ff7PcExecutableData.LoadBattlePlacement(installation).Angles);
        Ff7BattleSummonCameraState camera = new();
        for (int tick = 0; tick <= 217; tick++)
        {
            camera = Ff7BattleSummonCamera.Advance(camera, script, context);
            Check(camera.Retired == (tick == 217), $"Catastrophe changed camera retirement at {tick}.");
            if (tick == 10)
            {
                Check(camera.Position.Point.Z == 1927 && camera.Focus.Point.Y == -694, $"Catastrophe changed the takeoff easing to {camera.Position.Point}, {camera.Focus.Point}.");
            }
            if (tick == 145)
            {
                Check(camera.Position.Point == new Ff7BattleCameraPoint(-2616, -11725, -9185), $"Catastrophe changed the orbit to {camera.Position.Point}.");
            }
            if (tick == 197)
            {
                Check(camera.Position is { Point: { X: -3000, Y: -575, Z: 3000 }, Actor: 0 }, "Catastrophe lost its landing anchor.");
            }
        }
        int previousTick = -1;
        int hits = 0;
        int active = 0;
        List<ushort> sounds = [];
        InstalledBattleCatalogTests.CheckLimit(0x8D, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previousTick)
            {
                return;
            }
            previousTick = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryCatastropheController>().FirstOrDefault() is { } controller)
            {
                Check(battle.Action is { Animation: 0x42 }, "Catastrophe lost its original action.");
                active = controller.Age;
                hits += state.TargetReactions.Count;
                foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds)
                {
                    sounds.Add(sound.Sound);
                }
            }
        });
        Check(active == 218 && hits == 10 && sounds is [396, 386, 56], $"Catastrophe stopped at {active} with {hits} hits and sounds {string.Join(',', sounds)}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
