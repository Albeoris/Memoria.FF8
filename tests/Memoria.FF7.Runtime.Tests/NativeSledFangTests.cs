using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeSledFangTests
{
    public static void Run()
    {
        foreach (bool blood in new[] { false, true })
        {
            Trace(blood);
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
            {
                CheckInstalled(blood);
            }
        }
    }

    private static void Trace(bool blood)
    {
        int tick = 0;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => new(0, 680, 0), slot => 126 + slot * 50, random.NextCrt, JointPoint: (slot, _) => slot == 4 ? new(100, -800, 300) : new(1900 - 68 * tick, -350, -2000 + 102 * tick));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSledFang(new(), 0, 16, blood, 17);
        int[] counts = new int[3];
        int end = blood ? 42 : 41;
        for (; tick <= end; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < end) && state.ImpactTargets == 0, $"Sled Fang lifetime or animation-owned hit changed at {tick}.");
            Check(state.PositionedSounds.Count == (tick is 12 or 27 ? 1 : 0), $"Sled Fang sound timing changed at {tick}.");
            if (tick == 29)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimarySledFangDraw draw in state.Draws.Cast<Ff7BattlePrimarySledFangDraw>())
            {
                counts[draw.Resource] += draw.Resource == 2 ? draw.Points!.Length - 1 : draw.Sprites!.Length;
            }
            if (tick is 12 or 25)
            {
                Ff7BattlePrimarySledFangDraw trail = (Ff7BattlePrimarySledFangDraw)state.Draws[0];
                var edge = Ff7BattlePrimaryEffects.SledFangEdge(trail, 1);
                var expected = tick == 12 ? (new Ff7BattleParticlePoint(598, -590, -1133), new Ff7BattleParticlePoint(555, -598, -1059)) : (new Ff7BattleParticlePoint(-369, -553, 339), new Ff7BattleParticlePoint(-397, -488, 388));
                Check(edge == expected, $"Sled Fang trail changed at {tick} to {edge}.");
                if (blood && tick == 25)
                {
                    edge = Ff7BattlePrimaryEffects.SledFangEdge((Ff7BattlePrimarySledFangDraw)state.Draws[3], 1);
                    Check(edge == (new Ff7BattleParticlePoint(-338, -604, -110), new Ff7BattleParticlePoint(-363, -652, -68)), $"Blood Fang outer trail changed to {edge}.");
                }
            }
            if (tick == 27)
            {
                Ff7BattleFangSprite sprite = state.Draws.Cast<Ff7BattlePrimarySledFangDraw>().First(draw => draw.Resource == 1).Sprites![0];
                Check(sprite is { Point: { X: -135, Y: -348, Z: 348 }, Scale: 2977 } && state.PositionedSounds[0].Point == new Ff7BattleBraverPoint(100, -350, 300), $"Sled Fang first sprite changed to {sprite}.");
            }
        }
        Check(counts.SequenceEqual(blood ? [128, 396, 1659] : new[] { 0, 288, 1104 }) && random.Capture().CrtSeed == (blood ? 0x89CE8687 : 0xA88F3851), $"Sled Fang changed its random stream or layer counts {string.Join(',', counts)}.");
    }

    private static void CheckInstalled(bool blood)
    {
        int sounds = 0;
        int layers = 0;
        int hits = 0;
        int previous = -1;
        InstalledBattleCatalogTests.CheckLimit((byte)(blood ? 0xA5 : 0xA3), battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previous)
            {
                return;
            }
            previous = state.Tick;
            foreach (Ff7BattlePrimarySledFangDraw draw in state.Draws.OfType<Ff7BattlePrimarySledFangDraw>())
            {
                layers |= 1 << draw.Resource;
            }
            if (state.Slots.OfType<Ff7BattlePrimarySledFangController>().FirstOrDefault() is { Age: 13 or 28 } controller)
            {
                Ff7BattleParticlePoint p = controller.Point;
                ushort id = (ushort)(controller.Age == 13 ? 390 : 419);
                byte pan = controller.Age == 13 ? (byte)64 : Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, new(p.X, p.Y, p.Z));
                Check(battle.Action?.Animation == (blood ? 0x3E : 0x3C) && battle.Capture().SoundRequests.Any(sound => sound.Sound == id && sound.Pan == pan && sound.ReleaseQueueBank is null), $"Sled Fang lost sound {id} or its animation.");
                sounds++;
            }
            if (state.TargetReactions.Count != 0)
            {
                Check(state.ImpactTargets == 0 && state.TargetReactions.Single() is { RespectDeathMask: false, Row: null }, "Sled Fang impact was not owned by its animation.");
                hits++;
            }
        });
        Check(layers == (blood ? 7 : 6) && sounds == 2 && hits == 1, $"Sled Fang ended with layers {layers}, sounds {sounds} and hits {hits}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
