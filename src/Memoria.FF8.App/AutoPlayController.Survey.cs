using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record AutoPlaySurveyBaseline(int Version, int FieldId, string ProgramHash, Dictionary<string, AutoPlayVisitGuard> Guards, string? CanonicalProgressFingerprint = null);

internal sealed partial class AutoPlayController
{
    private bool surveyAwaitingInitialization;

    // The world scene stays selected during combat. Check guards again before the settled encounter returns.
    internal static bool ShouldObserveWorldSurvey(SceneKind scene, BattleOutcome? battleOutcome) =>
        scene == SceneKind.WorldMap && battleOutcome != BattleOutcome.Active;

    private void ObserveSurveyOperation()
    {
        ObserveSurveyInitialization(getWorld());
    }

    private void ResetSurveySegment()
    {
        run.SurveyBaseline = null;
        run.SurveyProgressBeforeInitialization = null;
        surveyAwaitingInitialization = false;
    }

    private void BeginSurveySegment(GameWorld world, AutoPlaySurveyBaseline? previous = null)
    {
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Survey.Begin");
        if (world.Events.Scene.NativeFieldInitialization is not { Stage: NativeFieldInitializationStage.Completed } initialization)
        {
            run.SurveyBaseline = null;
            surveyAwaitingInitialization = world.Events.Scene.NativeFieldInitialization is { Stage: NativeFieldInitializationStage.Allocated or NativeFieldInitializationStage.Initializing };
            return;
        }
        // Comparison and renewal sample the same state. Keep both inside one read pass, never across ticks.
        string? canonical = ReadSurveyCanonicalProgress(world);
        var guards = world.Events.ReadPersistentSurveyPass(read => RefreshSurveyGuards(previous, run.VisitGuards, run.InspectedVisitsSinceProgress,
            field => ReadSurveyProgramHash(world, field), reads => ReadSurveyFingerprint(read, reads), run.ActiveTravelRoute is not null, canonical));
        run.SurveyBaseline = new(1, initialization.FieldId, initialization.ProgramHash, guards, canonical);
        surveyAwaitingInitialization = false;
    }

    internal static Dictionary<string, AutoPlayVisitGuard> RefreshSurveyGuards(AutoPlaySurveyBaseline? previous, IReadOnlyDictionary<string, AutoPlayVisitGuard> visits, HashSet<string> inspected, Func<int, string> readProgramHash, Func<IReadOnlyList<NativePersistentPredicateRead>, string?> readFingerprint, bool recordedTravel, string? canonical)
    {
        Dictionary<int, string> hashes = [];
        if (previous is not null)
        {
            foreach (string key in FindChangedSurveyVisits(previous, visits, ProgramHash, readFingerprint, recordedTravel, canonical))
            {
                inspected.Remove(key);
            }
        }
        Dictionary<string, AutoPlayVisitGuard> guards = new(visits.Count, StringComparer.Ordinal);
        foreach ((string key, AutoPlayVisitGuard guard) in visits)
        {
            if (guard.Version != AutoPlayVisitGuard.CurrentVersion || ProgramHash(guard.FieldId) != guard.ProgramHash || readFingerprint(guard.Reads) is not string fingerprint)
            {
                inspected.Remove(key);
                continue;
            }
            guards.Add(key, guard.Fingerprint == fingerprint ? guard : guard with { Fingerprint = fingerprint });
        }
        return guards;

        string ProgramHash(int field)
        {
            if (!hashes.TryGetValue(field, out string? hash))
            {
                hash = readProgramHash(field);
                hashes.Add(field, hash);
            }
            return hash;
        }
    }

    private void ObserveSurveyInitialization(GameWorld world)
    {
        if (world.Events.Scene.NativeFieldInitialization is { Stage: NativeFieldInitializationStage.Allocated } && world.Events.Frame == 0)
        {
            run.SurveyProgressBeforeInitialization ??= run.SurveyBaseline?.CanonicalProgressFingerprint ?? ReadSurveyCanonicalProgress(world);
            run.SurveyBaseline = null;
            surveyAwaitingInitialization = true;
            return;
        }
        if ((run.SurveyBaseline is null || surveyAwaitingInitialization && world.Events.Frame == 1) && world.Events.Scene.NativeFieldInitialization is { Stage: NativeFieldInitializationStage.Completed })
        {
            string? canonical = ReadSurveyCanonicalProgress(world);
            if (run.SurveyProgressBeforeInitialization is string previous && canonical is string current && previous != current)
            {
                run.InspectedVisitsSinceProgress.Clear();
                run.RefreshTargetVisit = null;
            }
            run.SurveyProgressBeforeInitialization = null;
            BeginSurveySegment(world);
        }
    }

    private void ObserveSurveySegmentChanges(GameWorld world)
    {
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Survey.ObserveChanges");
        if (run.SurveyBaseline is not { } baseline)
        {
            return;
        }
        if (baseline.Version != 1)
        {
            throw new InvalidDataException("The field survey baseline has an unsupported version.");
        }
        if (world.Events.Scene.NativeFieldInitialization is not { Stage: NativeFieldInitializationStage.Completed } initialization || baseline.FieldId != initialization.FieldId || baseline.ProgramHash != initialization.ProgramHash)
        {
            foreach (string key in baseline.Guards.Keys)
            {
                run.InspectedVisitsSinceProgress.Remove(key);
            }
            ResetSurveySegment();
            return;
        }
        BeginSurveySegment(world, baseline);
    }

    private string ReadSurveyProgramHash(GameWorld world, int field)
    {
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Survey.ProgramHash");
        return world.ReadAutoPlayFieldProgramHash(field);
    }

    private string? ReadSurveyFingerprint(Func<IReadOnlyList<NativePersistentPredicateRead>, string?> read, IReadOnlyList<NativePersistentPredicateRead> reads)
    {
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Survey.Fingerprint");
        return read(reads);
    }

    private static string? ReadSurveyCanonicalProgress(GameWorld world)
    {
        return world.Events.ReadPersistentPredicateFingerprint([new NativePersistentPredicateRead("PSHM_W", 256, 2)]);
    }

    internal static IReadOnlyList<string> FindChangedSurveyVisits(AutoPlaySurveyBaseline baseline, IReadOnlyDictionary<string, AutoPlayVisitGuard> currentGuards, Func<int, string> readProgramHash, Func<IReadOnlyList<NativePersistentPredicateRead>, string?> readFingerprint, bool recordedTravel = false, string? currentCanonicalProgressFingerprint = null)
    {
        if (baseline.Version != 1)
        {
            throw new InvalidDataException("The field survey baseline has an unsupported version.");
        }
        if (recordedTravel && baseline.CanonicalProgressFingerprint is string canonical && canonical == currentCanonicalProgressFingerprint)
        {
            // A recorded route has already activated this path. Its replay does not restart a survey of global state combinations.
            return [];
        }
        List<string> changed = [];
        foreach ((string key, AutoPlayVisitGuard previous) in baseline.Guards.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!currentGuards.TryGetValue(key, out AutoPlayVisitGuard? current) || previous.Version != AutoPlayVisitGuard.CurrentVersion || current.Version != AutoPlayVisitGuard.CurrentVersion || previous.FieldId != current.FieldId || previous.ProgramHash != current.ProgramHash || !previous.Reads.SequenceEqual(current.Reads) || readProgramHash(previous.FieldId) != previous.ProgramHash || readFingerprint(previous.Reads) is not string fingerprint || fingerprint != previous.Fingerprint)
            {
                changed.Add(key);
            }
        }
        return changed;
    }
}
