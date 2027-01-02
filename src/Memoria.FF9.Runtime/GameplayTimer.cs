using System.Text.Json.Serialization;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    // Ticks is a count of simulation steps. Older saves accounted every step at field rate.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long BattleTicks { get; set; }

    [JsonIgnore]
    public long PlayTicks => CalculatePlayTicks(Ticks, BattleTicks);

    public static long CalculatePlayTicks(long ticks, long battleTicks)
    {
        return checked(ticks + battleTicks * (Ff9Session.FieldTicksPerBattleTick - 1));
    }

    [JsonIgnore]
    internal int PlaySeconds => (int)Math.Min(8388607, PlayTicks / Ff9Session.FieldTicksPerSecond);

    public bool TimerVisible { get; set; }
    public bool TimerRunning { get; set; }
    public int TimerTicks { get; set; }

    // The countdown starts one hundredth below the requested whole second.
    // Event code reads rounded seconds, independently of the visible digits.
    private double RemainingTime => Math.Max(0, (double)TimerTicks / Ff9Session.FieldTicksPerSecond - 0.01);

    [JsonIgnore]
    public int TimerSeconds => Convert.ToInt32(RemainingTime);

    [JsonIgnore]
    public int DisplayedTimerSeconds => (int)RemainingTime;

    public void TickTimer(int ticks = 1)
    {
        if (TimerRunning && TimerTicks > 0)
        {
            TimerTicks = Math.Max(0, TimerTicks - ticks);
        }
    }
}
