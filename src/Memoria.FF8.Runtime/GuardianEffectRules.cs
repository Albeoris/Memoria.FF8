using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>The selected GF owns the charge and rewards. Each attack retains its source kernel row and presentation.</summary>
public sealed record BattleGuardianSummon(GuardianEffectMode Mode, ImmutableArray<BattleNativeAction> Attacks)
{
    public int SelectAttackIndex(int next, Func<int> nextRandomByte)
    {
        if ((uint)next >= Attacks.Length || Mode == GuardianEffectMode.Random && next != 0)
        {
            throw new InvalidDataException("A GF attack cursor must belong to its summon list.");
        }
        return Mode == GuardianEffectMode.Random && Attacks.Length > 1 ? nextRandomByte() * Attacks.Length / 256 : next;
    }

    public bool CanContinue(int next)
    {
        return Mode == GuardianEffectMode.Sequential && (uint)next < Attacks.Length;
    }
}

public static class GuardianEffectRules
{
    public static bool UsesBoost(BattleNativeAction attack)
    {
        return attack.SummonEffect is null or { Kind: GuardianEffectKind.Native } || attack.AttackType is 11 or 15 && attack.Power != 0;
    }

    public static (byte Delay, byte Duration) BoostTiming(BattleNativeAction attack)
    {
        if (attack is { KernelSection: 2, RawRecord.Length: 132 })
        {
            return (attack.RawRecord[128], attack.RawRecord[129]);
        }
        // Independent actions have no kernel timing bytes. Open one second at animation entry.
        if (attack.SummonEffect is { Kind: not GuardianEffectKind.Native })
        {
            return (0, 1);
        }
        throw new InvalidDataException("The selected GF attack lacks its Boost timing.");
    }

    public static bool ChoosesRandomTarget(BattleNativeAction attack)
    {
        return attack.SummonEffect is { Kind: GuardianEffectKind.Angelo } && (attack.TargetFlags & 0x30) == 0x10;
    }

    public static bool IsValid(GuardianEffect effect)
    {
        return effect.Kind switch
        {
            GuardianEffectKind.Native => effect.Variant is >= 0 and < 16,
            GuardianEffectKind.Gilgamesh => effect.Variant is >= 7 and <= 10,
            GuardianEffectKind.Angelo => effect.Variant is >= 0 and <= 3,
            GuardianEffectKind.Odin or GuardianEffectKind.Phoenix or GuardianEffectKind.Boko or GuardianEffectKind.MiniMog or GuardianEffectKind.Moomba => effect.Variant == 0,
            _ => false
        };
    }

    public static (int Command, int Action) Source(GuardianEffect effect, NativePocketStationState? pocket = null)
    {
        (int command, int action) = effect.Kind switch
        {
            GuardianEffectKind.Native => (254, 64 + effect.Variant),
            GuardianEffectKind.Odin => (245, 0),
            GuardianEffectKind.Phoenix => (245, 1),
            GuardianEffectKind.Gilgamesh => (245, effect.Variant),
            GuardianEffectKind.Boko => (244, 2 + (pocket?.AttackVariant ?? 0)),
            GuardianEffectKind.MiniMog => (240, 6),
            GuardianEffectKind.Moomba => (244, 15),
            GuardianEffectKind.Angelo => (19, effect.Variant),
            _ => throw new InvalidDataException($"Unknown GF attack {effect.Kind}.")
        };
        if (effect.Kind == GuardianEffectKind.Boko && action > 5)
        {
            throw new InvalidDataException("Boko requires a Chocobo World attack variant from 0 to 3.");
        }
        return (command, action);
    }

    public static BattleNativeAction Resolve(int id, GuardianDefinition definition, GuardianEffect effect, IReadOnlyList<BattleNativeAction> nativeActions, NativePocketStationState? pocket = null)
    {
        if ((uint)id >= NativeCharacterVitals.MaximumGuardianForceCount || !IsValid(effect))
        {
            throw new InvalidDataException($"Invalid summon action {effect} for GF {id}.");
        }
        (int command, int action) = Source(effect, pocket);
        BattleNativeAction source = nativeActions.SingleOrDefault(candidate => candidate.Command == command && candidate.ActionId == action && candidate.CrisisLevel is null)
            ?? throw new InvalidDataException($"GF {definition.Id} requires installed action {command}/{action}.");
        source = ApplyZantetsukenDamage(source, definition.DamagePower);
        byte flags = effect.Kind switch
        {
            GuardianEffectKind.MiniMog => 0,
            GuardianEffectKind.Moomba => 0x50,
            GuardianEffectKind.Boko or GuardianEffectKind.Phoenix or GuardianEffectKind.Gilgamesh or GuardianEffectKind.Odin => 0x40,
            _ => source.TargetFlags ?? throw new InvalidDataException($"GF {definition.Id} requires the target side of action {command}/{action}.")
        };
        return source with
        {
            Command = 254,
            DispatchCommand = 254,
            ActionId = checked((ushort)(64 + id)),
            TargetFlags = flags,
            SummonEffect = effect,
            SummonAffinity = definition.SummonAffinity
        };
    }

    private static BattleNativeAction ApplyZantetsukenDamage(BattleNativeAction action, int? power)
    {
        if (power is not int damage || action is not { Command: 245, ActionId: 0 or 10 })
        {
            return action;
        }
        return action with
        {
            SplitOnDefeat = true,
            AttackType = 11,
            Power = checked((byte)damage),
            StatusAttack = 0,
            Statuses0 = 0,
            Statuses1 = 0,
            LevelModifier = action.LevelModifier is > 0 ? action.LevelModifier : (byte)10
        };
    }

    public static BattleActionDefinition Project(BattleActionDefinition owner, BattleNativeAction attack)
    {
        byte flags = attack.TargetFlags ?? throw new InvalidDataException("The selected GF attack has no targets.");
        return owner with
        {
            Name = string.IsNullOrWhiteSpace(attack.Name) ? owner.Name : attack.Name,
            NativeAction = attack,
            NativeAttackFlags = attack.AttackFlags,
            Effect = attack.AttackType == 24 ? BattleActionEffect.Heal : attack.Power == 0 && attack.AttackType is not (28 or 35) ? BattleActionEffect.Status : BattleActionEffect.Damage,
            Power = attack.Power,
            Allies = (flags & 0x40) == 0,
            AllTargets = (flags & 0x30) != 0x10 && (flags & 2) == 0,
            Statuses = null,
            Element = attack.Element,
            LevelPowerCoefficient = attack.LevelModifier ?? 0,
            ConstantPower = attack.PowerModifier ?? 0
        };
    }
}
