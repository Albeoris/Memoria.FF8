using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameResourceHost
{
    internal string? PendingResourceRebind { get; private set; }

    private ModPreparationResult RequireResourceRebind(ModCatalogSnapshot catalog, IEnumerable<ModDiagnostic> diagnostics)
    {
        MarkResourceRebind(catalog);
        return new(false, Diagnostics: diagnostics.ToArray());
    }

    private void MarkResourceRebind(ModCatalogSnapshot catalog)
    {
        PendingResourceRebind = string.Join('|', catalog.Packages.Select(package => (package.Id, package.ResourceRoot, package.Priority, package.RequestedEnabled, package.Status)))
            + string.Join('|', catalog.Files.Select(file => (file.PackageId, file.RelativePath, file.AbsolutePath, file.ContentStamp)));
    }

    internal GameResourceHost OpenResourceRebindCandidate(BattleDifficulty difficulty)
    {
        return new(gameDirectory, CancellationToken.None, applicationBaseDirectory, watchModFiles, configuredModsDirectory, resourceLanguage, modelSourceDirectory, configuredModLocations, deferStartupPreparation: true, startupDifficulty: difficulty, compatibilityCatalogDirectory: compatibilityCatalogDirectory, fieldScriptContentLanguage: fieldScriptContentLanguage);
    }

    internal GameState RestoreResourceRebindState(GameplaySaveComponentDocument document, GameState previous)
    {
        return GameplaySaveSessionLoader.Restore(document, gameDirectory, resources: Resources, modelOverrides: this, readGameplayPolicy: () => GameplayPolicy,
            prepareCharacterDefinitions: initialized => GameplaySaveGuardianForceDefinitions.Select(initialized, this), executionEnvironment: previous.NativeBattleMemory?.EffectMemory,
            musicProcessHistory: previous.GlobalSoundProcess?.MusicPlayback, readSceneMods: () => SceneMods);
    }
}
