using System.Text.Json.Serialization;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    // Ticks is a count of simulation steps. Older saves accounted every step at field rate.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long BattleTicks { get; set; }

    [JsonIgnore]
    internal int PlaySeconds => (int)Math.Min(8388607, (Ticks + BattleTicks * (Ff9Session.FieldTicksPerBattleTick - 1)) / Ff9Session.FieldTicksPerSecond);

    public bool TimerVisible { get; set; }
    public bool TimerRunning { get; set; }
    public int TimerTicks { get; set; }

    // The countdown starts one hundredth below the requested whole second.
    // Event code reads rounded seconds, independently of the visible digits.
    [JsonIgnore]
    public int TimerSeconds => Convert.ToInt32(Math.Max(0, (double)TimerTicks / Ff9Session.FieldTicksPerSecond - 0.01));

    public void TickTimer(int ticks = 1)
    {
        if (TimerRunning && TimerTicks > 0)
        {
            TimerTicks = Math.Max(0, TimerTicks - ticks);
        }
    }
}
