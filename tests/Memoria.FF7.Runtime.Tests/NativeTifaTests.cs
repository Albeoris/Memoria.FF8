using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static partial class InstalledBattleCatalogTests
{
    private sealed record TifaTest(int Learned, byte[] Hits)
    {
        public ushort LearnedMask
        {
            get
            {
                int mask = 0;
                for (int i = 0; i < Learned; i++)
                {
                    mask |= 1 << (i / 2 * 3 + i % 2);
                }
                return (ushort)mask;
            }
        }

        public bool Confirm(Ff7BattleSession battle, IReadOnlyList<byte> symbols)
        {
            if (battle.Capture().BeatRush is not { } selection || selection.Reel.InputDelay > 1)
            {
                return false;
            }
            var reel = selection.Reel;
            int index = reel.Rows.Count(row => row.Stopped);
            Ff7BeatRushReel next = reel.Advance(true);
            if ((next.Rows[index].Position & 3) != 0)
            {
                return false;
            }
            var result = next.ReadVisibleSymbols(symbols)[index];
            return (result.Symbol != Ff7BeatRushSlot.Miss) == Hits.Contains(result.Technique);
        }
    }

    public static void CheckTifa(int learned, byte[] hits, Action<Ff7BattleSession> observe)
    {
        byte command = (byte)(0x95 + (learned - 1) / 2 * 2);
        Run(true, command, observe, tifa: new(learned, hits));
    }
}

internal static class NativeTifaTests
{
    public static void Run()
    {
        CheckSequence(1);
        CheckSequence(2);
        CheckMeteodrive();
        CheckDolphin();
        CheckMeteor();
        CheckFinalHeaven(1, 109, 0xB5D94230);
        CheckFinalHeaven(2, 114, 0x84FE13ED);
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Tifa. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        CheckInstalled(7, [0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0x9B], 109);
        CheckInstalled(7, [0x95, 0x97, 0x9B], 113);
    }

    private static void CheckInstalled(int learned, byte[] expected, int landingAge)
    {
        List<int> contacts = [];
        int dust = 0;
        int lastTick = -1;
        (int Clip, int Frame)? held = null;
        int paused = 0;
        InstalledBattleCatalogTests.CheckTifa(learned, expected, battle =>
        {
            if (battle.PrimaryEffects is not { } primary || primary.Tick == lastTick)
            {
                return;
            }
            lastTick = primary.Tick;
            if (primary.Slots.OfType<Ff7BattlePrimaryTifaController>().SingleOrDefault() is { Technique: 6, Age: >= 69 and <= 82 } final)
            {
                var current = battle.VisualPose(final.Source);
                held ??= current;
                Check(held == current, "Final Heaven advanced the pose inside the charge hold.");
                paused++;
            }
            dust += primary.SecondaryCallbacks.OfType<Ff7BattleFootDustEmitter>().Count();
            if (primary.ImpactTargets > 0)
            {
                Check(battle.Action?.Command.TargetMask == primary.ImpactTargets && battle.DisplayedHit?.Target is { } target && primary.ImpactTargets == 1 << target, $"Tifa changed the resolved contact target. {primary.ImpactTargets:X}, mask {battle.Action?.Command.TargetMask:X}, target {battle.DisplayedHit?.Target}");
                var controller = primary.Slots.OfType<Ff7BattlePrimaryTifaController>().SingleOrDefault();
                int attack = 0x95 + (controller?.Technique ?? 0);
                int age = controller?.Age ?? primary.Slots.OfType<Ff7BattlePrimaryBeatRushController>().Single().Age;
                int expectedAge = attack switch { 0x95 => 12, 0x96 => 13, 0x97 => 6, 0x98 => 43, 0x99 => 11, 0x9A => 55, 0x9B => landingAge, _ => -1 };
                Check(age == expectedAge + 1, $"Tifa changed the installed contact age of {attack:X2} to {age - 1}.");
                contacts.Add(attack);
            }
        });
        int expectedDust = 2 + expected.Count(id => id is 0x96 or 0x98) + 2 * expected.Count(id => id is 0x99 or 0x9A) + 8 * expected.Count(id => id == 0x9B);
        Check(expected.Select(id => (int)id).SequenceEqual(contacts) && dust == expectedDust && paused == 14, $"Tifa changed the installed strike order or dust emitters. Contacts {string.Join(',', contacts)}, dust {dust}, paused {paused}.");
    }

    private static void CheckFinalHeaven(uint seed, int impact, uint result)
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8], CrtSeed: seed));
        var context = ThrowContext(random, () => tick) with { JointPoint = (slot, _) => slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400) };
        short landing = (short)(seed == 1 ? 0 : -300);
        var state = Ff7BattlePrimaryEffects.ScheduleTifa(new() { TifaLandingHeight = landing }, 0, 16, 6);
        int[] counts = new int[16];
        int charge = 0;
        int lines = 0;
        int arcs = 0;
        int trails = 0;
        for (; tick <= 125; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 125) && state.ClearCameraActiveAction == (tick == 125) && state.ImpactTargets == (tick == impact ? 16 : 0), $"Final Heaven changed its impact or camera timing at {tick}.");
            int fade = tick < 16 ? tick * 128 : tick < 117 ? 2048 : (125 - tick) * 256;
            Check(state.StageTransparency == fade, "Final Heaven left a stage fade.");
            foreach (var draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryTifaStreakDraw:
                        lines++;
                        break;
                    case Ff7BattlePrimaryTifaArcDraw arc:
                        if (++arcs == 1 && seed == 1)
                        {
                            Check(arc.A == new Ff7BattleHomingVector(3323, 1355, 10277) && arc.B == new Ff7BattleHomingVector(3396, 1443, 10231), $"Final Heaven changed the charging arc. {arc}");
                        }
                        if (arcs == 231 && seed == 1)
                        {
                            Check(arc.A == new Ff7BattleHomingVector(-2186, 388, 9328) && arc.B == new Ff7BattleHomingVector(-2254, 306, 9279), $"Final Heaven changed the final arc. {arc}");
                        }
                        break;
                    case Ff7BattlePrimaryTifaTrailDraw:
                        trails++;
                        break;
                    case Ff7BattlePrimaryTifaChargeDraw glow:
                        if (tick == 68)
                        {
                            Check(glow.Scale == 1621 && glow.Arena is { Divisor: 15, Reverse: true }, "Final Heaven did not start a capture on the hold frame.");
                        }
                        if (tick == 88)
                        {
                            Check(glow.Fade == 4096 && glow.Scale == 115, $"Final Heaven changed the last glow. {glow}");
                        }
                        charge++;
                        break;
                    case Ff7BattlePrimaryTifaModelDraw model:
                        counts[model.Resource]++;
                        if (model.Resource >= 13)
                        {
                            Check(model.Shadow ? model.Position.Y == 0 && model.Weight == 0 : model.Arena == new Ff7BattleTifaArena(500, 7400, 15, true), "Final Heaven lost the rock capture or shadow.");
                        }
                        break;
                }
            }
            if (tick is >= 84 and <= 86)
            {
                Check(state.ActorWrites.Single(write => write.Target == 0) is { WorldX: -167, WorldZ: 6600 }, "Final Heaven lost the source approach.");
            }
            if (tick == 34)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 90 || tick == impact || tick == 120)
            {
                var target = state.ActorWrites.Single(write => write.Target == 4);
                if (tick == 90)
                {
                    if (seed == 1)
                    {
                        Check(target is { WorldX: 521, WorldY: -384, WorldZ: 7535, Modifiers.WorldRotation.X: 257 }, $"Final Heaven changed the throw axis. {target}");
                    }
                    state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                }
                else if (tick == impact)
                {
                    Check(target.WorldY == landing && target.Modifiers?.WorldRotation?.X == 2048, "Final Heaven lost the previous throw height.");
                }
                else
                {
                    Check(target is { WorldX: 500, WorldY: 0, WorldZ: 7400, Modifiers: { WorldRotation: null, ShadowSuppressed: false } }, "Final Heaven did not restore the actor.");
                }
            }
        }
        Check(charge == 77 && lines == (seed == 1 ? 1988 : 1965) && arcs == 231 && trails == 18 && counts[5] == 3 && counts[11] == 19 && counts[12] == 57 && random.Capture().CrtSeed == result, $"Final Heaven changed draw order or stream. {charge}, {lines}, {arcs}, {trails}, {string.Join(',', counts)}, {random.Capture().CrtSeed:X8}");
        int[] rocks = seed == 1 ? [932, 898, 700] : [1006, 590, 934];
        Check(counts[13..].SequenceEqual(rocks), $"Final Heaven changed its debris. {string.Join(',', counts)}");
    }

    private static void CheckMeteor()
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        var context = ThrowContext(random, () => tick) with { WeaponRotation = _ => new(0, 0, 512) };
        var state = Ff7BattlePrimaryEffects.ScheduleTifa(new(), 0, 16, 5);
        int[] counts = new int[9];
        for (; tick <= 69; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 69) && state.ImpactTargets == (tick == 55 ? 16 : 0), "Meteor Strike changed the contact timing.");
            foreach (var model in state.Draws.OfType<Ff7BattlePrimaryTifaModelDraw>())
            {
                counts[model.Resource]++;
                if (model.Resource == 6)
                {
                    Check(model.Palette == ((tick - 45) & 1), "Meteor Strike lost the alternating palette.");
                }
            }
            if (tick is 31 or 48 or 60)
            {
                var source = state.ActorWrites.Single(write => write.Target == 0);
                Check(source.WorldY == (tick == 31 ? -840 : tick == 48 ? 466 : 0), "Meteor Strike changed the jump height.");
            }
            if (tick is 44 or 45 or 50 or 59 or 60)
            {
                var target = state.ActorWrites.Single(write => write.Target == 4);
                Check(tick switch
                {
                    44 => target is { WorldX: 960, WorldY: 1248, WorldZ: 6500, Modifiers.WorldRotation.Y: 512 },
                    45 => target is { WorldX: 868, WorldY: 699, WorldZ: 6680, Modifiers.WorldRotation.X: 2048 },
                    50 => target is { WorldX: 500, WorldY: -300, WorldZ: 7400, Modifiers.WorldRotation.Y: 1792 },
                    59 => target is { Modifiers.WorldRotation.Y: 7552 },
                    _ => target is { WorldY: 0, Modifiers: { WorldRotation: null, ShadowSuppressed: false } }
                }, $"Meteor Strike lost the target during the throw. {target}");
                if (tick == 45)
                {
                    state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                }
            }
        }
        Check(state.TifaLandingHeight == -300 && counts[4] == 38 && counts[6] == 6 && counts[7] == 55 && counts[8] == 19 && random.Capture().CrtSeed == 0x95475FB6, "Meteor Strike changed its model count or stream.");
    }

    private static void CheckDolphin()
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        var context = ThrowContext(random, () => tick);
        var state = Ff7BattlePrimaryEffects.ScheduleTifa(new(), 0, 16, 4);
        int[] counts = new int[11];
        for (; tick <= 30; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 30) && state.ImpactTargets == (tick == 11 ? 16 : 0), "Dolphin Blow changed the contact timing.");
            foreach (var model in state.Draws.OfType<Ff7BattlePrimaryTifaModelDraw>())
            {
                counts[model.Resource]++;
            }
            if (tick >= 10)
            {
                var draw = state.Draws.OfType<Ff7BattlePrimaryTifaDolphinDraw>().Single();
                Check(draw.Frame == Math.Min(12, tick - 10), "Dolphin Blow lost the final pose.");
                if (tick == 13)
                {
                    Check(state.Slots.OfType<Ff7BattlePrimaryTifaSprite>().Count(sprite => sprite.Resource == 2) == 72, "Dolphin Blow changed the callback pool.");
                    state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                }
                if (tick == 30)
                {
                    Check(draw.Position == new Ff7BattleBraverPoint(-504, -3906, 6196) && draw.Fade == 4092, $"Dolphin Blow changed the final position. {draw}");
                }
            }
        }
        Check(counts[5] == 30 && counts[9] == 21 && counts[10] == 21 && random.Capture().CrtSeed == 0x04B0D3D1, "Dolphin Blow changed its draw count or stream.");
    }

    private static void CheckMeteodrive()
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        var context = ThrowContext(random, () => tick);
        var state = Ff7BattlePrimaryEffects.ScheduleTifa(new(), 0, 16, 3);
        int rings = 0;
        int sprites = 0;
        for (; tick < 53; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 52) && state.ImpactTargets == (tick == 43 ? 16 : 0), "Meteodrive changed the contact mask or duration.");
            rings += state.Draws.OfType<Ff7BattlePrimaryTifaModelDraw>().Count(draw => draw.Resource == 7);
            sprites += state.Draws.OfType<Ff7BattlePrimaryTifaSpriteDraw>().Count(draw => draw.Palette == 0);
            if (tick is 1 or 14 or 47)
            {
                var target = state.ActorWrites.Single(write => write.Target == 4);
                var companion = state.ActorWrites.Single(write => write.Target == 5);
                Check(target.WorldX == companion.WorldX && target.WorldY == companion.WorldY && target.WorldZ == companion.WorldZ, "Meteodrive separated a compound model.");
                if (tick == 1)
                {
                    Check(target is { WorldX: 434, WorldY: 566, WorldZ: 6653, Modifiers.WorldRotation.X: 146 }, $"Meteodrive lost the grip joint. {target}");
                    state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                }
                else if (tick == 14)
                {
                    Check(target is { WorldX: 483, WorldY: 92, WorldZ: 6539, Modifiers.WorldRotation.X: 2044 }, $"Meteodrive changed the pivot. {target}");
                }
                else
                {
                    Check(target is { WorldX: 500, WorldY: 0, WorldZ: 7400, Modifiers: { WorldRotation: null, ShadowSuppressed: false } } && companion.Modifiers?.ShadowSuppressed == true, "Meteodrive did not restore both shadow and rotation owners.");
                }
            }
        }
        Check(state.TifaLandingHeight == -300 && rings == 11 && sprites == 96 && random.Capture().CrtSeed == 0xE3CBF86A, "Meteodrive changed its visual count or stream.");
    }

    private static Ff7BattlePrimaryContext ThrowContext(Ff7BattleRng random, Func<int> tick)
    {
        return new((_, bone, _) => new(100 + bone * 20 + 5 * tick(), 100 + bone * 10 + 12 * tick(), 6400 + bone * 10 - 5 * tick()), _ => new(0, 512, 0), _ => 510, random.NextCrt, _ => 3, (_, _) => new(500, -300, 7400), (_, index) => index, ActorModel: slot => new() { ShadowSuppressed = slot == 5 })
        {
            ActorScale = _ => 4096,
            ActorRoot = slot => slot == 0 ? new(-500, 0, 6200) : new(500, 0, 7400),
            BonePosition = (slot, _) => slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400),
            ActorHomeYaw = _ => 0,
            ModelMask = 0x31
        };
    }

    private static void CheckSequence(byte technique)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        int tick = 0;
        Ff7BattlePrimaryContext context = new((_, bone, _) => new(100 + bone * 20 + 5 * tick, 100 + bone * 10 + 12 * tick, 6400 + bone * 10 - 5 * tick), _ => default, _ => 510, random.NextCrt, JointPoint: (_, _) => new(500, -300, 7400), JointSelector: (_, index) => index)
        {
            ActorScale = _ => 4096,
            TargetMaskCenter = _ => new(500, 0, 7400)
        };
        var state = Ff7BattlePrimaryEffects.ScheduleTifa(new(), 0, 16, technique);
        bool kick = technique == 2;
        int last = kick ? 16 : 28;
        int[] counts = new int[7];
        for (; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < last) && state.ImpactTargets == (tick == (kick ? 6 : 13) ? 16 : 0), "Tifa changed the contact mask or duration.");
            if (!kick && tick == 12)
            {
                Check(state.PositionedSounds is [{ Sound: 293, Channel: 1, Point.Y: 474 }, { Sound: 231, Channel: 2, Point.Y: 474 }], "Somersault lost the two point sounds.");
            }
            if (!kick && tick == 14)
            {
                CheckFootDust(state.SecondaryCallbacks, context);
            }
            foreach (var draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryTifaSpriteDraw sprite:
                        counts[sprite.Resource]++;
                        break;
                    case Ff7BattlePrimaryTifaModelDraw:
                        counts[2]++;
                        break;
                    case Ff7BattlePrimaryTifaSparkFieldDraw field:
                        counts[3] += field.Particles.Length;
                        if (tick == (kick ? 6 : 13))
                        {
                            Check(field.Particles[0].Scale == (kick ? 771 : 780), "Tifa changed the particle draw order.");
                        }
                        break;
                    case Ff7BattlePrimaryTifaArcDraw arc:
                        if (++counts[4] == 1)
                        {
                            Check(arc.A == new Ff7BattleHomingVector(854, 1142, 7996) && arc.B == new Ff7BattleHomingVector(1281, 992, 7909), $"Somersault changed the first arc. {arc}");
                        }
                        break;
                    case Ff7BattlePrimaryTifaWaveDraw:
                        counts[5]++;
                        break;
                    case Ff7BattlePrimaryTifaTrailDraw:
                        counts[6]++;
                        break;
                }
            }
            if (tick == (kick ? 6 : 12))
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        int[] expected = kick ? [8, 72, 0, 420, 0, 18, 12] : [8, 0, 5, 360, 64, 0, 8];
        Check(counts.SequenceEqual(expected) && random.Capture().CrtSeed == (kick ? 0x456D42D0 : 0xD94260CD), $"Tifa {technique} changed the final stream or draw counts. {random.Capture().CrtSeed:X8} {string.Join(',', counts)}");
    }

    private static void CheckFootDust(IReadOnlyList<Ff7BattleSecondaryCallback> callbacks, Ff7BattlePrimaryContext context)
    {
        var state = Ff7BattleSecondaryEffects.ScheduleCallbacks(new(), callbacks);
        int draws = 0;
        for (int tick = 0; tick < 12; tick++)
        {
            state = Ff7BattleSecondaryEffects.Advance(state, context.ActorPoint, context.ActorRotation, context.NextCrt);
            foreach (var draw in state.Dust)
            {
                Check(draw.Position.Y == 0 && draw.MinimumScale == 4096 + draw.Frame * 512 && draw.DepthOffset == -256, "The foot plume lost its fixed depth bias or scale.");
                draws++;
            }
            if (tick == 1)
            {
                state = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(draws == 32 && state.IsIdle, "The four foot plumes did not retire.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
