using System.Collections.Immutable;
using Memoria.Battle;
using Memoria.Battle.Profiles;

namespace Memoria.FF8.Runtime;

public sealed partial record NativeCharacterVitals
{
    public static bool IsFieldResurrectionMagic(int attackType) => attackType is 5 or 6;

    public MagicCastQuote QuoteFieldMagic(int sourceRow, int magicId, BattleNativePlayerStatRules? sourceRules = null)
    {
        MagicCastQuote quote = MagicCastingService.Quote(this, sourceRow, magicId, MagicCastContext.Field);
        if (!quote.Allowed || !Definitions.RequireFieldMagicForSpell)
        {
            return quote;
        }
        BattleNativePlayerStatRules rules = sourceRules ?? throw new InvalidOperationException("The selected field spell rules require current caster statistics.");
        int magic = rules.Project(GetMagicInventory(sourceRow), Records[sourceRow].Growth).Magic;
        if (magic < rules.MagicRecords[magicId][12])
        {
            return quote with { Available = 0, Allowed = false, Reason = "The caster's Magic is below this spell's requirement." };
        }
        return quote;
    }

    /// <summary>Native4F02F0 case22 and4F66B0/4F6770: successful field effects consume one saved stock, without battle RNG.</summary>
    public NativeCharacterVitals CastFieldMagic(int sourceRow, int magicId, int targetRow, BattleNativePlayerStatRules sourceRules, out bool used, IFieldRecoveryTargets? otherTargets = null)
    {
        RequireFieldMagicRow(targetRow);
        NativeCharacterVital target = Records[targetRow];
        FieldRecoveryVitals? alternate = otherTargets?.Read(targetRow);
        if (alternate is null && target.HitPoints.Minimum != target.HitPoints.Maximum)
        {
            throw new NotSupportedException("Field magic requires an exact saved target HP WORD.");
        }
        FieldRecoveryVitals state = alternate ?? new(target.HitPoints.Minimum, GetMagicMaximumHitPoints(targetRow), target.Status);
        return CastRecovery(sourceRow, magicId, sourceRules, state, Stage, out used);

        bool Stage(NativeCharacterVital[] records, int hp, int status)
        {
            if (alternate.HasValue)
            {
                return otherTargets!.Stage(targetRow, checked((ushort)hp), checked((ushort)status));
            }
            records[targetRow] = target with { HitPoints = new((ushort)hp, (ushort)hp), Status = (ushort)status };
            return true;
        }
    }

    public static bool CanRecoverWithMagic(int magicId, BattleNativePlayerStatRules sourceRules, RecoveryTarget target)
    {
        ImmutableArray<byte> spell = sourceRules.MagicRecords[magicId];
        return IsFieldResurrectionMagic(spell[7]) ? target.CanRevive : target.MissingHp || (FieldRecoveryVitals.From(target).Status & spell[20] & 0x7E) != 0;
    }

    public NativeCharacterVitals CastRecovery(int sourceRow, int magicId, BattleNativePlayerStatRules sourceRules, FieldRecovery transfer)
    {
        FieldRecoveryVitals state = FieldRecoveryVitals.From(transfer.Target);
        return CastRecovery(sourceRow, magicId, sourceRules, state, (_, hp, status) => state.Stage(transfer, hp, status), out _);
    }

    public NativeCharacterVitals ReceiveRecovery(int row, FieldRecovery transfer)
    {
        RequireFieldMagicRow(row);
        NativeCharacterVital character = Records[row];
        if (transfer.Result is not { } result || character.HitPoints.Minimum != character.HitPoints.Maximum || transfer.Target.Hp != character.HitPoints.Minimum)
        {
            throw new InvalidOperationException("Field recovery requires the exact current target HP value.");
        }
        ushort hp = checked((ushort)result.Hp);
        int status = hp != character.HitPoints.Minimum ? FieldMagicStatus(hp, result.MaxHp, character.Status) : character.Status;
        status &= ~(int)(Ff8BattleProfile.Conditions.Write(transfer.Cleared) & 0x7E);
        NativeCharacterVital[] records = Records.ToArray();
        records[row] = character with { HitPoints = new(hp, hp), Status = checked((ushort)status) };
        return this with { Records = records };
    }

    private NativeCharacterVitals CastRecovery(int sourceRow, int magicId, BattleNativePlayerStatRules sourceRules, FieldRecoveryVitals target, Func<NativeCharacterVital[], int, int, bool> stage, out bool used)
    {
        Validate();
        RequireFieldMagicRow(sourceRow);
        sourceRules.Validate();
        ArgumentOutOfRangeException.ThrowIfLessThan(magicId, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(magicId, Math.Min(Definitions.MagicHitPoints.Length, NativeMagicStock.MaximumSpellId + 1));
        NativeCharacterVital source = Records[sourceRow];
        if (sourceRules.CharacterId != source.CharacterId || sourceRules.Level != CharacterLevel(source) || sourceRules.Abilities != source.Junction.Abilities || !sourceRules.MagicJunctions.AsSpan().SequenceEqual(source.Junction.MagicJunctions))
        {
            throw new InvalidDataException("Field magic requires the current caster's native statistic rules.");
        }
        MagicCastQuote quote = QuoteFieldMagic(sourceRow, magicId, sourceRules);
        used = false;
        if (!quote.Allowed)
        {
            return this;
        }
        ImmutableArray<byte> spell = sourceRules.MagicRecords[magicId];
        int type = spell[7];
        int power = spell[8];
        int cure = spell[20];
        int before = target.Hp;
        int maximum = target.Maximum;
        int hp = before;
        int status = target.Status;
        switch (type)
        {
            case 3:
                BattleNativePlayerStatistics stats = sourceRules.Project(GetMagicInventory(sourceRow), source.Growth);
                int amount = Definitions.HealingStat?.CureBase(stats.Magic, stats.Spirit, power) ?? ((stats.Magic + power) / 2) * power;
                if ((status & 1) != 0 || (status & 0x40) != 0 && (cure & 0x40) == 0)
                {
                    amount = 0;
                }
                hp = Math.Clamp(hp + amount, 0, maximum);
                status = FieldMagicStatus(hp, maximum, status) & ~cure;
                break;
            case 5:
            case 6:
                if ((status & 1) == 0)
                {
                    return this;
                }
                hp = type == 5 ? maximum / Definitions.FieldMagicRevivalDivisor : maximum;
                if (type == 5 && Definitions.Revival?.Magic == true)
                {
                    hp = RevivalParameters.Restore(maximum, spell[15], Definitions.FieldMagicRevivalDivisor);
                }
                status = FieldMagicStatus(hp, maximum, status);
                break;
            default:
                throw new NotSupportedException($"Native attack type {type} is not usable by the field Magic menu.");
        }
        if (hp == before && status == target.Status)
        {
            return this;
        }
        NativeCharacterVital[] records = Records.ToArray();
        if (!stage(records, hp, status))
        {
            return this;
        }
        string actionId = Guid.NewGuid().ToString("N");
        NativeCharacterVitals reserved = MagicCastingService.Reserve(this, sourceRow, magicId, MagicCastContext.Field, actionId);
        NativeCharacterVitals result = reserved with { Records = records };
        result = MagicCastingService.Commit(result, actionId);
        used = true;
        return result.RebuildMagicMenuRow(sourceRow);
    }

    /// <summary>Transfers use the logical inventory transaction and carry persistent field history.</summary>
    public NativeCharacterVitals TransferMagic(int sourceRow, int magicId, int targetRow, int requested, out int moved)
    {
        Validate();
        RequireFieldMagicRow(sourceRow);
        RequireFieldMagicRow(targetRow);
        ArgumentOutOfRangeException.ThrowIfLessThan(magicId, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(magicId, Math.Min(Definitions.MagicHitPoints.Length, NativeMagicStock.MaximumSpellId + 1));
        ArgumentOutOfRangeException.ThrowIfNegative(requested);
        if (!MagicSystem.SharedMagicStock && (sourceRow == targetRow || requested == 0))
        {
            moved = 0;
            return this;
        }
        NativeCharacterVitals result = TransferMagicStock(sourceRow, targetRow, magicId, requested, out MagicStockMutation mutation);
        moved = mutation.Accepted;
        return moved == 0 ? this : result.RebuildMenuRow(sourceRow).RebuildMenuRow(targetRow);
    }

    private void RequireFieldMagicRow(int row)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)row, (uint)Records.Length);
    }

    private static int FieldMagicStatus(int hp, int maximum, int status)
    {
        status &= 0xFCFE;
        if (hp < maximum >> 1)
        {
            status |= 0x200;
        }
        if (hp < maximum >> 2)
        {
            status |= 0x300;
        }
        return hp <= 0 ? 1 : status;
    }
}
