using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeRedLimitsTests
{
    public static void Run()
    {
        CheckStardustRay();
        CheckLunaticHigh();
        CheckEarthRave();
        CheckCosmoMemory();
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalledStardustRay();
            CheckInstalledLunaticHigh();
            CheckInstalledEarthRave();
            CheckInstalledCosmoMemory();
        }
    }

    private static void CheckStardustRay()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 313, () => ++calls * 97 & 32767)
        {
            JointPoint = (_, _) => new(425, -825, -721)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleStardustRay(new(), new(355, 0, -580), [5, 4, 5, 4, 5, 4, 5, 4, 5, 4]);
        int[] counts = new int[7];
        int rays = 0;
        int hits = 0;
        for (int tick = 0; tick <= 87; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 87) && state.HideScene == (tick is >= 8 and < 72), $"Stardust Ray changed scene visibility or lifetime at {tick}.");
            foreach (Ff7BattlePrimaryStardustRayDraw draw in state.Draws.OfType<Ff7BattlePrimaryStardustRayDraw>())
            {
                if (draw.Resource is >= 1 and <= 3)
                {
                    foreach (Ff7BattleStardustParticle particle in draw.Particles)
                    {
                        if (particle.Scale != 0)
                        {
                            counts[draw.Resource]++;
                            rays += particle.Rays * 2;
                        }
                    }
                }
                else
                {
                    counts[draw.Resource]++;
                }
                if (tick == 32 && draw.Resource == 3)
                {
                    Check(draw.Particles[0] is { Position: { X: 422, Y: -4320, Z: -428 }, Velocity: { X: 21, Y: 301, Z: 49 }, Scale: 3701, Rays: 3 }, $"Stardust Ray changed its first cluster {draw.Particles[0]}.");
                }
            }
            if (tick == 40)
            {
                Ff7BattlePrimaryStardustRayDraw first = state.Draws.OfType<Ff7BattlePrimaryStardustRayDraw>().First(draw => draw.Resource == 6);
                Check(first is { Position: { X: 360, Y: -793, Z: -592 }, Scale: 2021 }, $"Stardust Ray changed its first impact {first}.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 64)
            {
                Ff7BattlePrimaryStardustRayDraw streak = state.Draws.OfType<Ff7BattlePrimaryStardustRayDraw>().Single(draw => draw.Resource == 4);
                Check(streak.Position is { X: -29, Y: -20 }, $"Stardust Ray changed the camera-space streak {streak.Position}.");
            }
            foreach (Ff7BattlePrimaryReactionReceipt receipt in state.TargetReactions)
            {
                Check(tick == 40 + hits * 4 && receipt.Target == 5 - hits % 2 && receipt.Row == hits, $"Stardust Ray changed row {hits} at {tick}.");
                hits++;
            }
        }
        Check(calls == 2850 && rays == 37740 && hits == 10 && counts is [65, 2670, 2608, 3737, 21, 130, 800], $"Stardust Ray changed CRT {calls}, rays {rays}, hits {hits}, draws {string.Join(',', counts)}.");
    }

    private static void CheckInstalledStardustRay()
    {
        int previousTick = -1;
        int hits = 0;
        List<ushort> sounds = [];
        InstalledBattleCatalogTests.CheckLimit(0xA6, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previousTick)
            {
                return;
            }
            previousTick = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryStardustRayController>().Any())
            {
                Check(battle.Action is { Animation: 0x3F }, $"Stardust Ray changed action {battle.Action?.Animation}.");
                hits += state.TargetReactions.Count;
            }
            foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds)
            {
                sounds.Add(sound.Sound);
            }
        });
        Check(hits == 10 && sounds is [296, 613, 0], $"Stardust Ray produced {hits} hits and sounds {string.Join(',', sounds)}.");
    }

    private static void CheckLunaticHigh()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 313, () => ++calls * 97 & 32767)
        {
            JointPoint = (_, _) => new(425, -825, -721),
            TargetMaskCenter = _ => new(355, 0, -580)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleLunaticHigh(new(), 1);
        int[] counts = new int[3];
        for (int tick = 0; tick <= 41; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 41) && state.ImpactTargets == (tick == 35 ? 1 : 0), $"Lunatic High changed impact or lifetime at {tick}.");
            if (tick == 7)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryLunaticHighDraw { Resource: 1, Scale: 6695, Frame: 6, Weight: 192 }, $"Lunatic High changed first model {state.Draws[0]}.");
                Check(state.Draws[2] is Ff7BattlePrimaryLunaticHighDraw clouds && clouds.Smoke[0] is { Position: { X: 1349, Y: -140, Z: -581 }, Velocity: { X: 57, Y: -28, Z: 10 }, Scale: 3496 }, "Lunatic High changed its initial cloud trajectory.");
            }
            if (tick == 16)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 30)
            {
                Check(state.Draws[2] is Ff7BattlePrimaryLunaticHighDraw clouds && clouds.Smoke[0] is { Position: { X: -707, Y: -240, Z: -688 }, Frame: 12, Scale: 3840 }, "Lunatic High changed its recycled trajectory.");
            }
            if (tick == 40)
            {
                Check(state.PositionedSounds is [{ Sound: 0, Point: { X: 355, Z: -580 } }] && state.StageTransparency == 0 && state.StageRed == 0, "Lunatic High did not restore the stage and sound.");
            }
            foreach (Ff7BattlePrimaryLunaticHighDraw draw in state.Draws.OfType<Ff7BattlePrimaryLunaticHighDraw>())
            {
                counts[draw.Resource] += draw.Resource == 0 ? draw.Smoke.Count(particle => particle.Scale > 0) : 1;
            }
        }
        Check(calls == 475 && counts is [1520, 31, 31], $"Lunatic High changed CRT {calls} or its layers {string.Join(',', counts)}.");
    }

    private static void CheckInstalledLunaticHigh()
    {
        int previousTick = -1;
        ushort targets = 0;
        ushort impacts = 0;
        int stop = 0;
        InstalledBattleCatalogTests.CheckLimit(0xA7, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previousTick)
            {
                return;
            }
            previousTick = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryLunaticHighController>().FirstOrDefault() is { } controller)
            {
                Check(battle.Action is { Animation: 0x3D }, $"Lunatic High changed action {battle.Action?.Animation}.");
                targets = controller.Targets;
            }
            impacts |= state.ImpactTargets;
            stop += state.PositionedSounds.Count(sound => sound.Sound == 0);
        });
        Check(targets != 0 && impacts == targets && stop == 1, $"Lunatic High selected {targets:X} and applied {impacts:X} with {stop} stops.");
    }

    private static void CheckEarthRave()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 313, () => ++calls * 97 & 32767)
        {
            ActorRoot = slot => slot == 0 ? new(-200, 0, 1800) : new(425, 0, -721),
            ActorHomeYaw = _ => 256,
            ActorScale = _ => 4096,
            JointPoint = (_, _) => new(425, -825, -721),
            JointSelector = (_, selector) => selector
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleEarthRave(new(), 0, [5, 4, 5, 4, 5], [115, 115, 115, 115, 115]);
        int[] counts = new int[5];
        int dust = 0;
        int hits = 0;
        int[] impacts = [36, 50, 66, 89, 109];
        for (int tick = 0; tick <= 136; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 136), $"Earth Rave changed lifetime at {tick}.");
            if (tick != 136)
            {
                Ff7BattleActorModelWrite movement = state.ActorWrites.Single();
                bool matches = tick switch
                {
                    0 => movement is { WorldX: -200, WorldZ: 1800, WorldYaw: 3937 },
                    15 => movement is { WorldX: -188, WorldZ: 1751, WorldYaw: 3937 },
                    20 => movement is { WorldX: -128, WorldZ: 1506, WorldYaw: 3937 },
                    23 => movement is { WorldX: 274, WorldZ: -114, WorldYaw: 3937 },
                    40 => movement is { WorldX: 664, WorldZ: -1299, WorldYaw: 2304 },
                    114 => movement is { WorldX: 556, WorldZ: -912, WorldYaw: 2304 },
                    >= 122 => movement is { WorldX: -200, WorldZ: 1800, WorldYaw: 2304 },
                    _ => true
                };
                Check(matches && movement.WorldY == 0, $"Earth Rave changed movement at {tick} to {movement}.");
            }
            dust += state.SecondaryCallbacks.OfType<Ff7BattleFootDustEmitter>().Count();
            foreach (Ff7BattlePrimaryReactionReceipt receipt in state.TargetReactions)
            {
                Check(tick == impacts[hits] && receipt.Target == 5 - hits % 2 && receipt.Row == hits, $"Earth Rave changed row {hits} at {tick}.");
                hits++;
            }
            foreach (Ff7BattlePrimaryEarthRaveDraw draw in state.Draws.OfType<Ff7BattlePrimaryEarthRaveDraw>())
            {
                int group = draw.Resource switch
                {
                    <= 1 => draw.Resource,
                    < 6 => 2,
                    < 10 => 3,
                    _ => 4
                };
                if (group == 1 && counts[group] == 0)
                {
                    Check(tick == 37 && draw.Particles[0] is { Position: { X: 422, Y: -731, Z: -730 }, Velocity: { X: -58, Y: -82, Z: 86 }, Gravity: 17, Scale: 2700 }, $"Earth Rave changed its first magma droplet at {tick} to {draw.Particles[0]}.");
                }
                if (group == 2 && counts[group] == 0)
                {
                    Check(tick == 89 && draw.Position is { X: -60, Y: -552, Z: -1012 }, $"Earth Rave changed its initial rock at {tick} to {draw.Position}.");
                }
                counts[group] += group == 1 ? draw.Particles.Length : 1;
            }
            if (tick == 68)
            {
                Ff7BattlePrimaryEarthRaveDraw first = state.Draws.OfType<Ff7BattlePrimaryEarthRaveDraw>().First(draw => draw.Resource == 0);
                Check(first.Position is { X: 244, Y: -956, Z: -802 }, $"Earth Rave changed first moving shard to {first.Position}.");
            }
            if (tick == 90)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(calls == 1351 && dust == 9 && hits == 5 && counts is [576, 1875, 230, 161, 18], $"Earth Rave changed CRT {calls}, dust {dust}, hits {hits}, draws {string.Join(',', counts)}.");
        calls = 0;
        hits = 0;
        state = Ff7BattlePrimaryEffects.ScheduleEarthRave(new(), 0, [5, 4, 5, 4, 5], [-1, -1, -1, -1, -1]);
        for (int tick = 0; tick <= 136; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            hits += state.TargetReactions.Count;
            Check(state.Draws.OfType<Ff7BattlePrimaryEarthRaveDraw>().All(draw => draw.Resource == 1), $"Earth Rave spawned a rock, cone or shard for a miss at {tick}.");
        }
        Check(calls == 960 && hits == 5 && !state.HasCallbacks, $"Earth Rave miss changed CRT {calls} or row count {hits}.");
    }

    private static void CheckInstalledEarthRave()
    {
        int previousTick = -1;
        int hits = 0;
        List<ushort> sounds = [];
        InstalledBattleCatalogTests.CheckLimit(0xA8, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previousTick)
            {
                return;
            }
            previousTick = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryEarthRaveController>().FirstOrDefault() is { } controller)
            {
                Check(battle.Action is { Animation: 0x41 }, $"Earth Rave changed action {battle.Action?.Animation}.");
                foreach (Ff7BattlePrimaryReactionReceipt receipt in state.TargetReactions)
                {
                    Check(receipt.Row == hits && receipt.Target == controller.Rows[hits], $"Earth Rave changed the resolved row {hits}.");
                    hits++;
                }
                foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds)
                {
                    sounds.Add(sound.Sound);
                }
            }
        });
        Check(hits == 5 && sounds is [344, 109, 109, 141, 399, 152, 399, 152], $"Earth Rave produced {hits} hits and sounds {string.Join(',', sounds)}.");
    }

    private static void CheckCosmoMemory()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 313, () => ++calls * 97 & 32767)
        {
            JointPoint = (source, joint) => source == 0 && joint == 10 ? new(425, -825, -721) : throw new InvalidOperationException(),
            TargetMaskCenter = mask => mask == 0x30 ? new(355, 0, -580) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleCosmoMemory(new(), 0, 0x30);
        int[] counts = new int[32];
        int flashes = 0;
        for (int tick = 0; tick <= 261; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == (tick == 230 ? 0x30 : 0) && state.ClearCameraActiveAction == (tick == 249), $"Cosmo Memory changed its hit or camera release at {tick}.");
            int shake = tick is >= 170 and < 230 ? (tick % 2 == 0 ? 64 : -64) : 0;
            Check(state.CameraFocusYDelta == shake, $"Cosmo Memory changed camera offset at {tick}.");
            if (tick is >= 16 and < 249)
            {
                Check(state.StageTransparency == 4096, $"Cosmo Memory changed stage visibility at {tick}.");
            }
            if (tick == 40)
            {
                Ff7BattlePrimaryCosmoMemoryDraw star = state.Draws.OfType<Ff7BattlePrimaryCosmoMemoryDraw>().First(draw => draw.Resource == 0);
                Check(star.Position is { X: -75, Y: -1522, Z: -454 } && star.Basis!.Right is { X: 6221, Y: 14868, Z: -5208 }, $"Cosmo Memory changed star position or rotation {star}.");
                Ff7BattlePrimaryCosmoMemoryDraw streak = state.Draws.OfType<Ff7BattlePrimaryCosmoMemoryDraw>().Single(draw => draw.Resource == 3);
                Check(streak.Position is { X: 1584, Y: -2417, Z: 3060 } && streak.Basis!.Forward is { X: 525, Y: 12153, Z: 1731 }, $"Cosmo Memory changed its first streak {streak}.");
            }
            if (tick == 64)
            {
                Ff7BattleParticlePoint[] dots = state.Draws.OfType<Ff7BattlePrimaryCosmoMemoryDraw>().Where(draw => draw.Resource == 28).Select(draw => draw.OrbitPoint(0)).ToArray();
                Check(dots is [{ X: 44, Y: -1795, Z: -567 }, { X: 615, Y: -2118, Z: -503 }, { X: 616, Y: -1471, Z: -631 }], $"Cosmo Memory changed its three orbits {string.Join(',', dots.AsEnumerable())}.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 170)
            {
                Ff7BattlePrimaryCosmoMemoryDraw rock = state.Draws.OfType<Ff7BattlePrimaryCosmoMemoryDraw>().Single(draw => draw.Resource is >= 15 and <= 18);
                Check(rock.Resource == 17 && rock.Position is { X: 744, Y: 0, Z: -671 }, $"Cosmo Memory changed the first rock {rock}.");
            }
            foreach (Ff7BattlePrimaryCosmoMemoryDraw draw in state.Draws.OfType<Ff7BattlePrimaryCosmoMemoryDraw>())
            {
                counts[draw.Resource] += draw.Resource == 28 ? 16 : 1;
            }
            foreach (Ff7BattleTimedBillboard billboard in state.SecondaryCallbacks.OfType<Ff7BattleTimedBillboard>())
            {
                Check(billboard is { Bank: Ff7BattleBillboardBank.CosmoMemory, Duration: 8, IsValid: true }, $"Cosmo Memory changed the secondary effect {billboard}.");
                if (counts[29] == 0 && billboard.Resource == 29)
                {
                    Check(tick == 48 && billboard.Position is { X: 549, Y: -1886, Z: -342 }, $"Cosmo Memory changed the initial streak endpoint {billboard.Position}.");
                }
                counts[billboard.Resource]++;
            }
            flashes += state.Draws.OfType<Ff7BattlePrimaryGeyserFlashDraw>().Count();
        }
        Check(calls == 570 && flashes == 60 && !state.HasCallbacks && state.StageTransparency == 0, $"Cosmo Memory changed CRT {calls}, flashes {flashes}, callbacks {state.HasCallbacks} or stage {state.StageTransparency}.");
        Check(counts[..6] is [360, 150, 150, 810, 30, 30] && counts[6..14].Sum() == 30 && counts[14] == 180 && counts[15..19].Sum() == 500 && counts[19..27].Sum() == 60 && counts[27..] is [60, 5760, 90, 150, 240], $"Cosmo Memory changed draws {string.Join(',', counts)}.");
    }

    private static void CheckInstalledCosmoMemory()
    {
        int previousTick = -1;
        ushort targets = 0;
        ushort impacts = 0;
        List<(ushort Sound, int Channel)> sounds = [];
        InstalledBattleCatalogTests.CheckLimit(0xA9, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previousTick)
            {
                return;
            }
            previousTick = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryCosmoMemoryController>().FirstOrDefault() is { } controller)
            {
                Check(battle.Action is { Animation: 0x42 }, $"Cosmo Memory changed action {battle.Action?.Animation}.");
                targets = controller.Targets;
            }
            impacts |= state.ImpactTargets;
            foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds)
            {
                sounds.Add((sound.Sound, sound.Channel));
            }
        });
        Check(targets != 0 && impacts == targets && sounds is [(296, 1), (426, 2), (386, 1), (525, 1), (602, 2)], $"Cosmo Memory selected {targets:X} and applied {impacts:X} with sounds {string.Join(',', sounds)}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
