using System.Text.Json.Serialization;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public bool TimerVisible { get; set; }
    public bool TimerRunning { get; set; }
    public int TimerTicks { get; set; }

    // The countdown starts one hundredth below the requested whole second.
    // Event code reads rounded seconds, independently of the visible digits.
    [JsonIgnore]
    public int TimerSeconds => Convert.ToInt32(Math.Max(0, (double)TimerTicks / Ff9Session.FieldTicksPerSecond - 0.01));

    public void TickTimer()
    {
        if (TimerRunning && TimerTicks > 0)
        {
            TimerTicks--;
        }
    }
}
