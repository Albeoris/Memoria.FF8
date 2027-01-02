using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>The selected GF owns the charge and rewards. Each attack retains its source kernel row and presentation.</summary>
public sealed record BattleGuardianSummon(GuardianEffectMode Mode, ImmutableArray<BattleNativeAction> Attacks)
{
    public bool RequireLearnedLimit { get; init; }

    public int SelectAttackIndex(int next, Func<int> nextRandomByte)
    {
        ValidateCursor(next);
        return Mode == GuardianEffectMode.Random && Attacks.Length > 1 ? nextRandomByte() * Attacks.Length / 256 : next;
    }

    private void ValidateCursor(int next)
    {
        if ((uint)next >= Attacks.Length || Mode == GuardianEffectMode.Random && next != 0)
        {
            throw new InvalidDataException("A GF attack cursor must belong to its summon list.");
        }
    }

    public bool CanContinue(int next)
    {
        return Mode == GuardianEffectMode.Sequential && (uint)next < Attacks.Length;
    }

    public bool CanSelectAttack(byte angeloFlags, Func<BattleNativeAction, bool> effective)
    {
        return Attacks.Any(attack => attack.SummonEffect?.Kind == GuardianEffectKind.Howl
            ? Enum.GetValues<GuardianHowl>().Any(effect => effective(GuardianEffectRules.ApplyHowl(attack, effect)))
            : IsAvailable(attack, angeloFlags, effective));
    }

    private bool IsAvailable(BattleNativeAction attack, byte angeloFlags, Func<BattleNativeAction, bool> effective)
    {
        if (!RequireLearnedLimit || attack.SummonEffect is not { Kind: GuardianEffectKind.Angelo } limit)
        {
            return true;
        }
        return limit.Variant != 3 && (angeloFlags & (0x10 << limit.Variant)) != 0 && effective(attack);
    }

    public GuardianAttackSelection? SelectAvailableAttack(int next, byte angeloFlags, Func<BattleNativeAction, bool> effective, Func<int> nextRandomByte)
    {
        if (!RequireLearnedLimit && !Attacks.Any(attack => attack.SummonEffect?.Kind == GuardianEffectKind.Howl))
        {
            return new GuardianAttackSelection(SelectAttackIndex(next, nextRandomByte));
        }
        ValidateCursor(next);
        List<int> eligible = [];
        List<GuardianHowl>? howls = null;
        for (int index = next; index < Attacks.Length; index++)
        {
            BattleNativeAction attack = Attacks[index];
            if (!IsAvailable(attack, angeloFlags, effective))
            {
                continue;
            }
            if (attack.SummonEffect?.Kind == GuardianEffectKind.Howl)
            {
                howls ??= Enum.GetValues<GuardianHowl>().Where(effect => effective(GuardianEffectRules.ApplyHowl(attack, effect))).ToList();
                if (howls.Count == 0)
                {
                    continue;
                }
            }
            eligible.Add(index);
            if (Mode == GuardianEffectMode.Sequential)
            {
                break;
            }
        }
        if (eligible.Count == 0)
        {
            return null;
        }
        int selected = Pick(eligible);
        GuardianHowl? howl = Attacks[selected].SummonEffect?.Kind == GuardianEffectKind.Howl ? Pick(howls!) : null;
        return new GuardianAttackSelection(selected, howl);

        T Pick<T>(List<T> choices)
        {
            return choices[choices.Count == 1 ? 0 : nextRandomByte() * choices.Count / 256];
        }
    }
}

public enum GuardianHowl
{
    Shell,
    Protect,
    Haste,
    Regen,
    Esuna
}

public readonly record struct GuardianAttackSelection(int Index, GuardianHowl? Howl = null)
{
    public BattleNativeAction Resolve(BattleGuardianSummon summon)
    {
        BattleNativeAction attack = summon.Attacks[Index];
        if (Howl.HasValue != (attack.SummonEffect?.Kind == GuardianEffectKind.Howl))
        {
            throw new InvalidDataException("The selected guardian attack and its Howl outcome do not match.");
        }
        return Howl is { } effect ? GuardianEffectRules.ApplyHowl(attack, effect) : attack;
    }
}

public static class GuardianEffectRules
{
    internal static BattleNativeAction ApplyHowl(BattleNativeAction attack, GuardianHowl effect)
    {
        // Use the Combine presentation but resolve a single party-wide status contact.
        uint statuses = effect switch
        {
            GuardianHowl.Shell => 0x40,
            GuardianHowl.Protect => 0x20,
            GuardianHowl.Haste => 2,
            GuardianHowl.Regen => 0x10,
            GuardianHowl.Esuna => 0x100520D,
            _ => throw new InvalidDataException("Unknown Howl effect.")
        };
        bool cure = effect == GuardianHowl.Esuna;
        return attack with
        {
            Name = "Howl",
            AttackType = cure ? (byte)3 : (byte)2,
            Power = 0,
            Element = 0,
            StatusAttack = 255,
            Statuses0 = cure ? (ushort)0x7E : (ushort)0,
            Statuses1 = statuses
        };
    }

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
        // Independent summons have no kernel timing bytes. Start on invocation, like the native GFs.
        // Leave time to commit damage before the first contact or the earlier Zantetsuken split decision.
        if (attack.SummonEffect is not { Kind: not GuardianEffectKind.Native })
        {
            throw new InvalidDataException("The selected GF attack lacks its Boost timing.");
        }
        if (!UsesBoost(attack))
        {
            return (0, 0);
        }
        byte duration = attack.MagicId switch
        {
            187 => 13, // Odin
            327 or 328 or 329 => 18, // Gilgamesh
            140 => 12, // Rebirth Flame
            97 => 10, // ChocoFire
            98 => 12, // ChocoFlare
            99 => 16, // ChocoMeteor
            100 => 17, // ChocoBocle
            _ => throw new InvalidDataException($"No Boost timing is defined for summon animation {attack.MagicId}.")
        };
        return (0, duration);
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
            GuardianEffectKind.Odin or GuardianEffectKind.Phoenix or GuardianEffectKind.Boko or GuardianEffectKind.MiniMog or GuardianEffectKind.Moomba or GuardianEffectKind.Howl => effect.Variant == 0,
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
            GuardianEffectKind.Howl => (19, 2),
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
        if (effect.Kind == GuardianEffectKind.Howl)
        {
            source = ApplyHowl(source, GuardianHowl.Shell);
        }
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
