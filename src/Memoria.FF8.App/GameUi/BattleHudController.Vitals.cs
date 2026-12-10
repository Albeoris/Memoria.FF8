using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    private readonly Dictionary<string, PartyVitalsSample> previousVitals = new(StringComparer.Ordinal);
    private long? vitalsCallback;
    private float vitalsPhase = 1;
    private double vitalsSpeed = 1;

    internal void CaptureVitalsBeforeCallback(TimeSpan battleElapsed, TimeSpan presentationElapsed)
    {
        if (session.Presentation?.Graphics is not { } graphics || session.NativeHostCallbacks is not long callback)
        {
            return;
        }
        vitalsSpeed = presentationElapsed.Ticks > 0 ? battleElapsed.Ticks / (double)presentationElapsed.Ticks : 1;
        long callbacks = BattlePresentationTiming.Advance(graphics.PresentationSubticks, graphics.PresentationHalfSubtick, battleElapsed).Callbacks;
        if (callbacks == 0)
        {
            return;
        }

        previousVitals.Clear();
        vitalsCallback = null;
        vitalsPhase = 1;
        if (callbacks != 1)
        {
            return;
        }

        // Keep one callback of display history. The battle still uses the original HUD values and readiness timing.
        IReadOnlyList<BattleGuardianForceCast> casts = session.GuardianForceCasts;
        foreach (BattleCombatant actor in Party)
        {
            BattleGuardianForceCast? cast = casts.FirstOrDefault(cast => cast.ActorId == actor.Id);
            BattleGuardianFormState? form = session.GetGuardianForm(actor.Id);
            BattlePresentedVital vital = session.ReadDisplayedVital(actor.Id, cast?.Command.ActionId);
            previousVitals.Add(actor.Id, PartyVitalsSample.Read(actor, cast, form, vital, session.IsCommandReady(actor.Id)));
        }
        vitalsCallback = callback + 1;
        vitalsPhase = 0;
    }

    internal void UpdateVitalsPresentationPhase(TimeSpan? pendingPresentationElapsed)
    {
        UpdateHpChangeFeedbackPhase(pendingPresentationElapsed);
        if (vitalsCallback is null || vitalsCallback != session.NativeHostCallbacks || session.Presentation?.Graphics is not { } graphics)
        {
            vitalsPhase = 1;
            return;
        }
        if (pendingPresentationElapsed is not { } elapsed)
        {
            return;
        }
        double callbackPhase = (graphics.PresentationSubticks + (graphics.PresentationHalfSubtick ? 0.5 : 0)) / TimeSpan.TicksPerSecond;
        vitalsPhase = (float)Math.Clamp(callbackPhase + elapsed.TotalSeconds * vitalsSpeed * BattlePresentationTiming.CallbacksPerSecond, vitalsPhase, 1);
    }

    internal (int HitPoints, float Gauge) ReadAnimatedVitals(BattleCombatant actor, BattleGuardianForceCast? cast, BattleGuardianFormState? form, BattlePresentedVital vital)
    {
        PartyVitalsSample current = PartyVitalsSample.Read(actor, cast, form, vital, session.IsCommandReady(actor.Id));
        return vitalsPhase >= 1 || vitalsCallback != session.NativeHostCallbacks || !previousVitals.TryGetValue(actor.Id, out PartyVitalsSample previous)
            ? (current.Vital.HitPoints, current.Gauge)
            : current.InterpolateFrom(previous, vitalsPhase);
    }
}

internal readonly record struct PartyVitalsSample(BattleCombatant Actor, BattleAttackCommand? Cast, int? Form, BattlePresentedVital Vital, float Gauge, bool Ready)
{
    public static PartyVitalsSample Read(BattleCombatant actor, BattleGuardianForceCast? cast, BattleGuardianFormState? form, BattlePresentedVital vital, bool ready)
    {
        float gauge = actor.NativeAtb is { } native ? native.Current / (float)native.Maximum : actor.Atb / (float)BattleSession.AtbMaximum;
        if (cast is not null)
        {
            gauge = cast.InitialTicks == 0 ? 0 : cast.RemainingTicks / (float)cast.InitialTicks;
        }
        return new(actor, cast?.Command, form?.GuardianForceId, vital, gauge, ready);
    }

    public (int HitPoints, float Gauge) InterpolateFrom(PartyVitalsSample previous, float phase)
    {
        if (!ReferenceEquals(Actor, previous.Actor) || !ReferenceEquals(Cast, previous.Cast) || Form != previous.Form || Vital.MaximumHitPoints != previous.Vital.MaximumHitPoints)
        {
            return (Vital.HitPoints, Gauge);
        }

        int hp = (int)MathF.Round(previous.Vital.HitPoints + (Vital.HitPoints - previous.Vital.HitPoints) * phase);
        bool gaugeCanInterpolate = Cast is not null || !Ready && !previous.Ready && Gauge >= previous.Gauge;
        float gauge = gaugeCanInterpolate ? previous.Gauge + (Gauge - previous.Gauge) * phase : Gauge;
        return (hp, gauge);
    }
}
