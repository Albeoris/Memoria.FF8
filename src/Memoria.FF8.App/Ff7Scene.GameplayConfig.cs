using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private static readonly string[] GuestGameplaySettings =
    [
        "Difficulty", "Gunblade trigger", "Limit once per turn", "Invincibility once per battle", "Selphie card Slots",
        "Draw once per spell", "Shared magic stock", "Infinite magic", "Card Mod once", "Experience gains"
    ];

    private GameplaySaveComponentDocument? ReadGuestGameplayDocument()
    {
        return HasActiveGuestMenu ? suspendedGuests.Read() : null;
    }

    private void PopulateGuestGameplaySettings(MenuData data)
    {
        if (ReadGuestGameplayDocument()?.Progression?.Rules is not { } rules)
        {
            return;
        }
        GameplayPreferences preferences = rules.PendingPreferences ?? rules.Preferences;
        Set("Difficulty", preferences.Difficulty.ToString());
        Set("Gunblade trigger", preferences.GunbladeMode.ToString());
        Set("Limit once per turn", Toggle(preferences.LimitOncePerTurn));
        data.LimitOncePerTurnForced = IsGuestLimitOncePerTurnForced(preferences);
        Set("Invincibility once per battle", Toggle(preferences.InvincibilityOncePerBattle));
        Set("Selphie card Slots", Toggle(preferences.SelphieCardSlots));
        Set("Draw once per spell", Toggle(preferences.DrawOncePerSpell));
        Set("Shared magic stock", Toggle(preferences.SharedMagicStock));
        Set("Infinite magic", Toggle(preferences.InfiniteMagic));
        Set("Card Mod once", Toggle(preferences.CardModOnce));
        if (ReadExperienceInput(rules) is { } input)
        {
            Set("Experience gains", Toggle(!input.ExperienceDisabled));
        }
        if (rules.PendingMagicModeReview)
        {
            data.MagicPreferencesUnavailableReason = "Complete the pending magic review in FFVIII.";
        }

        static string Toggle(bool value) => value ? "On" : "Off";
        void Set(string key, string value)
        {
            data.Settings[key] = value;
            data.SupportedActions.Add("config:" + key);
        }
    }

    private NativeInputConfiguration? ReadExperienceInput(GameplaySaveRules rules)
    {
        GameplayTuning tuning = OriginGameplayResources?.GameplayPolicy.Apply(rules.Preferences.Tuning) ?? rules.Preferences.Tuning;
        return tuning.UseSavedExperienceSetting && rules.Input is { } input
            ? new(NativeInputConfiguration.OriginalInitHash, input.Options, input.ButtonMap)
            : null;
    }

    private bool IsGuestLimitOncePerTurnForced(GameplayPreferences preferences)
    {
        return OriginGameplayResources?.GameplayPolicy.ForcesLimitOncePerTurn ?? preferences.Tuning.ForceLimitOncePerTurn;
    }

    private bool ApplyGuestGameplaySetting(MenuAction action)
    {
        if (!GuestGameplaySettings.Contains(action.SubjectId))
        {
            return false;
        }
        if (ReadGuestGameplayDocument() is not { Progression: { } progression } document || Session?.CanUsePlayerMenu != true)
        {
            throw new InvalidOperationException("FFVIII guest rules can be changed between battles.");
        }
        GameplaySaveRules rules = progression.Rules;
        GameplayPreferences current = rules.PendingPreferences ?? rules.Preferences;
        if (action.SubjectId == "Limit once per turn" && IsGuestLimitOncePerTurnForced(current))
        {
            throw new InvalidOperationException("The active rules require one Limit roll per ATB cycle.");
        }
        if (NewGameSettings.IsLocked(action.SubjectId, current.Difficulty))
        {
            throw new InvalidOperationException("Hardcore gameplay rules must remain enabled.");
        }
        if (action.SubjectId == "Experience gains")
        {
            NativeInputConfiguration input = ReadExperienceInput(rules) ?? throw new InvalidOperationException("The selected campaign has no saved experience rule.");
            GameplaySaveInputOptions options = rules.Input! with { Options = input.WithExperienceDisabled(!ReadToggle(action)).Options };
            PublishGuestGameplayDocument(document with { Progression = progression with { Rules = rules with { Input = options } } });
            return true;
        }
        GameplayPreferences requested = action.SubjectId switch
        {
            "Difficulty" => current with { Difficulty = new UiPreferences { Difficulty = current.Difficulty }.WithSetting(action.SubjectId, action.Value).Difficulty },
            "Gunblade trigger" => current with { GunbladeMode = new UiPreferences().WithSetting(action.SubjectId, action.Value).GunbladeMode },
            "Limit once per turn" => current with { LimitOncePerTurn = ReadToggle(action) },
            "Invincibility once per battle" => current with { InvincibilityOncePerBattle = ReadToggle(action) },
            "Selphie card Slots" => current with { SelphieCardSlots = ReadToggle(action) },
            "Draw once per spell" => current with { DrawOncePerSpell = ReadToggle(action) },
            "Shared magic stock" => current with { SharedMagicStock = ReadToggle(action) },
            "Infinite magic" => current with { InfiniteMagic = ReadToggle(action) },
            "Card Mod once" => current with { CardModOnce = ReadToggle(action) },
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        NativeCharacterVitals installed = ReadInstalledGuestFieldVitals();
        if (mixedFieldVitals is not null)
        {
            installed = installed with { Definitions = mixedFieldVitals.ReadProjectedVitals().Definitions };
        }
        CrossoverSuspendedGuestState expectedOwner = suspendedGuests;
        long expectedRevision = expectedOwner.Revision;
        void Apply()
        {
            if (!ReferenceEquals(suspendedGuests, expectedOwner) || expectedOwner.Revision != expectedRevision)
            {
                ShowNotice("The suspended FFVIII state changed. Open the gameplay setting again.");
                return;
            }
            try
            {
                PublishGuestGameplayDocument(CrossoverGuestGameplayPreferences.Apply(document, installed, requested));
            }
            catch (IOException exception)
            {
                ShowNotice(exception.Message);
            }
        }
        if (CrossoverGuestGameplayPreferences.NeedsMagicPreview(document, requested) && document.Characters.Magic.SharedMagicStock != requested.NormalizeForDifficulty().SharedMagicStock)
        {
            MagicModePreview preview = CrossoverGuestGameplayPreferences.Preview(document, installed, requested);
            LiveMenuCatalog catalog = EnsureGuestMenuCatalog();
            playerMenu!.ShowMagicRulesReview(playerMenu.DescribeMagicMigration(preview, spell => catalog.MagicName(spell) ?? $"Magic {spell}"), Apply);
        }
        else
        {
            Apply();
        }
        return true;
    }

    private void PublishGuestGameplayDocument(GameplaySaveComponentDocument document)
    {
        CrossoverSuspendedGuestState.PreparedEdit edit = suspendedGuests.Prepare(suspendedGuests.Revision, document);
        OriginGameplayProfile? profile = PrepareOriginGameplayProfile(envelope, document);
        edit.Commit();
        ReplaceOriginGameplayProfile(profile);
    }

    private static bool ReadToggle(MenuAction action) => action.Value switch
    {
        "On" => true,
        "Off" => false,
        _ => throw new ArgumentException($"{action.SubjectId} requires On or Off.")
    };
}
