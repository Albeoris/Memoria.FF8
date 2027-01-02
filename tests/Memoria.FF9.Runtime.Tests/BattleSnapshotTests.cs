using System.Text.Json;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleSnapshotTests
{
    private static readonly JsonSerializerOptions SaveOptions = new() { IncludeFields = true, IgnoreReadOnlyProperties = true };

    internal static byte[] Encode<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, SaveOptions);

    internal static Ff9Battle Resume(Ff9Resources resources, Ff9Battle battle, GameProgress progress, byte[] globals, out GameProgress other, out byte[] variables)
    {
        Ff9Battle.Snapshot saved = Copy(battle.Capture(false));
        other = Copy(progress);
        variables = [.. globals];
        return Ff9Battle.Restore(resources, other, variables, saved, retainEffectGraphics: false);

        static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(Encode(value), SaveOptions) ?? throw new InvalidDataException("Empty snapshot.");
    }

    internal static void TestEntryCamera(Ff9Resources resources, int id)
    {
        GameProgress progress = new() { LastBattle = id };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        Ff9Battle direct = Resume(resources, battle, progress, globals, out GameProgress headless, out byte[] variables);
        Ff9Battle.Snapshot start = battle.Capture(false);
        Ff9Battle legacy = Ff9Battle.Restore(resources, progress, globals, start with { Visuals = start.Visuals with { OpeningFrame = 16 } }, retainEffectGraphics: false);
        for (int tick = 16; tick < 32; tick++)
        {
            Require(legacy.AdvanceOpening(32, null), "the existing opening frame counts toward the remaining camera duration");
            if (tick is 16 or 24)
            {
                progress.Ticks = legacy.Frame;
                legacy = Resume(resources, legacy, progress, globals, out progress, out globals);
            }
        }
        Require(!legacy.AdvanceOpening(32, null) && legacy.Frame == 3 && legacy.OpeningFrame + legacy.Frame == 32, "the camera ends at the original deadline after both restores");
        for (int tick = 0; tick < legacy.Frame; tick++)
        {
            direct.Tick();
        }
        Ff9Battle.Snapshot after = legacy.Capture(false);
        Ff9Battle.Snapshot expected = direct.Capture(false);
        Require(Encode(after.Machine).SequenceEqual(Encode(expected.Machine)) && variables.SequenceEqual(globals), "actor initialization and the first root step execute exactly once");
        Require(headless.Random.State == progress.Random.State && after.Queue.SequenceEqual(expected.Queue), "setup consumes the same randomness and schedules the same commands with or without the camera");
        Require(legacy.CurrentTiming == null && legacy.Actions.Count == 0, "queued attacks wait for the gameplay loop");
        Require(legacy.Units.Where(unit => unit.Hidden).All(unit => unit.StartsPaused), "the opening offset is not added to an absent actor after a legacy restore");
        if (id == 938)
        {
            Require(after.Queue is [{ Kind: BattleActionKind.ScriptSequence }], "the opening script is queued before the camera releases");
        }
    }

    internal static void ResumeOpening(Ff9Resources resources, Ff9Session session)
    {
        Ff9Battle battle = session.Battle ?? throw new InvalidOperationException("The scripted formation has not started.");
        long start = session.Progress.Ticks;
        long combat = session.Progress.BattleTicks;
        Ff9Session timed = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        timed.Progress.TimerTicks = Ff9Session.FieldTicksPerSecond;
        timed.Progress.TimerRunning = true;
        for (int i = 0; i < Ff9Session.BattleTicksPerSecond; i++)
        {
            if (i == 7)
            {
                timed = Ff9Session.Restore(resources, timed.Capture(), retainEffectGraphics: false);
            }
            Require(timed.Progress.TimerTicks > 0, "the countdown does not expire early");
            timed.Tick();
        }
        Require(timed.Progress.TimerTicks == 0 && timed.Progress.PlaySeconds == session.Progress.PlaySeconds + 1, "one second of combat across a saved frame");
        HashSet<string> steps = [];
        Ff9Session copy = Restore("entry");
        List<FieldSound> originalSounds = [];
        List<FieldSound> restoredSounds = [];
        battle.Sound += originalSounds.Add;
        copy.Battle!.Sound += restoredSounds.Add;
        for (int tick = 0; tick < 4096 && !battle.Finished; tick++)
        {
            FieldInput input = battle.AutoPlayInput();
            session.Tick(input);
            copy.Tick(input);
            Require(originalSounds.SequenceEqual(restoredSounds), "only new sounds are dispatched once");
            originalSounds.Clear();
            restoredSounds.Clear();
            if (battle.Finished)
            {
                break;
            }

            string? step = battle.CurrentTiming switch
            {
                { Kind: BattleActionKind.Attack } attack when battle.Frame == attack.Impact => "before impact",
                { Kind: BattleActionKind.Attack } attack when battle.Frame == attack.Impact + 1 => "after impact",
                { Kind: BattleActionKind.ScriptSequence } => "script",
                _ when battle.Phase == 8 => "result",
                _ when battle.ReadySlot.HasValue => "ready",
                _ => null
            };
            if (step != null && !steps.Contains(step))
            {
                Require(copy.Capture().AsSpan().SequenceEqual(session.Capture()), $"state reached {step} without divergence");
                copy = Restore(step);
                copy.Battle!.Sound += restoredSounds.Add;
            }
        }
        Require(steps.IsSupersetOf(["entry", "ready", "before impact", "after impact", "script", "result"]), "the opening reached every restore boundary");
        Require(session.Battle == null && copy.Battle == null && session.Progress.BattleResult == 1, "both suspended field scripts resume after the encounter");
        Require(session.Progress.BattleTicks - combat == session.Progress.Ticks - start, "session counts each battle step once, including the return to field");
        Require(copy.Capture().AsSpan().SequenceEqual(session.Capture()), "result, inventory, RNG and field PCs agree after the resumed battle");

        Ff9Session Restore(string step)
        {
            steps.Add(step);
            byte[] data = session.Capture();
            using MemoryStream stream = new(data);
            Require(Ff9Session.ReadSaveLanguage(stream) == resources.Language, "battle saves expose the selected event language");
            // Cross the presentation boundary in both directions. Reconstruct
            // retained commands from the launch facts, without firing impacts.
            Ff9Session loaded = Ff9Session.Restore(resources, data, retainEffectGraphics: steps.Count % 2 == 0);
            Require(loaded.Battle?.Frame == battle.Frame && loaded.Battle.CurrentTiming == battle.CurrentTiming, $"battle clock and timing at {step}");
            Require(loaded.Capture().AsSpan().SequenceEqual(data), $"the snapshot round-trips at {step}");
            return loaded;
        }
    }

    private static void Require(bool value, string condition)
    {
        if (!value)
        {
            throw new InvalidOperationException($"Battle snapshot failed: {condition}.");
        }
    }
}
