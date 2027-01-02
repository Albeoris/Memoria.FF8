using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeShadowFlareTests
{
    public static void Run()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Shadow Flare. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        CheckSequence(Ff7PcExecutableData.LoadBattleShadowFlareTables(Ff7Installation.Discover(root)));
        NativeSharedEffectTests.CheckInstalled(0x16, null, null, 73, Age, CheckFrame);
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryShadowFlareController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 64)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryShadowFlareDraw>().Count(draw => draw.Part == Ff7BattleShadowFlarePart.Particle) == 88, "Shadow Flare lost its dense outgoing spray.");
        }
    }

    private static void CheckSequence(Ff7BattleShadowFlareTables tables)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattleActorModelModifiers original = new(Red: 32, Green: 56, Blue: 83, Transparency: 96);
        Ff7BattleActorModelModifiers[] actors = Enumerable.Repeat(original, Ff7NativeAtb.SlotCount).ToArray();
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 490, random.NextCrt, JointPoint: (slot, selector) => slot == 4 && selector == 0 ? new Vector3(500, -300, 7400) : throw new InvalidOperationException(), ActorModel: slot => actors[slot])
        {
            ModelMask = 0x11,
            BaseCollisionRadius = _ => 510,
            ShadowFlareTables = () => tables
        };
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleShadowFlare(new(), 0x10, 5);
        int[] counts = new int[4];
        for (int tick = 0; tick <= 94; tick++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            foreach (Ff7BattleActorModelWrite write in primary.ActorWrites)
            {
                actors[write.Target] = write.Modifiers!;
            }
            Check(primary.HasCallbacks == (tick < 94), "Shadow Flare changed its resource release.");
            Check(primary.ImpactTargets == (tick == 73 ? 0x10 : 0), "Shadow Flare changed its impact.");
            Check(primary.HideScene == (tick is >= 9 and <= 85), "Shadow Flare changed arena visibility.");
            Check(primary.StageTransparency == Math.Min(8, Math.Min(tick, Math.Max(0, 93 - tick))) * 512, "Shadow Flare changed its stage fade.");
            int sound = tick switch
            {
                8 => 372,
                32 => 373,
                53 => 374,
                _ => 0
            };
            Check(sound == 0 ? primary.PositionedSounds.Count == 0 : primary.PositionedSounds.Single() is { Point: { X: 500, Y: -1022, Z: 7400 } } cue && cue.Sound == sound, "Shadow Flare lost its sound timing or target center.");
            if (tick is 0 or 7 or 85 or 93)
            {
                Ff7BattleActorModelModifiers expected = tick == 93 ? original : new(Transparency: (ushort)primary.StageTransparency);
                Check(primary.ActorWrites.Count == 2 && primary.ActorWrites.All(write => write.Modifiers == expected), "Shadow Flare changed a saved actor tint.");
            }
            foreach (Ff7BattlePrimaryShadowFlareDraw draw in primary.Draws)
            {
                Check(draw.Owner == 5, "Shadow Flare lost draw ownership.");
                counts[(int)draw.Part]++;
            }
            if (tick == 9)
            {
                Ff7BattlePrimaryShadowFlareDraw second = (Ff7BattlePrimaryShadowFlareDraw)primary.Draws.Last();
                Check(second is { Position: { X: -2968, Y: -4669, Z: 6095 }, Frame: 0, Scale: 8192, Offset: 255 }, $"Shadow Flare changed its inward path. {second}");
            }
            if (tick == 33)
            {
                Check(primary.Draws.OfType<Ff7BattlePrimaryShadowFlareDraw>().First(draw => draw.Part == Ff7BattleShadowFlarePart.Particle) is { Position: { X: -759, Y: -2055, Z: 7234 }, Frame: 7 }, "Shadow Flare changed its central particles.");
            }
            if (tick == 64)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
            if (tick == 78)
            {
                Ff7BattlePrimaryShadowFlareDraw last = (Ff7BattlePrimaryShadowFlareDraw)primary.Draws.Last();
                Check(last is { Position: { X: 2306, Y: -812, Z: 4460 }, Weight: 4, Frame: 0, Scale: 2408 }, $"Shadow Flare changed its outgoing spray. {last}");
            }
            if (tick is 10 or 19 or 81 or 85)
            {
                int expected = tick switch
                {
                    10 => 25,
                    19 => 255,
                    81 => 213,
                    _ => 43
                };
                Check(primary.Draws.OfType<Ff7BattlePrimaryShadowFlareDraw>().First().Weight == expected, "Shadow Flare changed its background intensity.");
            }
        }
        Check(counts.SequenceEqual([1752, 31, 31, 77]) && random.Capture().CrtSeed == 0x5968AD99, "Shadow Flare changed packet counts or random stream.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
