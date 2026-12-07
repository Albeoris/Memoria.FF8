using System.Security.Cryptography;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static partial class PlayerStateLoader
{
    private static bool RequiresLegacyGameplayProjection(GameState state)
    {
        // A live rail snapshot already owns its interpreter and rail phase. Gameplay saves cannot reproduce that phase.
        return state.Battle is null && state.PendingBattleEncounter is null && (state.Scene == SceneKind.Field && state.EventState is not null ||
            state.Scene == SceneKind.WorldMap && state.World is { NativeScriptedRuntime: null, NativeTrainRuntime: null } world && world.NativeFootRuntime?.StationTrains is null);
    }

    private static GameState ProjectLegacyPlayerState(GameState saved, string directory, GameAssets? sharedAssets = null, ResourceService? resources = null, IModelOverrideSource? modelOverrides = null, Func<GameplayTuningPolicy>? readGameplayPolicy = null, Func<NativeCharacterVitals, NativeCharacterVitals>? prepareCharacterDefinitions = null)
    {
        // An exact world snapshot can retain a transfer or a renderer waiting for its first
        // world callback. Semantic capture cannot represent either boundary without advancing it.
        if (!RequiresLegacyGameplayProjection(saved) || saved.World is { } world &&
            (world.ChocoboDismount is not null || world.NativeFootRuntime?.Rule == NativeFootWorldRuntimeState.ChocoboDismountRule || saved.WorldEventState is not null && WorldPresentationReadiness.IsDeferred(world)))
        {
            return saved;
        }
        if (sharedAssets is null && resources is null && modelOverrides is null && readGameplayPolicy is null && prepareCharacterDefinitions is null)
        {
            using GameResourceHost selected = GameResourceHost.OpenForPlayerLoad(new() { GameDirectory = directory }, saved.GameplayPreferences.Difficulty);
            return ProjectLegacyPlayerState(saved, directory, resources: selected.Resources, modelOverrides: selected, readGameplayPolicy: () => selected.GameplayPolicy, prepareCharacterDefinitions: initialized => GameplaySaveGuardianForceDefinitions.Select(initialized, selected));
        }
        using GameAssets? ownedAssets = sharedAssets is null ? new GameAssets(directory, resources: resources, modelOverrides: modelOverrides) : null;
        GameAssets assets = sharedAssets ?? ownedAssets!;
        if (saved.CharacterVitals is { } sourceVitals)
        {
            NativeGuardianForceAbilityResource? selectedIdentity = NativeGuardianForceAbilityResource.Read(assets.Resources);
            if (selectedIdentity is not null || !sourceVitals.MenuDefinitions.RemovedAbilities.IsDefault)
            {
                string selectedKernel = selectedIdentity?.KernelSha256 ?? Convert.ToHexString(SHA256.HashData(assets.ReadResource(new ResourceKey("main/kernel.bin"))));
                if (!sourceVitals.KernelSha256.Equals(selectedKernel, StringComparison.OrdinalIgnoreCase))
                {
                    throw new NotSupportedException("This execution snapshot uses a different GF ability profile. Open it with its original profile and write a gameplay save at a supported field or world boundary before switching.");
                }
            }
        }
        System.Text.Json.JsonElement? checkpoint = saved.Scene == SceneKind.WorldMap ? saved.DepartingFieldState ?? saved.EventState : saved.EventState;
        if (checkpoint is { } field && field.TryGetProperty("Scene", out var scene) && scene.TryGetProperty("NativeFieldInitialization", out var initialization) && initialization.ValueKind == System.Text.Json.JsonValueKind.Object && initialization.TryGetProperty("ExecutableHash", out var image) && image.GetString() == assets.NativeRuntimeProfile?.ExecutableHash)
        {
            return saved;
        }
        if (modelOverrides is GameResourceHost host)
        {
            host.PrepareStartupGameplayDifficulty(saved.GameplayPreferences.Difficulty);
            readGameplayPolicy ??= () => host.GameplayPolicy;
        }
        GameSession source = new(saved);
        using GameWorld projection = new(source, directory, resources: resources, sharedAssets: assets, modelOverrides: modelOverrides, readGameplayPolicy: readGameplayPolicy, legacyGameplayProjection: true);
        projection.EnsureField();
        GameplaySaveComponentDocument document = projection.CaptureLegacyGameplayDocument();
        return GameplaySaveSessionLoader.Restore(document, directory, assets, resources, modelOverrides, readGameplayPolicy, prepareCharacterDefinitions);
    }
}
