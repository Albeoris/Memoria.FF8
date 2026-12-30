using System.Buffers.Binary;
using Memoria.Battle;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7FieldMagicOption(Ff7BattleSpell Spell, ushort ValidTargets)
{
    public bool CanSelectTarget { get; init; }
    public bool CanTarget(int characterId) => (uint)characterId <= 10 && (ValidTargets & (1 << characterId)) != 0;
}

public readonly record struct Ff7FieldRecoveryVitals(int Identity, int HitPoints, int MaximumHitPoints, bool IsGuest);

/// <summary>Resolves single-target recovery from the native field Item and Magic menus.</summary>
public static class Ff7NativeFieldRecovery
{
    public static bool SupportsItem(int itemId, IReadOnlyList<KernelSection> kernel)
    {
        if (itemId is < 0 or > 7 or 6)
        {
            return false;
        }

        ReadOnlySpan<byte> items = ReadSection(kernel, 4, 128 * Ff7BattleAttack.RecordSize);
        return (items[itemId * Ff7BattleAttack.RecordSize + 10] & 4) == 0;
    }

    public static IReadOnlyList<Ff7BattleSpell> ReadMagic(Ff7CharacterState caster, IReadOnlyList<KernelSection> kernel) => Ff7NativeBattleSpells.Read(caster, kernel);

    public static IReadOnlyList<Ff7FieldMagicOption> ReadMagicOptions(Ff7Progress progress, int casterId, IReadOnlyList<KernelSection> kernel, IReadOnlyCollection<int>? guests, bool canCast, IFf7GuestFieldRecovery? guestRecovery = null)
    {
        if (Resident(progress, casterId, guests) is not { } caster)
        {
            return [];
        }
        IReadOnlyList<Ff7BattleSpell> spells = ReadMagic(caster, kernel);
        if (spells.Count == 0)
        {
            return [];
        }
        bool canSelect = canCast && caster.HitPoints > 0;
        (int Identity, Target? Character)[] targets = canSelect ? progress.Party.Select(identity => (identity, ReadTarget(progress, identity, guests, guestRecovery))).ToArray() : [];
        Ff7FieldMagicOption[] options = new Ff7FieldMagicOption[spells.Count];
        for (int index = 0; index < spells.Count; index++)
        {
            Ff7BattleSpell spell = spells[index];
            bool canSelectTarget = canSelect && SupportsMagic(spell.AttackId);
            ushort mask = 0;
            if (canSelectTarget && CanSpendMagicPoints(caster, spell))
            {
                foreach ((int identity, Target? target) in targets)
                {
                    if (target is { } eligible && CanCastMagic(eligible, spell.AttackId))
                    {
                        mask |= (ushort)(1 << identity);
                    }
                }
            }
            options[index] = new(spell, mask) { CanSelectTarget = canSelectTarget };
        }
        return Array.AsReadOnly(options);
    }

    public static bool SupportsMagic(int spellId) => spellId is 0 or 1 or 2 or 7 or 8 or 51;

    public static bool CanUseItem(Ff7CharacterState target, int itemId)
    {
        (int hp, int mp) = ItemVitals(Target.From(target), itemId);
        return hp != target.HitPoints || mp != target.MagicPoints;
    }

    public static bool CanCastMagic(Ff7CharacterState target, int spellId)
    {
        return CanCastMagic(Target.From(target), spellId);
    }

    private static bool CanCastMagic(Target target, int spellId)
    {
        if (!SupportsMagic(spellId) || target.MaxHp is 0 or ushort.MaxValue)
        {
            return false;
        }

        return spellId is 7 or 8
            ? target.HitPoints == 0
            : target.HitPoints > 0 && target.HitPoints < target.MaxHp;
    }

    public static bool CanUseItem(Ff7Progress progress, int itemId, int targetId, IReadOnlyList<KernelSection> kernel, IReadOnlyCollection<int>? guests, IFf7GuestFieldRecovery? guestRecovery = null)
    {
        return ResolveItem(progress, itemId, targetId, kernel, guests, guestRecovery) is not null;
    }

    public static bool CanCastMagic(Ff7Progress progress, int casterId, int spellId, int targetId, IReadOnlyList<KernelSection> kernel, IReadOnlyCollection<int>? guests, IFf7GuestFieldRecovery? guestRecovery = null)
    {
        return ResolveMagic(progress, casterId, spellId, targetId, kernel, guests, guestRecovery) is not null;
    }

    public static bool TryUseItem(Ff7Progress progress, int itemId, int targetId, IReadOnlyList<KernelSection> kernel, IReadOnlyCollection<int>? guests, out Ff7Progress result, IFf7GuestFieldRecovery? guestRecovery = null)
    {
        result = progress;
        if (ResolveItem(progress, itemId, targetId, kernel, guests, guestRecovery) is not { } recovery ||
            !Ff7NativeBattleActionResolver.TrySpendItem(progress.Inventory, (ushort)itemId, out Ff7InventorySlot[] stock))
        {
            return false;
        }

        result = progress with { Inventory = stock };
        if (recovery.Target.Resident is { } resident)
        {
            result = Update(result, WithVitals(resident, recovery.HitPoints, recovery.MagicPoints));
        }
        else
        {
            guestRecovery!.SetFieldVitals(targetId, checked((ushort)recovery.HitPoints), checked((ushort)recovery.MagicPoints));
        }
        return true;
    }

    public static bool TryCastMagic(Ff7Progress progress, int casterId, int spellId, int targetId, IReadOnlyList<KernelSection> kernel, IReadOnlyList<short> statModifiers, IReadOnlyCollection<int>? guests, out Ff7Progress result, IFf7GuestFieldRecovery? guestRecovery = null)
    {
        result = progress;
        if (ResolveMagic(progress, casterId, spellId, targetId, kernel, guests, guestRecovery) is not { } recovery)
        {
            return false;
        }

        (Ff7CharacterState caster, Target target, ushort cost) = recovery;
        (int hp, int remaining) = MagicVitals(caster, target, cost, casterId, spellId, kernel, statModifiers);
        if (target.Resident is { } resident && caster.Id == resident.Id)
        {
            result = Update(progress, WithVitals(resident, hp, remaining));
        }
        else
        {
            Ff7CharacterState paid = WithVitals(caster, caster.HitPoints, remaining);
            if (target.Resident is { } member)
            {
                result = Update(progress, WithVitals(member, hp, member.MagicPoints), paid);
            }
            else
            {
                result = Update(progress, paid);
                guestRecovery!.SetFieldHitPoints(targetId, checked((ushort)hp));
            }
        }
        return true;
    }

    private static (int Hp, int Mp) MagicVitals(Ff7CharacterState caster, Target target, ushort cost, int casterId, int spellId, IReadOnlyList<KernelSection> kernel, IReadOnlyList<short> statModifiers)
    {
        int hp = spellId switch
        {
            7 => target.MaxHp / 4,
            8 or 51 => target.MaxHp,
            _ => Math.Min(target.MaxHp, target.HitPoints + CureAmount(caster, spellId, kernel, statModifiers))
        };
        return (hp, casterId == 10 ? caster.MagicPoints : caster.MagicPoints - cost);
    }

    internal static Ff7Progress? RecoverWithItem(Ff7Progress progress, int itemId, IReadOnlyList<KernelSection> kernel, FieldRecovery transfer)
    {
        if (ResolveItem(progress, itemId, kernel, Target.From(transfer.Target)) is not { } recovery ||
            !Ff7NativeBattleActionResolver.TrySpendItem(progress.Inventory, (ushort)itemId, out Ff7InventorySlot[] stock) ||
            !transfer.Stage(recovery.HitPoints, recovery.MagicPoints))
        {
            return null;
        }
        return progress with { Inventory = stock };
    }

    internal static Ff7Progress? RecoverWithMagic(Ff7Progress progress, int casterId, int spellId, IReadOnlyList<KernelSection> kernel, IReadOnlyList<short> statModifiers, FieldRecovery transfer)
    {
        if (ResolveMagic(progress, casterId, spellId, kernel, null, Target.From(transfer.Target)) is not { } recovery)
        {
            return null;
        }
        (Ff7CharacterState caster, Target target, ushort cost) = recovery;
        (int hp, int remaining) = MagicVitals(caster, target, cost, casterId, spellId, kernel, statModifiers);
        return transfer.Stage(hp) ? Update(progress, WithVitals(caster, caster.HitPoints, remaining)) : null;
    }

    private static (Target Target, int HitPoints, int MagicPoints)? ResolveItem(Ff7Progress progress, int itemId, int targetId, IReadOnlyList<KernelSection> kernel, IReadOnlyCollection<int>? guests, IFf7GuestFieldRecovery? guestRecovery)
    {
        return ResolveItem(progress, itemId, kernel, ReadTarget(progress, targetId, guests, guestRecovery));
    }

    private static (Target Target, int HitPoints, int MagicPoints)? ResolveItem(Ff7Progress progress, int itemId, IReadOnlyList<KernelSection> kernel, Target? selected)
    {
        if (!SupportsItem(itemId, kernel) || selected is not { } target || Ff7NativeInventory.Quantity(progress.Inventory, itemId) <= 0)
        {
            return null;
        }
        (int hp, int mp) = ItemVitals(target, itemId);
        return hp != target.HitPoints || mp != target.MagicPoints ? (target, hp, mp) : null;
    }

    private static (Ff7CharacterState Caster, Target Target, ushort Cost)? ResolveMagic(Ff7Progress progress, int casterId, int spellId, int targetId, IReadOnlyList<KernelSection> kernel, IReadOnlyCollection<int>? guests, IFf7GuestFieldRecovery? guestRecovery)
    {
        return ResolveMagic(progress, casterId, spellId, kernel, guests, ReadTarget(progress, targetId, guests, guestRecovery));
    }

    private static (Ff7CharacterState Caster, Target Target, ushort Cost)? ResolveMagic(Ff7Progress progress, int casterId, int spellId, IReadOnlyList<KernelSection> kernel, IReadOnlyCollection<int>? guests, Target? selected)
    {
        if (!SupportsMagic(spellId) || Resident(progress, casterId, guests) is not { } caster || caster.HitPoints == 0)
        {
            return null;
        }
        Ff7BattleSpell? spell = ReadMagic(caster, kernel).SingleOrDefault(candidate => candidate.AttackId == spellId);
        if (spell is null || !CanSpendMagicPoints(caster, spell) || selected is not { } target || !CanCastMagic(target, spellId))
        {
            return null;
        }
        return (caster, target, spell.Attack.CastingCost);
    }

    private static bool CanSpendMagicPoints(Ff7CharacterState caster, Ff7BattleSpell spell) => caster.MagicPoints >= spell.Attack.CastingCost;

    internal static Ff7CharacterState? Resident(Ff7Progress progress, int characterId, IReadOnlyCollection<int>? guests)
    {
        return guests?.Contains(characterId) == true ? null : Ff7NativeCharacterIdentity.ActiveRecord(progress, characterId);
    }

    private readonly record struct Target(Ff7CharacterState? Resident, int HitPoints, int MaxHp, int MagicPoints, int MaxMp)
    {
        public static Target From(Ff7CharacterState member) => new(member, member.HitPoints, Maximum(member, 56), member.MagicPoints, Maximum(member, 58));
        public static Target From(RecoveryTarget member) => new(null, member.Hp, member.MaxHp, member.Mp, member.MaxMp);
    }

    /// <summary>Writes active, recoverable party rows in native slot order and returns the count.</summary>
    public static int ReadPartyHitPoints(Ff7Progress progress, IFf7GuestFieldVitals? guests, Span<Ff7FieldRecoveryVitals> destination)
    {
        if (destination.Length < progress.Party.Length)
        {
            throw new ArgumentException("FFVII field recovery requires room for each party slot.", nameof(destination));
        }
        IReadOnlyList<int>? guestIdentities = guests?.StoryCharacters;
        IFf7GuestFieldRecovery? guestRecovery = guests as IFf7GuestFieldRecovery;
        IReadOnlyList<Ff7GuestFieldVitalsView>? guestViews = null;
        int count = 0;
        foreach (int identity in progress.Party)
        {
            if (ReadTarget(progress, identity, guestIdentities, guestRecovery, ref guestViews) is { } target)
            {
                destination[count++] = new(identity, target.HitPoints, target.MaxHp, IsGuest: target.Resident is null);
            }
        }
        return count;
    }

    private static Target? ReadTarget(Ff7Progress progress, int identity, IReadOnlyCollection<int>? guests, IFf7GuestFieldRecovery? guestRecovery)
    {
        IReadOnlyList<Ff7GuestFieldVitalsView>? guestViews = null;
        return ReadTarget(progress, identity, guests, guestRecovery, ref guestViews);
    }

    private static Target? ReadTarget(Ff7Progress progress, int identity, IReadOnlyCollection<int>? guests, IFf7GuestFieldRecovery? guestRecovery, ref IReadOnlyList<Ff7GuestFieldVitalsView>? guestViews)
    {
        if (identity == 255)
        {
            return null;
        }
        if (guests?.Contains(identity) != true)
        {
            return Ff7NativeCharacterIdentity.ActiveRecord(progress, identity) is { } resident ? Target.From(resident) : null;
        }
        if (guestRecovery is not null && Array.IndexOf(progress.Party, identity) >= 0 && FindGuest(guestViews ??= guestRecovery.ReadAll(), identity) is { } guest)
        {
            return new(null, guest.Hp, guest.MaximumHp, guest.Mp, guest.MaximumMp);
        }
        return null;
    }

    private static Ff7GuestFieldVitalsView? FindGuest(IReadOnlyList<Ff7GuestFieldVitalsView> views, int identity)
    {
        Ff7GuestFieldVitalsView? match = null;
        for (int index = 0; index < views.Count; index++)
        {
            Ff7GuestFieldVitalsView guest = views[index];
            if (guest.StoryCharacter == identity)
            {
                if (match is not null)
                {
                    throw new InvalidOperationException("FFVII party identity resolves to more than one guest recovery row.");
                }
                match = guest;
            }
        }
        return match;
    }

    private static (int Hp, int Mp) ItemVitals(Target target, int itemId)
    {
        int hp = target.HitPoints;
        int mp = target.MagicPoints;
        int maxHp = target.MaxHp;
        int maxMp = target.MaxMp;
        if (hp == 0)
        {
            return itemId == 7 && maxHp is > 0 and < ushort.MaxValue ? (maxHp / 4, mp) : (hp, mp);
        }

        if (maxHp is > 0 and < ushort.MaxValue && hp < maxHp)
        {
            hp = itemId switch
            {
                0 => Math.Min(maxHp, hp + 100),
                1 => Math.Min(maxHp, hp + 500),
                2 or 5 => maxHp,
                _ => hp
            };
        }

        if (maxMp is > 0 and < ushort.MaxValue && mp < maxMp)
        {
            mp = itemId switch
            {
                3 => Math.Min(maxMp, mp + 100),
                4 or 5 => maxMp,
                _ => mp
            };
        }

        return (hp, mp);
    }

    private static int CureAmount(Ff7CharacterState caster, int spellId, IReadOnlyList<KernelSection> kernel, IReadOnlyList<short> modifiers)
    {
        int magic = Ff7NativeBattlePlayerStats.ReadFieldMagicAttribute(caster, kernel, modifiers);
        int offsetHp = spellId switch
        {
            0 => 110,
            1 => 660,
            _ => 1760
        };
        return 6 * (magic + caster.Level) + offsetHp;
    }

    private static ReadOnlySpan<byte> ReadSection(IReadOnlyList<KernelSection> kernel, ushort type, int length)
    {
        ReadOnlySpan<byte> data = kernel.Single(section => section.Type == type).Data.Span;
        if (data.Length != length)
        {
            throw new InvalidDataException("FFVII field recovery requires the original kernel records.");
        }
        return data;
    }

    private static int Maximum(Ff7CharacterState character, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(character.NativeRecord.AsSpan(offset));

    private static Ff7CharacterState WithVitals(Ff7CharacterState character, int hp, int mp)
    {
        byte[] record = character.NativeRecord.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), checked((ushort)hp));
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(48), checked((ushort)mp));
        return character with { HitPoints = hp, MagicPoints = mp, NativeRecord = record };
    }

    private static Ff7Progress Update(Ff7Progress progress, Ff7CharacterState target, Ff7CharacterState? caster = null)
    {
        return progress with
        {
            Characters = progress.Characters.Select(character => character.Id == target.Id ? target : caster is not null && character.Id == caster.Id ? caster : character).ToArray()
        };
    }
}
