using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeUltimaBeamTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Ultima Beam. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        CheckBurst(installation);
        (int FormationId, ushort AttackId)[] attacks = [(280, 0x39E), (281, 0x39E), (282, 0x39E), (283, 0x39E), (284, 0x39E), (285, 0x39E), (286, 0x39E), (287, 0x39E), (294, 0x39E), (988, 0x39E)];
        NativeSceneEffectTests.CheckInstalled(installation, 0x8D, null, 40, Age, attacks, restoreWhen: RestoreInFlight, prepare: NativeBoltBallTests.PrepareWeapon);
        NativeSceneEffectTests.CheckInstalled(installation, 0x8D, null, 40, Age, [(844, 0x325), (845, 0x325), (846, 0x325), (847, 0x325), (973, 0x325)], restoreWhen: RestoreInFlight);
        NativeSceneEffectTests.CheckInstalled(installation, 0x8D, null, 40, Age, [(924, 0x3BD), (926, 0x3BD)], checkResult: battle => battle.Actors[0].Actor is { HitPoints: < 9999, Statuses: 0x1810 }, maxTicks: 2400, restoreWhen: RestoreInFlight);
    }

    private static void CheckBurst(Ff7Installation installation)
    {
        const string directory = "ff7/data/battle/special/tyokyu/";
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        PcTexture texture = archive.ReadTexture(archive.Find(directory + "energy03.tex").Single());
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(archive.ReadEntry(archive.Find(directory + "baku1.s").Single()));
        int first = BinaryPrimitives.ReadInt32LittleEndian(texture.Header.Span[0xE0..]);
        Check(first == 480 && texture is { Width: 256, Height: 256, BytesPerPixel: 1 } && frames.Count == 16, "Ultima Beam changed the burst page.");
        int used = 0;
        foreach (IReadOnlyList<BattleBillboardQuad> frame in frames)
        {
            BattleBillboardQuad quad = frame.Single();
            int palette = (quad.Clut >> 6) - first;
            Check(palette == 6 && quad is { TexturePage: 0x2E, Width: 64, Height: 64 }, "Ultima Beam changed the burst palette or quad.");
            for (int row = quad.V; row < quad.V + quad.Height; row++)
            {
                foreach (byte index in texture.Pixels.Span.Slice(row * texture.Width + quad.U, quad.Width))
                {
                    Check(index < 16 && texture.Palettes[palette][index] == 0, "Ultima Beam's original burst now references a visible color.");
                    used |= 1 << index;
                }
            }
        }
        Check(used == 0xFFFF, "Ultima Beam changed its burst texture indices.");
    }

    private static bool RestoreInFlight(Ff7BattleSession battle)
    {
        return battle.PrimaryEffects is { } primary && Age(primary) == 38;
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryUltimaBeamController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 0 && selector == 15 || slot == 4 && selector == 0, "Ultima Beam changed the sampled joints.");
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattleHitmarkDefinition[] marks = new Ff7BattleHitmarkDefinition[69];
        marks[68] = new(68, [new(0, 8, 0, 0, 4096, 0, 4)]);
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint) { Hitmarks = marks };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleUltimaBeam(new(), 0, 0x10, context, 5);
        Ff7BattleSecondaryState secondary = new();
        int[] counts = new int[21];
        for (int tick = 0; tick < 70; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.HasCallbacks == (tick < 69) && primary.ImpactTargets == (tick == 40 ? 0x10 : 0), $"Ultima Beam changed contact or retirement at {tick}.");
            Check(primary.CameraFocusYDelta == (tick > 20 ? 16 - (tick & 1) * 32 : 0), "Ultima Beam changed its camera shake.");
            int sound = tick switch { 0 => 395, 20 => 374, 40 => 250, _ => -1 };
            Check(sound < 0 ? primary.PositionedSounds.Count == 0 : primary.PositionedSounds.Single() is { FallbackPan: 64 } cue && cue.Sound == sound && cue.Actor == (tick == 40 ? -1 : 0), "Ultima Beam changed a sound cue.");
            foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Ultima Beam lost its resource owner.");
                switch (draw)
                {
                    case Ff7BattlePrimaryUltimaBeamModelDraw model:
                        counts[model.Model]++;
                        if (tick == 20 && model.Model == 4)
                        {
                            Check(model.Basis is { Right: { X: 9438, Y: 0, Z: -7863 }, Up: { X: -7848, Y: 783, Z: -9420 } }, $"Ultima Beam changed its launch matrix. {model.Basis}");
                        }
                        if (tick == 39 && model.Model == 4)
                        {
                            Check(model.Position == new Ff7BattleBraverPoint(6777, -941, 14921) && model.Weight == 64, "Ultima Beam changed velocity or final brightness.");
                        }
                        break;
                    case Ff7BattlePrimaryUltimaBeamSpriteDraw sprite:
                        counts[sprite.Resource]++;
                        if (sprite.Resource == 18 && counts[18] == 1)
                        {
                            Check(sprite.Position == new Ff7BattleBraverPoint(2314, -202, 6462), $"Ultima Beam changed its first mote. {sprite.Position}");
                        }
                        break;
                    case Ff7BattlePrimaryUltimaBeamFlashDraw flash:
                        counts[19]++;
                        Check(flash.Blue == Math.Min(16, Math.Min(tick - 20, 71 - tick)) * 15, $"Ultima Beam changed its blue pulse at {tick}.");
                        break;
                    default:
                        throw new InvalidDataException("Ultima Beam emitted an unknown packet.");
                }
            }
            foreach (Ff7BattleHitmarkOwnerCallback hitmark in primary.SecondaryCallbacks.OfType<Ff7BattleHitmarkOwnerCallback>())
            {
                counts[20]++;
                Check(hitmark is { Target: -1, Definition.Id: 68, CollisionRadius: 0 } && (tick != 20 || hitmark.Anchor == new Ff7BattleBraverPoint(736, 271, 5991)), $"Ultima Beam changed a world hitmark. {hitmark.Anchor}");
            }
            foreach (Ff7BattleTimedBillboard billboard in secondary.Billboards)
            {
                counts[billboard.Resource]++;
                if (tick == 39 && billboard.Frame == 1)
                {
                    Check(billboard.Position == new Ff7BattleBraverPoint(447, -376, 7366), $"Ultima Beam changed the first target burst. {billboard.Position}");
                }
            }
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, primary.SecondaryCallbacks);
            if (tick == 38)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
        }
        Check(counts.SequenceEqual([20, 20, 20, 20, 20, 170, 20, 20, 40, 60, 40, 0, 40, 40, 60, 0, 400, 112, 640, 50, 20]), $"Ultima Beam changed packet counts. {string.Join(',', counts)}");
        Check(random.Capture().CrtSeed == 0xCCD4C0EA && primary.StageTransparency == 0, "Ultima Beam changed the random stream or arena fade.");
        Ff7BattlePrimaryContext group = context with
        {
            JointPoint = (slot, selector) => slot == 5 && selector == 0 ? new(500, -300, 7400) : Joint(slot, selector)
        };
        primary = Ff7BattlePrimaryEffects.ScheduleUltimaBeam(primary, 0, 0x30, group);
        Check(primary.UltimaBeam is { Wave: 1, Core: 1, Blue: 15 }, "Ultima Beam reset the shared counters on a second cast.");
        for (int tick = 0; tick < 70; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, group);
            Check(primary.ImpactTargets == (tick == 40 ? 0x30 : 0), "Ultima Beam changed the group contact.");
            if (tick == 20)
            {
                Check(primary.Draws.OfType<Ff7BattlePrimaryUltimaBeamModelDraw>().Single(draw => draw.Model == 2).Weight == 32 && primary.Draws.OfType<Ff7BattlePrimaryUltimaBeamFlashDraw>().Single().Blue == 15, "Ultima Beam lost its saved intensity.");
            }
            if (tick is >= 37 and <= 43)
            {
                Check(primary.SecondaryCallbacks.OfType<Ff7BattleTimedBillboard>().Count() == 2, "Ultima Beam omitted a group target.");
            }
        }
        Check(random.Capture().CrtSeed == 0x7346DDC5 && primary.UltimaBeam is { Wave: -6, Core: -6, Blue: 30 }, "Ultima Beam lost its signed counters or group random order.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
