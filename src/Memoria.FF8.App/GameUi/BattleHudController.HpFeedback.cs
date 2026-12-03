using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    private readonly Dictionary<string, PartyHpFeedback> partyHpFeedback = new(StringComparer.Ordinal);
    private double hpFeedbackSeconds;
    private double sampledHpFeedbackSeconds;

    private bool HpFeedbackPaused => readPresentationUi?.Invoke().Paused ?? session.Presentation?.UiState.Paused ?? false;

    private void ResetHpChangeFeedback()
    {
        partyHpFeedback.Clear();
        hpFeedbackSeconds = 0;
        sampledHpFeedbackSeconds = 0;
    }

    private void AdvanceHpChangeFeedback(TimeSpan elapsed)
    {
        if (!HighlightBattleHpChanges || HpFeedbackPaused)
        {
            return;
        }

        hpFeedbackSeconds += elapsed.TotalSeconds;
        sampledHpFeedbackSeconds = Math.Max(sampledHpFeedbackSeconds, hpFeedbackSeconds);
        IReadOnlyList<BattleGuardianForceCast> casts = session.GuardianForceCasts;
        foreach (BattleCombatant actor in session.Combatants)
        {
            if (actor.IsPlayer)
            {
                ObserveHpChange(actor, casts.FirstOrDefault(cast => cast.ActorId == actor.Id), session.GetGuardianForm(actor.Id));
            }
        }
    }

    private void UpdateHpChangeFeedbackPhase(TimeSpan? pendingPresentationElapsed)
    {
        if (HighlightBattleHpChanges && pendingPresentationElapsed is { } elapsed && !HpFeedbackPaused)
        {
            double remainder = Math.Clamp(elapsed.TotalSeconds * vitalsSpeed, 0, 1 / BattlePresentationTiming.CallbacksPerSecond);
            sampledHpFeedbackSeconds = Math.Max(sampledHpFeedbackSeconds, hpFeedbackSeconds + remainder);
        }
    }

    internal (float FromRatio, float ToRatio, float Strength, bool Healing) ReadHpChangeFeedback(BattleCombatant actor, BattleGuardianForceCast? cast, BattleGuardianFormState? form, BattlePresentedVital vital)
    {
        return HighlightBattleHpChanges && vital.MaximumHitPoints > 0 ? ObserveHpChange(actor, cast, form).Read(sampledHpFeedbackSeconds) : default;
    }

    private PartyHpFeedback ObserveHpChange(BattleCombatant actor, BattleGuardianForceCast? cast, BattleGuardianFormState? form)
    {
        // The native target changes at impact. Its displayed accumulator can continue rolling for seconds.
        BattlePresentedVital target = session.ReadPresentedVital(actor.Id, cast?.Command.ActionId);
        long? invocation = form is { Phase: BattleGuardianFormPhase.Active or BattleGuardianFormPhase.Finishing } ? form.InvocationId : null;
        PartyHpSample sample = new(actor, actor.Slot, actor.IsActive, cast?.Command, invocation, target);
        PartyHpFeedback feedback = partyHpFeedback.GetValueOrDefault(actor.Id).Observe(sample, sampledHpFeedbackSeconds);
        partyHpFeedback[actor.Id] = feedback;
        return feedback;
    }
}

internal readonly record struct PartyHpSample(BattleCombatant Actor, BattleRosterSlot? Slot, bool Active, BattleAttackCommand? Cast, long? FormInvocation, BattlePresentedVital Vital)
{
    public float Ratio => Math.Clamp(Vital.HitPoints / (float)Vital.MaximumHitPoints, 0, 1);

    public bool HasSameOwner(PartyHpSample previous)
    {
        return ReferenceEquals(Actor, previous.Actor) && Slot == previous.Slot && Active == previous.Active && ReferenceEquals(Cast, previous.Cast) && FormInvocation == previous.FormInvocation && Vital.MaximumHitPoints == previous.Vital.MaximumHitPoints;
    }
}

internal readonly record struct PartyHpFeedback(PartyHpSample Last, PartyHpChange Change)
{
    public PartyHpFeedback Observe(PartyHpSample current, double now)
    {
        if (!current.HasSameOwner(Last) || current.Vital.MaximumHitPoints <= 0)
        {
            return new(current, default);
        }

        float before = Last.Ratio;
        float after = current.Ratio;
        return before == after ? this : new(current, new(before, after, now));
    }

    public (float FromRatio, float ToRatio, float Strength, bool Healing) Read(double now) => Change.Read(now);
}

internal readonly record struct PartyHpChange(float FromRatio, float ToRatio, double StartedAt)
{
    private const double DurationSeconds = 0.65;

    public (float FromRatio, float ToRatio, float Strength, bool Healing) Read(double now)
    {
        float strength = FromRatio == ToRatio ? 0 : (float)Math.Clamp(1 - (now - StartedAt) / DurationSeconds, 0, 1);
        return (FromRatio, ToRatio, strength, ToRatio > FromRatio);
    }
}
