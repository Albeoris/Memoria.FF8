using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleDeathResources(NativeBattleEffectHeapAllocation Animation, NativeBattleEffectOwnedModelResource Model, ImmutableArray<byte> AuraActors, ImmutableArray<byte> DarkActors, NativeBattleEffectHeapAllocation FirstTim, NativeBattleEffectHeapAllocation SecondTim, NativeBattleStaticMeshResource Spark, ImmutableArray<byte> SparkTables, uint AppearanceSound, uint StrikeSound)
{
    public const uint RelocatedDarkMistCompanionStart = 0x27437C0;
    public const uint RelocatedDarkMistCompanionEnd = 0x2747658;

    public ushort Effect { get; init; } = 14;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasZeroFilledRelocatedDarkMistCompanion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleModuleResource? CasterResource { get; init; }
    [JsonIgnore]
    public NativeBattleDeathFamilyProfile Profile => NativeBattleDeathFamilyProfile.ForEffect(Effect);

    internal bool IsRelocatedDarkMistCompanionWord(uint address)
    {
        return Effect == 14 && HasZeroFilledRelocatedDarkMistCompanion && address >= RelocatedDarkMistCompanionStart && address <= RelocatedDarkMistCompanionEnd - sizeof(short);
    }
}
public sealed record NativeBattleDeathState([property: JsonRequired] NativeBattleEffectArena Module, [property: JsonRequired] NativeBattleNodeSource? AuraActors, [property: JsonRequired] NativeBattleNodeSource? DarkActors, [property: JsonRequired] bool PendingColdSources, [property: JsonRequired] ImmutableArray<NativeBattleEffectOwnedModelState> Models, [property: JsonRequired] int? Source, [property: JsonRequired] int? Cursor, [property: JsonRequired] int? Emitters, [property: JsonRequired] int? Geometry, [property: JsonRequired] ushort EmitterScan, [property: JsonRequired] ushort GeometryScan, [property: JsonRequired] ushort PassEmitters, [property: JsonRequired] ushort PassGeometry)
{
    public static NativeBattleDeathState FromColdProcess() => new(NativeBattleEffectArena.Clear().MarkUnknown(4, 4), null, null, true, [], null, 0, null, null, 0, 0, 0, 0);
}
public sealed partial record NativeBattleEffectMemory
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleDeathState? Death14
    {
        get => effectState.Death14;
        init => effectState = effectState with { Death14 = value };
    }
}
public sealed record NativeBattleDeathFrame(NativeBattleEffectMemory Memory, NativeBattleOriginalEffectState Effect, NativeCrtRandomState Random)
{
    public NativeBattleFileStaging? Staging { get; init; }
}
public abstract record NativeBattleDeathOperation;
public sealed record NativeBattleDeathPublishPose(NativeBattleEffectOwnedModelState Model) : NativeBattleDeathOperation;
public sealed record NativeBattleDeathObserveAnchor(NativeBattleBoneAnchorProducer Producer) : NativeBattleDeathOperation;
public sealed record NativeBattleDeathPackets(NativeBattleGfGeometryBatch Batch) : NativeBattleDeathOperation;
public sealed record NativeBattleDeathSound(uint Descriptor) : NativeBattleDeathOperation;
public sealed record NativeBattleDeathContact(BattleContactOccurrence Index) : NativeBattleDeathOperation;
public sealed record NativeBattleDeathBindCaster(BattleModelOwner Actor, uint SavedRow, uint Directory) : NativeBattleDeathOperation;
public sealed record NativeBattleDeathRingSequence(BattleModelOwner Actor, ushort Sequence) : NativeBattleDeathOperation;
public sealed record NativeBattleDeathStage(short Fade, bool ClearRgb) : NativeBattleDeathOperation;
public sealed record NativeBattleDeathTextureLoad(int Source, uint Completion) : NativeBattleDeathOperation;
public sealed record NativeBattleDeathModelStep(NativeBattleDeathFrame Frame, NativeBattleModulePoolTask Task);
public sealed record NativeBattleDeathInputs(NativeBattleActionPacketsState Packets, NativeBattleCameraProjection Projection, short CameraRoll, NativeBattleSummonColors Colors, uint DefaultColor, uint TransitionColor, Func<BattleModelOwner, NativeBattleGraphicsModel> ReadModel, Func<BattleModelOwner, NativeBattlePoseSource> ReadPoseSource, Func<NativeBattleDeathFrame, NativeBattleModulePoolTask, NativeBattleEffectOwnedModelState, NativeBattleDeathModelStep> DrawModel, Func<NativeBattleDeathFrame, NativeBattleDeathOperation, NativeBattleDeathFrame> Execute)
{
    public Func<NativeBattlePackedMatrix32>? ReadPackedCamera { get; init; }
    public Func<BattleModelOwner, NativeBattleEffectActorGeometry?>? ReadForeign { get; init; }
    public Func<BattleModelOwner, byte, NativeBattleVector?>? ReadForeignBone { get; init; }
    public Func<NativeBattleDeathFrame, BattleModelOwner, byte, NativeBattleDeathFrame>? ObserveForeignBone { get; init; }
}
