using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class CrossoverGuestGameplayPreferences
{
    public static bool NeedsMagicPreview(GameplaySaveComponentDocument document, GameplayPreferences requested)
    {
        GameplaySaveRules rules = ReadProgression(document).Rules;
        return MagicRulesDiffer(document.Characters.Magic, rules.Preferences, Prepare(rules, requested));
    }

    public static MagicModePreview Preview(GameplaySaveComponentDocument document, NativeCharacterVitals installed, GameplayPreferences requested)
    {
        GameplayPreferences preferences = Prepare(ReadProgression(document).Rules, requested);
        return PreviewMagic(document, installed, preferences);
    }

    public static GameplaySaveComponentDocument Apply(GameplaySaveComponentDocument document, NativeCharacterVitals installed, GameplayPreferences requested)
    {
        GameplaySaveProgression progression = ReadProgression(document);
        GameplaySaveRules rules = progression.Rules;
        GameplayPreferences preferences = Prepare(rules, requested);
        GameplaySaveCharacters characters = MagicRulesDiffer(document.Characters.Magic, rules.Preferences, preferences)
            ? GameplaySaveCharacters.Capture(PreviewMagic(document, installed, preferences).Vitals)
            : document.Characters;
        return document with { Characters = characters, Progression = progression with { Rules = rules with { Preferences = preferences, PendingPreferences = null, PendingMagicModeReview = false } } };
    }

    private static MagicModePreview PreviewMagic(GameplaySaveComponentDocument document, NativeCharacterVitals installed, GameplayPreferences preferences)
    {
        NativeCharacterVitals vitals = CrossoverGuestRecord.WithLoadoutMaximumHp(document.RestoreCharacterVitals(installed), document.BattleLoadouts);
        return MagicModeCoordinator.Preview(vitals, preferences);
    }

    private static GameplaySaveProgression ReadProgression(GameplaySaveComponentDocument document)
    {
        return document.Progression ?? throw new InvalidDataException("The suspended FFVIII save has no durable gameplay options.");
    }

    private static GameplayPreferences Prepare(GameplaySaveRules rules, GameplayPreferences requested)
    {
        if ((rules.Preferences.Difficulty == BattleDifficulty.Hardcore || rules.PendingPreferences?.Difficulty == BattleDifficulty.Hardcore) &&
            (requested.Difficulty != BattleDifficulty.Hardcore || GameplayPreferences.NewGameOptions.Any(option => option.RequiredOnHardcore && !option.IsEnabled(requested))))
        {
            throw new InvalidOperationException("Hardcore cannot be disabled and its gameplay rules must remain enabled.");
        }
        GameplayPreferences preferences = requested.NormalizeForDifficulty();
        preferences.Validate();
        return preferences;
    }

    private static bool MagicRulesDiffer(GameplaySaveMagic magic, GameplayPreferences current, GameplayPreferences requested)
    {
        return magic.SharedMagicStock != requested.SharedMagicStock || magic.InfiniteMagic != requested.InfiniteMagic || magic.UnlimitedMagic != requested.Tuning.UnlimitedMagic || current.Tuning.LevelBasedStatBonuses != requested.Tuning.LevelBasedStatBonuses;
    }
}
