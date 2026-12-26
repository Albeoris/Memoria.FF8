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

    internal static void ResumeOpening(Ff9Resources resources, Ff9Session session)
    {
        Ff9Battle battle = session.Battle ?? throw new InvalidOperationException("The scripted formation has not started.");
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
