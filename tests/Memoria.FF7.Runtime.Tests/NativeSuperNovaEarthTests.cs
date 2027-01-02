using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeSuperNovaEarthTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt);
        Ff7BattlePrimaryCallback?[] entry = new Ff7BattlePrimaryCallback?[Ff7BattlePrimaryEffects.Capacity];
        entry[0] = new Ff7BattlePrimarySuperNovaController(4, 7) { Owner = 17, Age = 1398 };
        Ff7BattlePrimaryState state = new() { Slots = entry };
        int stars = 0;
        int rocks = 0;
        int suns = 0;
        for (int tick = 0; tick <= 258; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            if (tick == 0)
            {
                // Only the two owners started on this pass and their particles contribute to these totals.
                state = state with { Slots = state.Slots.Select(layer => layer is Ff7BattlePrimarySuperNovaEarth ? layer : null).ToArray() };
            }
            Check(state.HasOwner(17) == (tick < 258) && state.ImpactTargets == 0 && state.SuperNovaRockDrag == (tick >= 140), $"Super Nova Earth changed timing at {tick}.");
            Ff7BattlePrimarySuperNovaEarthDraw? firstStar = null;
            Ff7BattlePrimarySuperNovaEarthDraw? firstRock = null;
            int localSuns = 0;
            foreach (Ff7BattlePrimarySuperNovaEarthDraw draw in state.Draws.OfType<Ff7BattlePrimarySuperNovaEarthDraw>())
            {
                if (draw.Resource == 37)
                {
                    firstStar ??= draw;
                    stars++;
                }
                else if (draw.Resource == 38)
                {
                    Check(draw.Position == new Ff7BattleParticlePoint(0, -4000, -8000) && draw.Scale == 8192 + tick * 64 && draw.Translucent == (localSuns == 1), "Super Nova changed a solar layer.");
                    localSuns++;
                    suns++;
                }
                else
                {
                    Check(draw.Resource is >= 31 and <= 33 && draw.Translucent == (draw.Frame >= 12), "Super Nova changed its rock resource or fade.");
                    firstRock ??= draw;
                    rocks++;
                }
            }
            Check(localSuns == (tick < 240 ? 2 : 0), "Super Nova did not submit both solar layers.");
            switch (tick)
            {
                case 0:
                    Check(firstStar?.Position == new Ff7BattleParticlePoint(-4585, 0, -7712) && firstRock is { Resource: 31, Scale: 13526, Position: { X: -1831, Y: 0, Z: 1500 } }, "Super Nova changed the first wave or random order.");
                    break;
                case 1:
                    Check(firstRock?.Position.Y == -1071 && firstStar?.Position == new Ff7BattleParticlePoint(-4784, 0, -7700), "Super Nova changed initial drag or star motion.");
                    break;
                case 13:
                    Matrix4x4 rotation = firstRock!.Transform();
                    Check(firstRock is { Weight: 250, Position.Y: -7087 } && rotation.M11 * 4096 == -693 && rotation.M21 * 4096 == 12654 && rotation.M31 * 4096 == 4718, $"Super Nova rock changed rotation or fade. {firstRock} at {rotation}.");
                    break;
                case 139:
                    state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                    break;
                case 140:
                    Check(random.Capture().CrtSeed == 0x315D10FD && firstRock is { Resource: 32, Position: { X: 565, Y: -472, Z: -457 } }, "Super Nova lost the first restored forward wave.");
                    break;
                case 141:
                    Check(firstRock?.Position == new Ff7BattleParticlePoint(565, -657, 191), "Super Nova failed to move the first forward rock.");
                    break;
                case 258:
                    Check(state.Draws.Count == 3 && firstStar?.Position == new Ff7BattleParticlePoint(-14576, -8550, -1364), "Super Nova lost the last stars.");
                    break;
            }
        }
        Check(stars == 14400 && rocks == 2200 && suns == 480 && random.Capture().CrtSeed == 0x7A4EF677, "Super Nova changed total submissions or CRT consumption.");
        state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        Ff7BattleRng replay = new(new byte[3988], new(new byte[8]));
        context = context with { NextCrt = replay.NextCrt };
        state = Ff7BattlePrimaryEffects.Advance(Create(state.SuperNovaRockDrag), context);
        state = Ff7BattlePrimaryEffects.Advance(state, context);
        Check(state.Draws.OfType<Ff7BattlePrimarySuperNovaEarthDraw>().Single(draw => draw.Resource == 31).Position.Y == -1148, "Super Nova reset retained drag during a later cast.");
    }

    private static Ff7BattlePrimaryState Create(bool drag)
    {
        Ff7BattlePrimaryCallback?[] slots = new Ff7BattlePrimaryCallback?[Ff7BattlePrimaryEffects.Capacity];
        slots[1] = new Ff7BattlePrimarySuperNovaEarth(Ff7BattleSuperNovaEarthPart.Sun) { Owner = 17 };
        slots[2] = new Ff7BattlePrimarySuperNovaEarth(Ff7BattleSuperNovaEarthPart.Eruption) { Owner = 17 };
        return new() { Slots = slots, SuperNovaRockDrag = drag };
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
