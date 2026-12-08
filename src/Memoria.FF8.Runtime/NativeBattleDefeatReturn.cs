namespace Memoria.FF8.Runtime;

public sealed record NativeBattleDefeatReturnBranch(ushort PersistentFlags182)
{
    public bool ResumePreviousScene => (PersistentFlags182 & 0x200) != 0;
}

public sealed record NativeBattleAbandonedWait(long FiberSequence, int NextOperation, long WaitUntil);

public sealed record NativeBattleAbandonment(BattleEncounterOccurrence Encounter, NativeBattleDefeatReturnBranch Branch, long EntryClockCalls, long ExitClockCalls, int CombatCallbacks)
{
    public NativeBattleAbandonedWait? ScriptWait { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long BattleTimerCallReduction { get; init; }

    internal static bool IsClockIntervalValid(long entry, long exit, int callbacks, long reduction) => entry >= 0 && callbacks >= 0 && reduction >= 0 && reduction <= 2L * callbacks && exit == checked(entry + 4L * callbacks - reduction);

    public void Validate()
    {
        Encounter.Validate();
        if (Encounter.ScriptedOwner is { } owner ? ScriptWait is null || ScriptWait.FiberSequence < 0 || ScriptWait.NextOperation != owner.Operation + 1 || ScriptWait.WaitUntil != Encounter.SourceFrame + 1 : ScriptWait is not null)
        {
            throw new InvalidDataException("Abandoned BATTLE requires its actual suspended typed wait, without a return frame or completed fiber.");
        }
        if (Branch.ResumePreviousScene || !IsClockIntervalValid(EntryClockCalls, ExitClockCalls, CombatCallbacks, BattleTimerCallReduction))
        {
            throw new InvalidDataException("Abandoned battle requires the actual fresh-field75 branch and executed callback interval.");
        }
    }
}

public sealed partial class GameSession
{
    public void EnterNativeDefeatField75(NativeBattleAbandonment abandoned)
    {
        abandoned.Validate();
        byte? result = acceptedBattleObservation?.NativeResult ?? (State.Battle is { Definition.NativeEntry: not null } battle ? BattleSession.ReadNativeResult(battle.Outcome) : null);
        if (!State.AppliedBattleResultIds.Contains(abandoned.Encounter.OccurrenceId, StringComparer.Ordinal) || State.ExamTimer?.ClockCalls != abandoned.ExitClockCalls || result != 1)
        {
            throw new InvalidDataException("Fresh defeat allocation requires its applied native result1 and actual process clock.");
        }
        State = CaptureLiveBattle(State);
        liveBattle = null;
        AcceptBattleObservation(null);
        GameState candidate = PrepareFieldRequest(75, 0) with
        {
            FieldLoadContext = NativeFieldLoadContext.FromBattleDefeat(abandoned.Branch),
            Battle = null,
            RandomEncounters = State.RandomEncounters is { } random ? random with { Pending = null } : null,
            AbandonedNativeBattles = [.. State.AbandonedNativeBattles ?? [], abandoned]
        };
        Dialog = null;
        Change(candidate);
    }
}
