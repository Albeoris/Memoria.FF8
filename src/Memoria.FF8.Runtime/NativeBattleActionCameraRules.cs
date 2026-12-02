using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>505F00/5060E0's original five frequency rows atB8B810/B8B824.</summary>
public sealed record NativeBattleEnemyCameraGate(byte Model, byte? Command, byte? StatusAttack, bool? HasStatusAttack, byte? MagicPromptPointerLow);

public sealed record NativeBattleActionCameraRules(string ExecutableSha256, ImmutableArray<ushort> Increment, ImmutableArray<ushort> RandomRange, ImmutableArray<ushort> EnemyThreshold)
{
    public bool ResetCasterYaw { get; init; }
    public ImmutableArray<NativeBattleEnemyCameraGate> EnemyPanning { get; init; } = [];

    public bool KeepCastingCamera(bool selected, byte model, NativeBattleActionPresentationData? action)
    {
        return selected && (action is null || !EnemyPanning.Any(gate => gate.Model == model && (gate.Command is null || gate.Command == action.Command) &&
            (gate.StatusAttack is null || gate.StatusAttack == action.StatusAttack) && (gate.HasStatusAttack is null || gate.HasStatusAttack == (action.StatusAttack != 0)) &&
            (gate.MagicPromptPointerLow is null || gate.MagicPromptPointerLow == action.MagicPromptPointerLow)));
    }

    public void Validate()
    {
        if ((ExecutableSha256 != NativeFieldRuntimeProfile.FF8EnExecutableHash && ExecutableSha256 != NativeFieldRuntimeProfile.RemasteredEnImageHash) || Increment.IsDefault || Increment.Length != 5 || RandomRange.IsDefault || RandomRange.Length != 5 || EnemyThreshold.IsDefault || EnemyThreshold.Length != 5)
        {
            throw new InvalidDataException("Native action camera rules require the authenticated five original frequency rows.");
        }
    }

    public static byte Frequency(uint savedOptions)
    {
        byte index = unchecked((byte)(4 - (byte)(savedOptions >> 16)));
        if (index >= 5)
        {
            throw new NotSupportedException("Native camera frequency is outside its original five settings rows.");
        }
        return index;
    }
}
