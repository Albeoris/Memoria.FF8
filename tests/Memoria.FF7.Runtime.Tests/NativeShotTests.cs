using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeShotTests
{
    public static void Run()
    {
        Sequence(Ff7BattleShotKind.Spit, 12, 39, 144, 0xC40DF552);
        Sequence(Ff7BattleShotKind.Seed, 15, 43, 1052, 0x10498FA8);
        Sequence(Ff7BattleShotKind.Wheel, 16, 39, 86, 0xDF90722B);
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(path);
        NativeSceneEffectTests.CheckInstalled(installation, 3, 102, 12, Age, [(444, 0x17D), (450, 0x17D)], sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 7, 100, 15, Age, [(493, 0x1DF), (508, 0x1DF)], sourcePan: true, checkResult: battle => battle.LastHit is { AttackId: 0x1DF, Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999);
        NativeSceneEffectTests.CheckInstalled(installation, 14, 103, 16, Age, [(84, 0x1DC), (84, 0x1DD)], sourcePan: true);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryShotController>().SingleOrDefault()?.Age - 1;

    private static void Sequence(Ff7BattleShotKind kind, int contact, int last, int count, uint finalSeed)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleShot(new(), 0, 0x10, kind);
        int draws = 0;
        for (int tick = 0; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            draws += state.Draws.Count;
            Check(state.HasCallbacks == (tick < last) && state.ImpactTargets == (tick == contact ? 0x10 : 0), $"{kind} timing at {tick}.");
            Check(state.Hitmarks.Count == (tick == 16 && kind == Ff7BattleShotKind.Wheel ? 1 : 0), $"{kind} unexpected hitmark timing.");
            if (tick == 0 && kind == Ff7BattleShotKind.Spit)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryShotSpriteDraw { Position.X: 125, Scale: 4096 } && state.Draws[1] is Ff7BattlePrimaryShotSpriteDraw { Position.X: 84, Scale: 6144 }, "Refuse lost its half-step.");
            }
            if (tick == 0 && kind == Ff7BattleShotKind.Wheel)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryShotSpriteDraw { Position.X: 325, Scale: 5632 }, "Wheel launch offset.");
            }
            if (kind == Ff7BattleShotKind.Seed && tick is 0 or 9 or 29)
            {
                Ff7BattlePrimaryShotModelDraw seed = (Ff7BattlePrimaryShotModelDraw)state.Draws[0];
                Ff7BattleParticlePoint expected = tick switch
                {
                    0 => new(109, -683, 1009),
                    9 => new(1143, -939, 976),
                    _ => new(1823, -38, 316)
                };
                Check(seed.Position == expected && seed.Model == 1, $"Seed shot trajectory {tick} {seed}.");
                if (tick == 9)
                {
                    CheckTransform(seed, -7, 159, -486);
                }
            }
            if (kind == Ff7BattleShotKind.Wheel && tick == 17)
            {
                Ff7BattlePrimaryShotModelDraw wheel = state.Draws.OfType<Ff7BattlePrimaryShotModelDraw>().Single();
                Check(wheel.Weight == 180 && wheel.Position.X == 1370, $"Wheel fade {wheel}.");
                CheckTransform(wheel, -760, 760, 0);
            }
            if (tick == 11)
            {
                Ff7BattleRngState seed = random.Capture();
                Ff7BattleRng resumed = new(new byte[3988], seed);
                Ff7BattlePrimaryState copy = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                Ff7BattlePrimaryState next = Ff7BattlePrimaryEffects.Advance(copy, context with { NextCrt = resumed.NextCrt });
                Ff7BattleRng reference = new(new byte[3988], seed);
                Check(JsonSerializer.Serialize(next) == JsonSerializer.Serialize(Ff7BattlePrimaryEffects.Advance(state, context with { NextCrt = reference.NextCrt })), $"{kind} changed on restoration.");
            }
        }
        Check(draws == count && random.Capture().CrtSeed == finalSeed, $"{kind} {draws} draws and seed {random.Capture().CrtSeed:X}.");
    }

    private static void CheckTransform(Ff7BattlePrimaryShotModelDraw draw, int x, int y, int z)
    {
        Matrix4x4 basis = draw.Transform();
        Check(basis.M11 * 4096 == x && basis.M21 * 4096 == y && basis.M31 * 4096 == z, $"Projectile orientation {basis}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
