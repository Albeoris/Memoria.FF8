using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeAero3Tests
{
    public static void Run()
    {
        CheckSequence(0x10, 60, 6208, 0x81EB59D1);
        CheckSequence(0x30, 64, 12872, 0x54DED7A1);
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(path);
        NativeSceneEffectTests.CheckInstalled(installation, 0x5C, null, 50, Age, [(619, 0x2D0), (729, 0x2D0), (730, 0x2D0)]);
        NativeSceneEffectTests.CheckInstalled(installation, 0x5C, null, 50, Age, [(732, 0x2D0)], sourceSlot: 5);
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryAero3Controller>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence(ushort mask, int duration, int expected, uint seed)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleAero3(new(), mask);
        int draws = 0;
        for (int tick = 0; tick < duration; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == (tick == 50 ? 0x10 : tick == 54 && mask == 0x30 ? 0x20 : 0), "Aero3 lost the target or group spacing.");
            if (tick == 0)
            {
                Check(state.PositionedSounds.Single() is { Sound: 163, Actor: 4, FallbackPan: 64 }, "Aero3 lost the target sound.");
                Check(state.Aero!.Segments[0] is { Phase: 1, Remaining: 8, Start: { X: 940, Y: -1221, Z: 811 }, End: { X: 925, Y: -1221, Z: 889 } }, $"Aero3 displaced the first segment {state.Aero.Segments[0]}.");
            }
            if (tick == 1)
            {
                Check(state.Draws.Single() is Ff7BattlePrimaryAero3Draw { Strength: 16 } first && first.Segments[1].Start == new Ff7BattleParticlePoint(984, -1221, 743), "Aero3 changed the first ribbon draw.");
            }
            if (tick == 32)
            {
                Ff7BattlePrimaryState cold = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.Serialize(state))!;
                string frozen = JsonSerializer.Serialize(cold);
                Ff7BattlePrimaryState next = Ff7BattlePrimaryEffects.Advance(cold, context);
                Check(frozen == JsonSerializer.Serialize(cold) && JsonSerializer.Serialize(next) == JsonSerializer.Serialize(Ff7BattlePrimaryEffects.Advance(state, context)), "Aero3 changed an earlier snapshot or its first cold pass.");
            }
            foreach (Ff7BattlePrimaryAero3Draw draw in state.Draws.Cast<Ff7BattlePrimaryAero3Draw>())
            {
                draws += draw.Segments.Count(row => row.Remaining > 0);
            }
        }
        Check(draws == expected && !state.HasCallbacks && state.Aero is null && random.Capture().CrtSeed == seed, $"Aero3 emitted {draws} segments, expected {expected}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
