using System.Collections.Immutable;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameResourceHost
{
    internal const string GameplayDifficultyProfilePending = "The difficulty's mod profile is not ready. Wait for mod updates or resolve the problems shown in Mods.";

    internal GameResourceHost OpenIndependentGameplayProfile(BattleDifficulty difficulty)
    {
        return OpenIndependentGameplayProfile(difficulty, watchModFiles);
    }

    internal GameResourceHost OpenIndependentGameplayProfile(BattleDifficulty difficulty, bool watch)
    {
        return new(gameDirectory, applicationBaseDirectory, watch, configuredModsDirectory, resourceLanguage, modelSourceDirectory, configuredModLocations, startupDifficulty: difficulty, waitForStartupCapture: false, compatibilityCatalogDirectory: compatibilityCatalogDirectory, fieldScriptContentLanguage: fieldScriptContentLanguage);
    }

    public ImmutableArray<StatusStatModifier> ReadStatusStatModifiers(BattleDifficulty difficulty)
    {
        if (!HasGameplayDifficulty(difficulty))
        {
            throw DifficultyPreparationException(difficulty);
        }
        return GameplayPolicy.StatusStatModifiers;
    }

    internal void RequestGameplayDifficulty(BattleDifficulty difficulty)
    {
        Mods.SetHardcoreMode(difficulty == BattleDifficulty.Hardcore);
    }

    internal bool TryPrepareGameplayDifficulty(BattleDifficulty difficulty)
    {
        RequestGameplayDifficulty(difficulty);
        if (!HasGameplayDifficulty(difficulty))
        {
            // External publication locks and explicit imports need their own owner to advance.
            CompletePreparation(CancellationToken.None, waitForDiscovery: false);
        }
        return HasGameplayDifficulty(difficulty);
    }

    internal void PrepareStartupGameplayDifficulty(BattleDifficulty difficulty)
    {
        RequestGameplayDifficulty(difficulty);
        if (HasGameplayDifficulty(difficulty))
        {
            return;
        }
        CompleteStartupPreparation(CancellationToken.None);
        if (!HasGameplayDifficulty(difficulty))
        {
            throw DifficultyPreparationException(difficulty);
        }
    }

    internal bool HasGameplayDifficulty(BattleDifficulty difficulty)
    {
        ModCatalogSnapshot catalog = Mods.Catalog;
        return catalog.Generation != 0 && catalog.Hardcore == (difficulty == BattleDifficulty.Hardcore);
    }

    internal bool HasStableGameplayDifficulty(BattleDifficulty difficulty)
    {
        return HasGameplayDifficulty(difficulty) && Mods.HardcoreModeRequested == (difficulty == BattleDifficulty.Hardcore);
    }

    internal InvalidOperationException DifficultyPreparationException(BattleDifficulty difficulty)
    {
        ModServiceView view = Mods.View;
        if (view.Outcome == ModUpdateOutcome.Updating)
        {
            return new(GameplayDifficultyProfilePending);
        }
        string diagnostics = string.Join(" ", view.Diagnostics.TakeLast(3).Select(diagnostic => diagnostic.Message));
        return new($"Could not prepare the {difficulty} mod profile ({view.Outcome}). {diagnostics}".TrimEnd());
    }
}
