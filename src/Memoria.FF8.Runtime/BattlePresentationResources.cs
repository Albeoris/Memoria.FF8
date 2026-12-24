using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Installed graphics, audio and text resources required by the battle presentation process.</summary>
public sealed class BattlePresentationResources
{
    private readonly ImmutableHashSet<byte> nativeWeaponCommandVariants;
    private readonly NativeBattleCommandVariant? repeatedWeaponAttack;
    private readonly ImmutableArray<BattleNativeRenzokukenResource> selectedTriggerSequences;

    public BattlePresentationResources(BattleDefinition source, NativeBattleGraphicsDefinition? graphics, Func<NativeBattleEffectBinding, NativeBattleCinematicModelOperands>? readCinematicModelOperands = null, NativeBattleColdPresentationTemplate? coldTemplate = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        nativeWeaponCommandVariants = source.NativeCommandVariants?.Where(rule => rule.Kind == NativeBattleCommandVariantKind.WeaponAttack).Select(rule => rule.Command).ToImmutableHashSet() ?? [];
        repeatedWeaponAttack = source.NativeCommandVariants?.SingleOrDefault(rule => rule.Kind == NativeBattleCommandVariantKind.RepeatedWeaponAttack);
        ReadCinematicModelOperands = readCinematicModelOperands;
        SourceGrouping = new(source);
        GuardianFormResources = source.GuardianFormResources;
        GuardianCinematics = source.ActionDefinitions.Where(action => action.Ability == BattleAbility.GuardianForce && action.NativeAction is not null)
            .ToImmutableDictionary(action => action.Id, action => action.NativeAction!.MagicId);
        NativeDefensiveResources = source.NativeDefensiveResources;
        NativeActionCameraRules = source.NativeActionCameraRules;
        GuardianBoost = source.ActionDefinitions.Where(action => action.Ability == BattleAbility.GuardianForce &&
                action.Id is >= 0 and < 16 && action.NativeGuardianBoostAvailable.HasValue &&
                action.NativeAction is { KernelSection: 2, RawRecord.Length: 132 } native && native.KernelIndex == action.Id)
            .ToImmutableDictionary(action => checked((ushort)(action.Id + 64)), action => (action.NativeAction!.RawRecord[128], action.NativeAction.RawRecord[129], action.NativeGuardianBoostAvailable!.Value));
        GuardianBoostProfile = source.GuardianBoostProfile;
        EncounterId = source.EncounterId;
        StageId = source.StageId;
        UnrestrictedScanRotation = source.Tuning.UnrestrictedScanRotation;
        RevealScanAffinities = source.Tuning.RevealScanAffinities;
        ScanHiddenHpModel = source.Tuning.ScanHiddenHpModel;
        UseExpandedEnemyTypes = source.Tuning.UseExpandedEnemyTypes;
        DevourTeaching = source.DevourRules?.Teaching;
        EncounterElevation = source.EncounterMod?.Camera?.ElevationDegrees;
        GuardianFormsEnabled = source.GuardianFormsEnabled;
        NativeGraphics = graphics;
        NativeModuleResources = source.NativeModuleResources;
        NativeEffectMeshes = source.NativeEffectMeshes;
        NativeEffectCatalog = source.NativeEffectCatalog;
        NativeCommonEffectTexture = source.NativeCommonEffectTexture;
        NativeEntryWaveFile = source.NativeEntryWaveFile;
        NativeVictoryFile = source.NativeVictoryFile;
        NativeStageCameraBank = source.NativeStageCameraBank;
        NativeStageSource = source.NativeStageSource;
        NativeStageCameraSelectors = source.NativeStageCameraSelectors;
        NativeStageCameraControl = source.NativeStageCameraControl;
        NativeInputButtonMap = source.NativeInputButtonMap;
        NativeRenzokukenResources = source.NativeRenzokukenResources;
        if (graphics?.Rules.GunbladeTriggers is { } profile && !NativeRenzokukenResources.IsDefaultOrEmpty)
        {
            selectedTriggerSequences = NativeRenzokukenResources.Select(profile.BindContactFrames).ToImmutableArray();
        }
        NativeGlobalMessages = source.NativeGlobalMessages.ToImmutableArray();
        NativeScanNames = source.NativeScanNames.ToImmutableDictionary(pair => pair.Key, pair => (byte[])pair.Value.Clone());
        NativeScanActorNames = source.NativeScanActorNames.ToImmutableDictionary(pair => pair.Key, pair => (byte[])pair.Value.Clone(), StringComparer.Ordinal);
        NativeMessageSpeed = source.NativeMessageSpeed;
        NativeSavedOptions = source.NativeSavedOptions;
        TriggerOptions = source.LimitProgress?.Options978;
        if (coldTemplate is not null && source.NativeRetainedMemory is not null)
        {
            throw new ArgumentException("Battle presentation requires either a cold template or its own retained state.", nameof(coldTemplate));
        }
        InitialState = coldTemplate?.Retained ?? (source.NativeRetainedMemory is { } memory ? NativeBattleStorageSnapshots.Capture(memory) : null);
        InitialVibration = source.NativeVibrationProcess;
        InitialSound = source.NativeGlobalSoundProcess;
        InitialMusic = source.NativeMusicProcess;
        InitialGlobalRandom = source.NativeGlobalRandom;
        InitialCrtRandom = source.NativeCrtRandom;
        InitialUiRandom = source.NativeBattleUiRandom;
    }

    internal bool IsNativeWeaponCommand(byte command) => command is 1 or 12 or 28 || nativeWeaponCommandVariants.Contains(command);

    internal bool IsRepeatedWeaponAttackHeader(NativeBattleActionHeaderSlot header)
    {
        return repeatedWeaponAttack is { } rule && rule.Command == header.Command && rule.ActionId == header.Action && rule.Sequence == header.Sequence;
    }

    internal NativeBattleEffectMemory CreateInitialEffectMemory()
    {
        NativeBattleEffectMemory memory = NativeBattleStorageSnapshots.Fork(InitialState?.EffectMemory ?? NativeBattleEffectMemory.FromColdProcess()).ReleaseReturnedTask();
        return BindCommonPacketLayout(memory);
    }

    internal NativeBattleEffectMemory BindCommonPacketLayout(NativeBattleEffectMemory memory)
    {
        bool remastered = NativeGraphics?.Rules.ExecutableSha256 == NativeFieldRuntimeProfile.RemasteredEnImageHash;
        return memory.PrimitiveProcess is { } process && process.UsesRemasteredCommonLayout != remastered
            ? memory with { PrimitiveProcess = process with { UsesRemasteredCommonLayout = remastered } }
            : memory;
    }

    internal NativeBattleGraphicsDefinition RequirePrimitiveExecution()
    {
        NativeBattleGraphicsDefinition graphics = NativeGraphics ?? throw new InvalidDataException("Battle presentation requires its installed graphics definition.");
        NativeBattlePrimitiveTables ordering = graphics.PrimitiveTables ?? throw new InvalidDataException("Battle presentation requires its native primitive dispatch tables.");
        NativeSoftwarePrimitiveTable software = graphics.SoftwarePrimitiveTable ?? throw new InvalidDataException("Battle presentation requires its native software primitive dispatch table.");
        if (graphics.PrimitiveCapabilities?.HardwareEnabled is null)
        {
            throw new InvalidDataException("Battle presentation requires its explicitly selected hardware execution capability.");
        }
        ordering.Validate();
        if (software.Handlers.IsDefault || software.Handlers.Length != 256)
        {
            throw new InvalidDataException("Battle presentation requires its 256-entry native software primitive dispatch table.");
        }
        // Prepare immutable handler tables before the first interactive graphics callback.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(NativeBattleCinematicDispatch).TypeHandle);
        return graphics;
    }

    public Func<ushort, NativeBattleShatterProgram?>? ReadEntityShatterProgram { get; init; }
    public Func<int, IReadOnlyList<BattleVisualTriangle>?>? ReadVisualStage { get; init; }
    public VibrationProfileCatalog VibrationProfiles { get; init; } = VibrationProfileCatalog.BuiltIn;

    internal BattleSourceGrouping SourceGrouping { get; }
    internal Func<NativeBattleEffectBinding, NativeBattleCinematicModelOperands>? ReadCinematicModelOperands { get; }
    internal ImmutableArray<BattleGuardianFormResources> GuardianFormResources { get; }
    internal ImmutableDictionary<int, ushort> GuardianCinematics { get; }
    internal ImmutableArray<NativeBattleDefensiveResource> NativeDefensiveResources { get; }
    internal NativeBattleActionCameraRules? NativeActionCameraRules { get; }
    internal ImmutableDictionary<ushort, (byte First, byte Second, bool Enabled)> GuardianBoost { get; }
    internal NativeGuardianBoostProfile? GuardianBoostProfile { get; }
    internal int? EncounterId { get; }
    internal double? EncounterElevation { get; }
    internal bool GuardianFormsEnabled { get; }
    internal bool UnrestrictedScanRotation { get; }
    internal bool RevealScanAffinities { get; }
    internal byte? ScanHiddenHpModel { get; }
    internal bool UseExpandedEnemyTypes { get; }
    internal NativeDevourTeaching? DevourTeaching { get; }
    internal int? StageId { get; }
    internal NativeBattleGraphicsDefinition? NativeGraphics { get; }
    internal ImmutableArray<NativeBattleModuleResource> NativeModuleResources { get; }
    internal ImmutableArray<NativeBattleStaticMeshResource> NativeEffectMeshes { get; }
    internal ImmutableArray<NativeBattleEffectBinding> NativeEffectCatalog { get; }
    internal NativeBattleEffectInitializerAsset? NativeCommonEffectTexture { get; }
    internal NativeBattleArchiveFile? NativeEntryWaveFile { get; }
    internal NativeBattleArchiveFile? NativeVictoryFile { get; }
    internal NativeBattleCameraBank? NativeStageCameraBank { get; }
    internal NativeBattleStageSource? NativeStageSource { get; }
    internal ImmutableArray<byte> NativeStageCameraSelectors { get; }
    internal ImmutableArray<byte> NativeStageCameraControl { get; }
    internal ImmutableArray<byte> NativeInputButtonMap { get; }
    internal ImmutableArray<BattleNativeRenzokukenResource> NativeRenzokukenResources { get; }
    internal BattleNativeRenzokukenResource ReadTriggerSequence(byte? modelId, ushort magicId)
    {
        var sequences = !selectedTriggerSequences.IsDefault && NativeGraphics?.Rules.GunbladeTriggers?.ModelId == modelId ? selectedTriggerSequences : NativeRenzokukenResources;
        return sequences.Single(resource => resource.MagicId == magicId);
    }
    internal ImmutableArray<string?> NativeGlobalMessages { get; }
    internal ImmutableDictionary<byte, byte[]> NativeScanNames { get; }
    internal ImmutableDictionary<string, byte[]> NativeScanActorNames { get; }
    internal byte? NativeMessageSpeed { get; }
    internal uint? NativeSavedOptions { get; }
    internal ushort? TriggerOptions { get; }
    internal NativeBattleRetainedMemory? InitialState { get; }
    internal NativeVibrationProcessState? InitialVibration { get; }
    internal NativeGlobalSoundProcess? InitialSound { get; }
    internal NativeBattleMusicProcessState? InitialMusic { get; }
    internal NativeGlobalRandomState? InitialGlobalRandom { get; }
    internal NativeCrtRandomState? InitialCrtRandom { get; }
    internal NativeBattleUiRandomState? InitialUiRandom { get; }
}
