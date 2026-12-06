namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    private static GameState AdvanceNativePlaytime(GameState candidate)
    {
        if (candidate.Playtime is not { } playtime)
        {
            return candidate;
        }
        NativeExamTimerState timer = candidate.ExamTimer ?? throw new InvalidDataException("Native playtime requires its exact4701B0 admitted call count.");
        NativePlaytimeState advanced = playtime.AdvanceTo(timer.ClockCalls);
        return ReferenceEquals(playtime, advanced) ? candidate : candidate with { Playtime = advanced };
    }

    private static void ValidateNativePlaytime(GameState state)
    {
        state.Playtime?.Validate();
        state.SceneClock?.Validate();
        if (state.Playtime is { } playtime && (state.ExamTimer is null || playtime.ClockCalls != state.ExamTimer.ClockCalls))
        {
            throw new InvalidDataException("Native playtime and exam timer disagree about admitted4701B0 calls.");
        }
    }
}
