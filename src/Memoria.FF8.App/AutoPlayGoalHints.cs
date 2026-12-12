using System.Text.Json;
using Memoria.AutoPlay;
using Memoria.FF8.Events;

namespace Memoria.FF8;

internal sealed class AutoPlayGoalHints
{
    private const int MaximumBytes = 256 * 1024;
    private readonly HashSet<Goal> goals;
    private readonly Dictionary<Goal, RemoteGoalObservation> remoteObservations = [];

    private AutoPlayGoalHints(HashSet<Goal> goals)
    {
        this.goals = goals;
    }

    internal static AutoPlayGoalHints? Load(string? path)
    {
        if (path is null)
        {
            return null;
        }

        using FileStream input = File.OpenRead(path);
        if (input.Length is 0 or > MaximumBytes)
        {
            throw new InvalidDataException("The autoplay goal catalog must be between 1 and 256 KiB.");
        }

        byte[] data = new byte[(int)input.Length];
        input.ReadExactly(data);
        Goal?[] entries = JsonSerializer.Deserialize<Goal?[]>(data) ?? [];
        HashSet<Goal> goals = [];
        foreach (Goal? entry in entries)
        {
            if (entry is { VisitKey.Length: > 0, EventId.Length: > 0 } && IsDigest(entry.ProgramHash) && IsDigest(entry.ConditionSignature))
            {
                goals.Add(entry with { ProgramHash = entry.ProgramHash.ToUpperInvariant(), ConditionSignature = entry.ConditionSignature.ToUpperInvariant() });
            }
        }
        return goals.Count == 0 ? null : new(goals);
    }

    internal bool Contains(string visitKey, string eventId, string programHash, string conditionSignature) => goals.Contains(new(visitKey, eventId, programHash, conditionSignature));

    internal Func<AutoPlayNavigationVisit, AutoPlayEvent, bool> ForPlan(AutoPlayRunState state, int story, string currentNavigation, NativePartyBindingMemory? bindings, Func<AutoPlayEvent, EventPredicateState?> readReachableLocalCondition, Func<AutoPlayVisitGuard, string?> readFingerprint)
    {
        Dictionary<string, bool> currentGuards = new(StringComparer.Ordinal);
        return (visit, candidate) =>
        {
            if (candidate.ConditionSignature is null ||
                !state.VisitGuards.TryGetValue(visit.Key, out AutoPlayVisitGuard? guard) || guard.Version != AutoPlayVisitGuard.CurrentVersion ||
                !state.NavigationReceipts.TryGetValue(visit.Key, out AutoPlayNavigationReceipt? receipt) || receipt.FieldId != guard.FieldId || receipt.ProgramHash != guard.ProgramHash ||
                visit.VisitKey != FormattableString.Invariant($"{guard.FieldId}:{story}"))
            {
                return false;
            }

            Goal goal = new(visit.VisitKey, candidate.Id, guard.ProgramHash, candidate.ConditionSignature);
            if (!goals.Contains(goal))
            {
                return false;
            }

            RemoteGoalObservation current = new(visit.Key, guard.Fingerprint, bindings);
            if (visit.Key == currentNavigation)
            {
                EventPredicateState? native = readReachableLocalCondition(candidate);
                if (native is null || native.Fingerprint != candidate.ConditionSignature)
                {
                    return false;
                }
                if (native.DeferredOperations.Count == 0 && native.Values.All(value => guard.Reads.Contains(new(value.Opcode, value.Address, value.Width))))
                {
                    remoteObservations[goal] = current;
                }
                else
                {
                    remoteObservations.Remove(goal);
                }
                return true;
            }

            // Only conditions fully covered by a same-run persistent guard can travel with the goal.
            if (!remoteObservations.TryGetValue(goal, out RemoteGoalObservation? previous) || previous != current)
            {
                return false;
            }
            if (!currentGuards.TryGetValue(visit.Key, out bool matches))
            {
                matches = readFingerprint(guard) == guard.Fingerprint;
                currentGuards.Add(visit.Key, matches);
            }
            return matches;
        };
    }

    private static bool IsDigest(string? digest)
    {
        return digest is { Length: 64 } && digest.All(Uri.IsHexDigit);
    }

    private sealed record Goal(string VisitKey, string EventId, string ProgramHash, string ConditionSignature);
    private sealed record RemoteGoalObservation(string NavigationKey, string PersistentFingerprint, NativePartyBindingMemory? Bindings);
}
