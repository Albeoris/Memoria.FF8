namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryCountdown(int Duration) : Ff7BattlePrimaryCallback;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleCountdown(Ff7BattlePrimaryState state, int duration, int owner = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)duration, (uint)short.MaxValue);
        return Schedule(state, new Ff7BattlePrimaryCountdown(duration) { Owner = owner });
    }

    private static Ff7BattlePrimaryCountdown? ExecuteCountdown(Ff7BattlePrimaryCountdown countdown)
    {
        if ((uint)countdown.Duration > short.MaxValue || (uint)countdown.Age > (uint)countdown.Duration)
        {
            throw new InvalidDataException("FFVII primary countdown state is outside its duration.");
        }
        return countdown.Age == countdown.Duration ? null : countdown with { Age = countdown.Age + 1 };
    }
}
