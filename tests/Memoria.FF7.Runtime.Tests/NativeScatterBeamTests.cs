using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeScatterBeamTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Scatter Beam. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        CheckSourceFlash(installation);
        NativeSceneEffectTests.CheckInstalled(installation, 0x8C, 305, 40, Age, [(212, 0x369), (222, 0x369), (527, 0x385)], sourcePan: true, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 39);
    }

    private static void CheckSourceFlash(Ff7Installation installation)
    {
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        PcTexture texture = archive.ReadTexture(archive.Find("kaku01.tex").Single());
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(archive.ReadEntry(archive.Find("ff7/data/battle/special/kakusan/hikari1.s").Single()));
        int first = BinaryPrimitives.ReadInt32LittleEndian(texture.Header.Span[0xE0..]);
        Check(frames.Count == 2 && texture is { Width: 256, Height: 256, BytesPerPixel: 1 }, "Scatter Beam changed the source flash page.");
        for (int frame = 0; frame < frames.Count; frame++)
        {
            BattleBillboardQuad quad = frames[frame].Single();
            int palette = (quad.Clut >> 6) - first;
            Check(palette == 1 && texture.Palettes[palette][0] == 0 && quad is { V: 0, Width: 32, Height: 32 } && quad.U == 128 + frame * 32, "Scatter Beam changed the transparent source flash.");
            for (int row = 0; row < quad.Height; row++)
            {
                Check(!texture.Pixels.Span.Slice(row * texture.Width + quad.U, quad.Width).ContainsAnyExcept((byte)0), "Scatter Beam's source flash now includes a visible index.");
            }
        }
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryScatterBeamController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 0 && selector == 9 || slot == 4 && selector == 0, "Scatter Beam sampled the wrong joint.");
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleScatterBeam(new(), 0, 0x10, context, 5);
        int[] counts = new int[10];
        for (int tick = 0; tick <= 68; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 68) && state.ImpactTargets == (tick == 40 ? 0x10 : 0), $"Scatter Beam changed timing at {tick}.");
            if (tick == 40)
            {
                Check(state.Hitmarks.Single() is { Target: 4, Style: 58, Scale: 4096 } && state.PositionedSounds.Single() is { Actor: -1, Sound: 149, FallbackPan: 64 }, "Scatter Beam missed contact sound or hitmark.");
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw.Owner == 5, "Scatter Beam lost its resource owner.");
                if (draw is Ff7BattlePrimaryScatterBeamModelDraw model)
                {
                    counts[model.Model]++;
                    Check(model.Model == (tick & 3) && model.Weight == Math.Min(255, (41 - tick) * 32), "Scatter Beam changed its source model.");
                    continue;
                }
                var sprite = (Ff7BattlePrimaryScatterBeamSpriteDraw)draw;
                counts[sprite.Resource]++;
                if (tick == 0 && counts[sprite.Resource] == 1)
                {
                    bool valid = sprite.Resource switch
                    {
                        5 => sprite.Basis is { Right.X: 6300, Right.Z: -5234, Up.Z: 6300 },
                        6 => sprite.Basis is { Right.X: 2046, Right.Z: 2456 },
                        7 => sprite is { Frame: 7, Basis.Up: { X: 1570, Y: 1191, Z: 4380 } },
                        8 => sprite is { Frame: 5, Basis.Up: { X: 2788, Y: -1261, Z: 3702 } },
                        9 => sprite.Position == new Ff7BattleBraverPoint(916, -765, 7890),
                        _ => true
                    };
                    Check(valid, $"Scatter Beam changed the first packet. {sprite}");
                }
                if (sprite.Resource is 7 or 8 && tick >= 20)
                {
                    int last = sprite.Resource == 7 ? 15 : 7;
                    Check(sprite.Frame <= last && sprite.Frame >= last - 2 && sprite.Brightness == Math.Min(255, (40 - tick) * 32), "Scatter Beam changed the clamped end of the animation.");
                }
            }
            if (tick == 16)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(counts.SequenceEqual([10, 10, 10, 10, 40, 40, 6, 400, 400, 160]) && random.Capture().CrtSeed == 0xC0807F19, "Scatter Beam changed packet totals or random stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
