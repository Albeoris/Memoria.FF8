using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public enum BattleTurnForecastKind
{
    Turn,
    GuardianForce
}

/// <summary>One predicted turn. <see cref="PollsUntil"/> counts native ATB polls from now; 0 means ready now.</summary>
public sealed record BattleTurnForecastEntry(string ActorId, bool IsPlayer, BattleTurnForecastKind Kind, long PollsUntil, int? GuardianForceId = null);

/// <summary>
/// Forecast input for one participant. <paramref name="Gain"/> is the raw gauge gain per poll (0 when the gauge cannot fill).
/// <paramref name="SummonPolls"/> is set while the participant charges a GF; its gauge stays empty until the summon resolves.
/// <paramref name="HeldGain"/> is gain a hold (such as a rear-facing freeze) consumes before the gauge resumes filling.
/// </summary>
public sealed record BattleTurnForecastParticipant(string ActorId, bool IsPlayer, int Current, int Maximum, int Gain, bool Ready, long? SummonPolls = null, int? GuardianForceId = null, int HeldGain = 0);

/// <summary>
/// Order of events that land on the same native poll. The poll registers full enemy gauges, whose AI callbacks
/// (4847B0) are queued before the script task pass that publishes a completed GF charge; a party member who becomes
/// ready on that poll still has to choose a command, so it acts after both.
/// </summary>
public static class NativeBattleSamePollOrder
{
    public const int EnemyTurn = 0;
    public const int GuardianForce = 1;
    public const int PartyTurn = 2;

    public static int Rank(bool isPlayer, BattleTurnForecastKind kind)
    {
        return kind == BattleTurnForecastKind.GuardianForce ? GuardianForce : isPlayer ? PartyTurn : EnemyTurn;
    }
}

/// <summary>
/// Pure FFX-style turn order forecast over the native ATB rules. In Turn-Based mode battle time is held while any
/// participant is ready or an action is pending, so action duration does not shift the order. Status timers
/// (Haste/Slow expiry), enemy scripts and reinforcements are not simulated: the result is the most likely order.
/// </summary>
public static class BattleTurnForecaster
{
    public static ImmutableArray<BattleTurnForecastEntry> Forecast(IReadOnlyList<BattleTurnForecastParticipant> participants, int count)
    {
        ArgumentNullException.ThrowIfNull(participants);
        if (count <= 0 || participants.Count == 0)
        {
            return [];
        }
        ImmutableArray<BattleTurnForecastEntry>.Builder result = ImmutableArray.CreateBuilder<BattleTurnForecastEntry>(count);
        // Next pending event per participant, or null when it has no future event.
        long?[] next = new long?[participants.Count];
        bool[] summonPending = new bool[participants.Count];
        for (int index = 0; index < participants.Count; index++)
        {
            BattleTurnForecastParticipant participant = participants[index];
            if (participant.Maximum <= 0 || participant.Current < 0 || participant.HeldGain < 0)
            {
                throw new ArgumentException("Forecast participants require a positive gauge maximum and non-negative current value.", nameof(participants));
            }
            if (participant.SummonPolls is long summon)
            {
                summonPending[index] = true;
                next[index] = Math.Max(0, summon);
            }
            else if (participant.Ready)
            {
                next[index] = 0;
            }
            else if (participant.Gain > 0)
            {
                next[index] = PollsToFill(participant.Maximum - Math.Min(participant.Current, participant.Maximum) + participant.HeldGain, participant.Gain);
            }
        }
        while (result.Count < count)
        {
            int selected = -1;
            for (int index = 0; index < participants.Count; index++)
            {
                // Same-poll events follow NativeBattleSamePollOrder; equal ranks keep combatant order.
                if (next[index] is long candidate && (selected < 0 || candidate < next[selected]!.Value || candidate == next[selected]!.Value && Rank(index) < Rank(selected)))
                {
                    selected = index;
                }
            }
            if (selected < 0)
            {
                break;
            }
            BattleTurnForecastParticipant participant = participants[selected];
            long at = next[selected]!.Value;
            if (summonPending[selected])
            {
                result.Add(new(participant.ActorId, participant.IsPlayer, BattleTurnForecastKind.GuardianForce, at, participant.GuardianForceId));
                summonPending[selected] = false;
            }
            else
            {
                result.Add(new(participant.ActorId, participant.IsPlayer, BattleTurnForecastKind.Turn, at));
            }
            // After acting (or after the summon resolves) the gauge restarts from empty.
            next[selected] = participant.Gain > 0 ? at + PollsToFill(participant.Maximum, participant.Gain) : null;
        }
        return result.ToImmutable();

        int Rank(int index) => NativeBattleSamePollOrder.Rank(participants[index].IsPlayer, summonPending[index] ? BattleTurnForecastKind.GuardianForce : BattleTurnForecastKind.Turn);
    }

    public static long PollsToFill(int remaining, int gain)
    {
        if (gain <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gain));
        }
        return remaining <= 0 ? 0 : ((long)remaining + gain - 1) / gain;
    }
}

public sealed partial class BattleSession
{
    /// <summary>Predicts the next <paramref name="count"/> turns from the live native gauges. Empty when no native clock is available.</summary>
    public ImmutableArray<BattleTurnForecastEntry> ForecastTurnOrder(int count)
    {
        if (count <= 0 || Outcome != BattleOutcome.Active || definition.NativeClockRules is not { } rules)
        {
            return [];
        }
        int speedBias = definition.StatusTimingPolicy?.Atb?.ParticipantSpeedBias ?? 30;
        List<BattleTurnForecastParticipant> participants = [];
        try
        {
            foreach (BattleCombatant actor in combatants)
            {
                if (actor.NativeAtb is not { } gauge || !IsNativeBattleCapable(actor) || actor.Suspended)
                {
                    continue;
                }
                uint battleStatuses = NativeBattleStatusBits(actor);
                // Status gates only: busy/acting flags are ignored so an actor mid-action still has its future turns forecast.
                bool canFill = (NativeSavedStatusBits(actor) & 5) == 0 && (battleStatuses & 9) == 0;
                int gain = canFill ? NativeBattleAtbState.FrameGain(actor.NativeAtbSpeed, rules.AtbSpeedMultiplier, battleStatuses, speedBias) : 0;
                // A rear-facing freeze consumes gain before the gauge resumes, exactly as the live clock does.
                int heldGain = actor.NativeRearFacingFreeze is { Remaining: > 0 } freeze && (battleStatuses & NativeRearFacingRule.Status) != 0 ? freeze.Remaining : 0;
                long? summonPolls = null;
                int? guardianForceId = null;
                if (guardianForceCasts.TryGetValue(actor.Id, out BattleGuardianForceCast? cast) && (battleStatuses & 0x80000000) != 0)
                {
                    bool alive = guardianForces.GetValueOrDefault(cast.Command.ActionId) is { HitPoints: > 0 };
                    // The same charge rule as DispatchGuardianForceCasts: a cancelled or held charge has no predictable turn.
                    if (NativeBattleGuardianForceRules.ChargeStep(alive, actor.IsActive, NativeSavedStatusBits(actor), battleStatuses, actor.NativeCombatantFlags, actor.Suspended) is not int decrement || decrement == 0)
                    {
                        continue;
                    }
                    summonPolls = BattleTurnForecaster.PollsToFill(cast.RemainingTicks, decrement);
                    guardianForceId = cast.Command.ActionId;
                }
                participants.Add(new(actor.Id, actor.IsPlayer, gauge.Current, gauge.Maximum, gain, actor.IsReady, summonPolls, guardianForceId, heldGain));
            }
        }
        catch (NotSupportedException)
        {
            // A participant without its native speed owner cannot be forecast; show nothing rather than a wrong order.
            return [];
        }
        return BattleTurnForecaster.Forecast(participants, count);
    }
}
