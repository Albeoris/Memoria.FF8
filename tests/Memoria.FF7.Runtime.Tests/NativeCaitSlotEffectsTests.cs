using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeCaitSlotEffectsTests
{
    public static void Run()
    {
        CheckCountdown();
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckDeath(0x69, 0x30);
            CheckDeath(0x6A, 7);
            CheckTransform();
        }
    }

    private static void CheckCountdown()
    {
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, () => throw new InvalidOperationException("The duration must not consume RNG."));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleCountdown(new(), 30, 17);
        for (int tick = 0; tick <= 30; tick++)
        {
            if (tick == 30)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.Serialize(state))!;
            }
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 30) && state.ImpactTargets == 0, $"Countdown duration changed at {tick}.");
        }
        foreach ((int duration, int age) in new[] { (-1, 0), (32768, 0), (30, -1), (30, 31) })
        {
            Ff7BattlePrimaryState invalid = Ff7BattlePrimaryEffects.ScheduleCountdown(new(), 0);
            Ff7BattlePrimaryCallback?[] callbacks = invalid.Slots.ToArray();
            callbacks[0] = new Ff7BattlePrimaryCountdown(duration) { Age = age };
            invalid = invalid with { Slots = callbacks };
            try
            {
                Ff7BattlePrimaryEffects.Advance(invalid, context);
            }
            catch (InvalidDataException)
            {
                continue;
            }
            throw new InvalidOperationException($"Countdown {age}/{duration} must be rejected.");
        }
    }

    private static void CheckDeath(byte result, ushort targets)
    {
        int contacts = 0;
        int previous = -1;
        bool model = false;
        int mask = 0;
        NativeCaitSlotsTests.CheckPresentations(result, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previous)
            {
                return;
            }
            previous = state.Tick;
            model |= result == 0x69 ? state.Draws.OfType<Ff7BattlePrimaryDeathMagicDraw>().Any(draw => draw.Group) : state.Draws.OfType<Ff7BattlePrimaryLevel5DeathDraw>().Any(draw => draw.Model);
            mask |= state.ImpactTargets;
            contacts += state.TargetReactions.Count;
        });
        Check(model && mask == targets && contacts == System.Numerics.BitOperations.PopCount(targets), $"Slots {result:X2} death model {model}, mask {mask:X}, contacts {contacts}.");
    }

    private static void CheckTransform()
    {
        int age = 0;
        int previous = -1;
        int scale = 0;
        bool sound = false;
        NativeCaitSlotsTests.CheckPresentations(0x6E, battle =>
        {
            scale = battle.GetActorScale(0);
            if (battle.PrimaryEffects is not { } state || state.Tick == previous)
            {
                return;
            }
            previous = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryCountdown>().FirstOrDefault() is { } countdown)
            {
                age++;
                Check(countdown.Age == age && scale == 4096 + Math.Min(age, 16) * 256 && state.ImpactTargets == 0, $"Transform scale {scale} at {countdown.Age}, expected step {age}.");
                if (age == 1)
                {
                    sound = battle.Capture().SoundRequests.Any(request => request.Sound == 41 && request.Pan == 64);
                }
            }
        });
        Check(age == 30 && scale == 8192 && sound, $"Transform elapsed {age}, scale {scale}, sound {sound}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
