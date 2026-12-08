using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Adjusts a loaded enemy's shared experience basis on defeat when the battle status applies.</summary>
public sealed record NativeSharedExperienceRule([property: JsonRequired] uint BattleStatus, [property: JsonRequired] int Multiplier)
{
    public void Validate()
    {
        if (!BitOperations.IsPow2(BattleStatus) || Multiplier is < 2 or > 16)
        {
            throw new InvalidDataException("A shared experience rule requires one battle status bit and a multiplier from 2 through 16.");
        }
    }

    internal ushort Apply(ushort basis) => unchecked((ushort)(basis * Multiplier));
}

public sealed record NativeSharedExperienceBasis([property: JsonRequired] int ResourceId, [property: JsonRequired] int ModelId, [property: JsonRequired] ushort Value);

public sealed partial class BattleSession
{
    private Func<BattleModelOwner, int, (int ResourceId, ushort Basis)>? readHostedEnemyExperience;

    private NativeSharedExperienceBasis? ObserveSharedExperienceBasis(BattleCombatant target, byte? nativeCommand)
    {
        if (definition.Tuning.SharedExperienceOnDefeat is not { } rule || nativeCommand is 7 or 29)
        {
            return null;
        }
        bool applies = (NativeBattleStatusBits(target) & rule.BattleStatus) != 0;
        if (!applies && !HasAdjustedSharedExperience(target.ModelId))
        {
            return null;
        }

        var (resourceId, original) = ReadSharedExperienceOwner(target);
        NativeSharedExperienceBasis? previous = FindSharedExperienceBasis(resourceId);
        ushort basis = previous?.Value ?? original;
        if (!applies || basis == 0)
        {
            return previous;
        }
        return new(resourceId, target.ModelId, rule.Apply(basis));
    }

    private ushort? RemainingSharedExperienceBasis(BattleCombatant target)
    {
        if (definition.Tuning.SharedExperienceOnDefeat is null || !HasAdjustedSharedExperience(target.ModelId))
        {
            return null;
        }
        var (resourceId, _) = ReadSharedExperienceOwner(target);
        return FindSharedExperienceBasis(resourceId)?.Value;
    }

    private NativeSharedExperienceBasis? FindSharedExperienceBasis(int resourceId)
    {
        // The current resource ID follows the shared model bank through heap movement.
        // Defeat receipts preserve the earlier basis after a later alias changes the same bank.
        return enemyDefeats.FindLast(defeat => defeat.SharedExperience?.ResourceId == resourceId)?.SharedExperience;
    }

    private bool HasAdjustedSharedExperience(int modelId) => enemyDefeats.Exists(defeat => defeat.SharedExperience?.ModelId == modelId);

    private (int ResourceId, ushort Basis) ReadSharedExperienceOwner(BattleCombatant target)
    {
        BattleModelOwner owner = CreatePresentationModelOwner(target);
        var (resourceId, basis) = readHostedEnemyExperience is { } read
            ? read(owner, target.ModelId)
            : (Presentation ?? throw new NotSupportedException("Shared enemy experience requires the installed enemy resource owner.")).ReadEnemySharedExperience(owner, target.ModelId);
        if (target.SourceDefinition.Rewards?.SharedExperience != basis)
        {
            throw new InvalidDataException("The selected enemy information does not match the admitted reward definition.");
        }
        return (resourceId, ReadEnemyVariantRewards(target)?.Experience(basis) ?? basis);
    }
}

public sealed partial class BattlePresentationProcess
{
    internal (int ResourceId, ushort Basis) ReadEnemySharedExperience(BattleModelOwner owner, int modelId)
    {
        NativeBattleModelCpuResourceRow row = RequireNativeEnemyInformationRow(owner, modelId);
        NativeBattleModelCpuReference information = row.Require(28);
        const int offset = 0x102;
        if (information.Bank != 3 || information.EnemyResourceId is not int id || !row.Lengths.TryGetValue(28, out int extent) || extent < offset + sizeof(ushort))
        {
            throw new InvalidDataException("Shared enemy experience requires its loaded information resource and original experience word.");
        }
        NativeBattleModelResourceView view = NativeBattleModelResourceView.Open(NativeModelCpuResources!, NativeFileStaging ?? throw new InvalidDataException("Enemy information requires its retained resource bank."), information, extent);
        return (id, BinaryPrimitives.ReadUInt16LittleEndian(view.Read(offset, sizeof(ushort))));
    }
}
