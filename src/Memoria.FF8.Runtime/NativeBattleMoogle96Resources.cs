using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleMoogle96VibrationResource(uint Address, NativeVibrationBank Bank);
public sealed record NativeBattleSummonRecoveryTiming([property: JsonRequired] ushort HoldTicks, [property: JsonRequired] byte MusicRecoveryStep, [property: JsonRequired] byte CameraSegment, [property: JsonRequired] ushort CameraSpeedLimit, [property: JsonRequired] ushort StageRecoveryStep, [property: JsonRequired] ushort EnemyRecoveryStep);

public sealed record NativeBattleMoogle96Resources(NativeBattleEffectOwnedModelResource Model, uint DefaultColor44, NativeBattleMoogleCameraResources Camera, NativeBattleMoogle96VibrationResource Vibration, NativeBattleEffectHeapAllocation IoScript, NativeBattleEffectHeapAllocation NodesA, NativeBattleEffectHeapAllocation NodesB, NativeBattleGfAnimationSource ProgramSource, ImmutableArray<NativeBattleEffectHeapAllocation> TextureSequences, ImmutableArray<NativeBattleEffectFileAsset> Files, uint SoundAppearance, uint SoundLater)
{
    public NativeBattleSummonRecoveryTiming? RecoveryTiming { get; init; }
}
