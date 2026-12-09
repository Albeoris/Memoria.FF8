using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameResourceHost
{
    internal void QueueFieldLocationAutosave(FieldLocationAutosave queue, PlayerSaveStore store, int count, GameplaySaveComponentDocument document, GameAssets.PreparedField? field = null)
    {
        string directory = gameDirectory;
        ImmutableArray<GuardianForceAbilityPatchLayer> guardianLayers = GuardianForceAbilityProfileCoordinator.ResolveLayers(GuardianForceMods, Mods.Catalog, null);
        FieldSceneMods scene = SceneMods;
        GameplayTuningPolicy policy = GameplayPolicy;
        DateTimeOffset capturedAt = DateTimeOffset.Now;
        DetachedGameResourceSnapshot captured = CaptureDetachedResources();
        try
        {
            queue.Enqueue(Write, captured);
        }
        catch
        {
            captured.Dispose();
            throw;
        }

        void Write(Func<Action, bool> tryPublish)
        {
            using DetachedGameResources selected = captured.Open();
            using GameAssets assets = new(directory, resources: selected.Resources, modelOverrides: selected.ModelOverrides);
            using IDisposable? fieldLease = field is null ? null : assets.PinField(document.Resume.FieldId, field, out _);
            store.SaveCapturedLocation(count, path => GameplaySaveSessionWriter.Write(path, document, directory, assets, selected.Resources, selected.ModelOverrides, () => policy, prepareCharacterDefinitions: initialized => GameplaySaveGuardianForceDefinitions.Select(initialized, guardianLayers), readSceneMods: () => scene, capturedAt: capturedAt), tryPublish);
        }
    }
}
