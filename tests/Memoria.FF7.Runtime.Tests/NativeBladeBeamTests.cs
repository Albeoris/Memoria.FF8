using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeBladeBeamTests
{
    public static void Run()
    {
        CheckSequence(0, 0x651263E9);
        CheckSequence(0x20, 0xDA70DF93);
        CheckSequence(0x60, 0x7CB8738B);
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled();
        }
    }

    private static void CheckSequence(ushort reflections, uint seed)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 120, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBladeBeam(new(), 0, 16, reflections, 18);
        Ff7BattleSecondaryState secondary = new();
        int[] counts = new int[5];
        int last = reflections == 0 ? 51 : 71;
        for (int tick = 0; tick <= last; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            counts[1] += secondary.Billboards.Count;
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            secondary = Ff7BattleSecondaryEffects.ScheduleCallbacks(secondary, state.SecondaryCallbacks);
            Check(state.HasOwner(18) == (tick < last), $"Blade Beam lifetime changed at {tick}.");
            Check(state.ImpactTargets == (tick == 37 ? 16 : tick == 59 ? reflections : 0), $"Blade Beam impacted the wrong target at {tick}.");
            Check(tick switch
            {
                29 => state.PositionedSounds is [{ Sound: 371, Actor: 0 }],
                37 => state.PositionedSounds is [{ Sound: 27, Actor: 4 }],
                49 when reflections != 0 => state.PositionedSounds is [{ Sound: 419, Actor: 4 }],
                _ => state.PositionedSounds.Count == 0
            }, $"Blade Beam changed the positional sound at {tick}.");
            foreach (Ff7BattlePrimaryBladeBeamDraw packet in state.Draws)
            {
                if (packet.Sparks is { } sparks)
                {
                    counts[4] += sparks.Length;
                }
                else
                {
                    counts[packet.Resource]++;
                }
            }
            if (tick == 34 || tick == 41)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
        }
        int flights = 8 + 12 * BitOperations.PopCount(reflections);
        Check(counts.SequenceEqual([flights, 121, 20 * flights, 24, reflections == 0 ? 750 : 1000]) && secondary.IsIdle && random.Capture().CrtSeed == seed, $"Blade Beam layer counts {string.Join(',', counts)} or CRT seed {random.Capture().CrtSeed:X8} differ.");
    }

    private static void CheckInstalled()
    {
        int previous = -1;
        int first = -1;
        int second = -1;
        InstalledBattleCatalogTests.CheckLimit(0x82, battle =>
        {
            if (battle.PrimaryEffects is not { } primary || primary.Tick == previous || battle.Action is not { Applied: true } action)
            {
                return;
            }
            previous = primary.Tick;
            Check(action.Command.TargetMask == 16 && action.SecondaryTargets == 32, "Blade Beam changed the camera target or lost the reflected victim.");
            if (primary.ImpactTargets == 16)
            {
                first = previous;
                Check(action.PendingDamagePopups is [{ Target: 5, AttackId: 0x7A }] && battle.DamagePopups().Any(popup => popup.Hit.Target == 4), "Blade Beam released its secondary row on the first contact.");
            }
            if (primary.ImpactTargets == 32)
            {
                second = previous;
                Check(action.PendingDamagePopups is null && battle.DamagePopups().Any(popup => popup.Hit.Target == 5), "Blade Beam failed to release the secondary damage.");
            }
        });
        Check(first > 0 && second == first + 22, $"Blade Beam contacts occurred on {first} and {second}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
