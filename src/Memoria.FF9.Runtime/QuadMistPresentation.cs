using System.Text.Json.Serialization;

namespace Memoria.FF9.Runtime;

public sealed partial class QuadMistMatch
{
    public const int BlockSteps = 9 / TicksPerStep;
    public const int FadeSteps = 33 / TicksPerStep;
    public const int ReturnSteps = 30 / TicksPerStep;
    public const int MoveTicks = 20;
    public const int MoveSteps = (MoveTicks + TicksPerStep - 1) / TicksPerStep;
    public int[] BlockOrder { get; set; } = [];
    public int ThinkTicks { get; set; }
    public int FakeSelections { get; set; }

    private static int Steps(int ticks) => (ticks + TicksPerStep - 1) / TicksPerStep;
    private int ThinkSteps => Steps(ThinkTicks + FakeSelections * 2);
    private int SelectionTick => (ThinkSteps - Delay) * TicksPerStep - ThinkTicks;

    [JsonIgnore]
    public int OpponentSelection => Phase == QuadMistPhase.Opponent && FakeSelections > 0 && SelectionTick >= 0 ? Math.Min(SelectionTick / 8, Hand(false).Length - 1) : -1;

    [JsonIgnore]
    public float CardTravel => Math.Clamp(((Phase == QuadMistPhase.ReturnHands ? ReturnSteps : MoveSteps) - Delay) * TicksPerStep / (float)MoveTicks, 0, 1);

    [JsonIgnore]
    public int DealTick => Phase switch
    {
        QuadMistPhase.Blocks => (BlockOrder.Length * BlockSteps - Delay) * TicksPerStep,
        QuadMistPhase.Coin => (Board.Count(cell => cell < Empty) * BlockSteps + CoinDelay - Delay) * TicksPerStep,
        _ => 40
    };

    [JsonIgnore]
    public float Fade => Math.Clamp((Phase == QuadMistPhase.Blocks ? DealTick + FadeSteps * TicksPerStep : (FadeSteps - Delay) * TicksPerStep) * 8 / 255f, 0, 1);

    public int BlockTick(int cell)
    {
        if (Phase != QuadMistPhase.Blocks)
        {
            return 9;
        }
        int index = Array.IndexOf(BlockOrder, cell);
        return DealTick - index * BlockSteps * TicksPerStep;
    }
}
