using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private BattleGuestCommand SevenSpell(CrossoverFf7Guest member, Ff7BattleSpell spell)
    {
        Ff7BattleAttack record = spell.Attack;
        int groupUses = member.Stats.GroupTargeting.FirstOrDefault(entry => entry.Command == Ff7BattleCommand.Magic && entry.Ability == spell.AttackId).Uses ?? 0;
        byte flags = record.TargetFlags;
        if ((flags & 8) != 0 && groupUses == 0)
        {
            flags &= 0xF3;
        }
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        BattleGuestCommand command = Present(Spell(member.SpellName(spell.AttackId), action, record, action.NativeElements, flags, record.CastingCost));
        return groupUses == 0 ? command : command with
        {
            GroupUses = () => groupUses,
            SpendGroupUse = () =>
            {
                groupUses--;
            }
        };
    }

    private BattleGuestCommand EightSpell(CrossoverFf8BattleKit kit, BattleNativeAction spell)
    {
        string name = spell.Name ?? $"Magic {spell.ActionId}";
        string? reason = CrossoverBattleAbilityRules.UnsupportedReason(spell);
        if (working!.HasEquippedCommand(kit.RecordRow, EngineGuardianAbilities.BloodMagic))
        {
            reason = "This command requires the FFVIII Blood Magic payment.";
        }
        if (spell.HitCount > 1)
        {
            reason = "This command requires multiple source contacts.";
        }
        if (reason != null)
        {
            return Unavailable(name, 0, reason);
        }
        Ff7BattleGuestPhysicalHit hit = CrossoverBattleAbilityRules.Describe(kit, spell);
        byte flags = CrossoverBattleAbilityRules.HostTargetFlags(spell.TargetFlags ?? 0);
        BattleGuestCommand command = Present(Spell(name, hit.Attack, hit.StatusRecord, hit.Elements, flags, 0));
        return command with
        {
            Stock = () => CrossoverBattleBridge.QuoteStockedMagic(working!, kit, spell.ActionId, null, null).Available,
            Spend = () => Spend(kit, spell.ActionId)
        };
    }

    private BattleGuestCommand Present(BattleGuestCommand command)
    {
        if (command.UnavailableReason != null || CrossoverGuestSpell.FromFf9(command.Attack, (uint)command.Statuses) is not { } effect)
        {
            return command;
        }
        var catalog = session.Catalog;
        BattleAttack? visual = catalog.Menus.SelectMany(menu => menu).Distinct()
            .SelectMany(id => catalog.Commands[id].Abilities).Distinct()
            .Select(id => catalog.Abilities[id])
            .Where(ability => ability.Program == command.Attack.Program && ability.AddedStatus < catalog.AddedStatuses.Length && CrossoverGuestSpell.FromFf9(ability, catalog.AddedStatuses[ability.AddedStatus]) == effect)
            .MinBy(ability => Math.Abs(ability.Power - command.Attack.Power));
        return command with { Presentation = visual };
    }

    private bool Spend(CrossoverFf8BattleKit kit, int spell)
    {
        string action = $"{encounter}:{ordinal + 1}";
        MagicCastQuote quote = CrossoverBattleBridge.QuoteStockedMagic(working!, kit, spell, null, null, action);
        if (!quote.Allowed)
        {
            return false;
        }
        NativeCharacterVitals reserved = MagicCastingService.Reserve(working!, kit.RecordRow, spell, MagicCastContext.Battle, action, characterId: kit.CharacterId);
        working = MagicCastingService.Commit(reserved, action);
        ordinal++;
        return true;
    }

    private static BattleGuestCommand Unavailable(string name, int cost, string reason)
    {
        return new BattleGuestCommand(name, new BattleAttack(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), cost, UnavailableReason: reason);
    }

    private static int StatusChance(int change)
    {
        int threshold = (change & 63) * 4;
        return Math.Clamp(threshold - 1, 0, 100);
    }

    // Both source games project through the same contact profile. IX supplies
    // the target's actual elemental defense, status timers, reactions and RNG.
    internal static BattleGuestCommand Spell(string name, Ff7BattleDamageAction action, Ff7BattleAttack? record, ushort elements, byte flags, int cost)
    {
        uint statusMask = Ff7NativeBattleStatuses.ReadRecordMask(record);
        int mode = Ff7NativeBattleStatuses.ReadRecordMode(record);
        BattleCondition statuses = (BattleCondition)CrossoverFf9Affinity.NineStatuses(statusMask);
        bool removing = mode == 1 || action.Healing;
        bool revival = action.RequiresKnockedOutTarget || record != null && Ff7NativeBattleActionResolver.IsRevival(record);
        if (action.ParameterOperation != null || action.RequiredTargetLevelMultiple != 0 || action.GuestSupportEject || action.GuestSupportSearch || action.SourceMissingHitPoints ||
            (action.GuestOriginBattleStatuses & ~Ff7GuestBattleStatuses.OriginFloat) != 0 || record is { AdditionalEffect: not byte.MaxValue } || mode == 2 && statusMask != 0)
        {
            return Unavailable(name, cost, "This command needs a source operation that FFIX cannot apply.");
        }
        if (!removing && CrossoverFf9Affinity.SevenStatuses((uint)statuses) != statusMask)
        {
            return Unavailable(name, cost, "This status has no FFIX counterpart.");
        }
        statuses |= CrossoverFf9Affinity.FromEight(action.GuestOriginSavedStatuses, action.GuestOriginBattleStatuses);
        ushort attackElements = (ushort)(elements & ~0x200);
        byte element = CrossoverFf9Affinity.NineElements(attackElements);
        bool fraction = action.Formula is 0x04 or 0x23 or 0x24 or 0x83;
        if (CrossoverFf9Affinity.SevenElements(element) != attackElements && !(fraction && attackElements == 0x20))
        {
            return Unavailable(name, cost, "This element has no FFIX counterpart.");
        }
        int power = action.Power;
        int rate = statuses == 0 ? 0 : record == null ? 100 : StatusChance(record.StatusChange);
        byte program;
        if (revival)
        {
            program = 13;
            statuses |= BattleCondition.Death;
            power = power * 100 / 32;
        }
        else if (power == 0 && statuses != 0)
        {
            program = removing ? (byte)12 : rate == 100 ? (byte)103 : (byte)11;
        }
        else if (action.GuestDrainStatusAttack != 0)
        {
            program = action.TargetsMagicPoints ? (byte)15 : (byte)16;
        }
        else if (action.TargetsMagicPoints || action.UsePhysicalStats || action.BaseDamage != null || action.FractionDenominator != 0 || power == 0 && action.FixedDamage == null)
        {
            return Unavailable(name, cost, "This damage calculation requires its source battle system.");
        }
        else if (action.Healing && action.Formula == 0x25 && statuses == 0)
        {
            program = 10;
        }
        else if (!action.Healing && action.Formula == 0x22)
        {
            program = 9;
        }
        else if (fraction && !action.Healing && statuses == 0)
        {
            program = action.Formula is 0x23 or 0x83 ? (byte)91 : (byte)17;
            power = power * 100 / 32;
            rate = Math.Min(100, (int)action.Accuracy);
        }
        else if (action.Formula == 0x26 && !action.Healing && statuses == 0)
        {
            int amount = Math.Clamp(action.FixedDamage ?? power * 20, 0, 9999);
            program = 26;
            power = amount / 100;
            rate = amount % 100;
        }
        else
        {
            return Unavailable(name, cost, "This spell requires a source damage or recovery operation.");
        }
        if ((flags & 0x80) != 0)
        {
            return Unavailable(name, cost, "This command needs random target selection.");
        }
        int side = (flags & 0x10) == 0 ? 0 : (flags & 2) != 0 ? 2 : 1;
        int cursor = (flags & 0x40) != 0 ? 12 : (flags & 8) != 0 ? side + 3 : (flags & 4) != 0 ? side + 6 : side;
        uint targeting = (uint)cursor | ((flags & 2) == 0 ? 16u : 0u) | (revival ? 0xA0000000u : 0u);
        byte category = (byte)(2 | 16 | (action.Reflectable ? 1 : 0));
        BattleAttack attack = new(targeting, program, (byte)Math.Clamp(power, 0, 255), element, (byte)rate, category, 0, (byte)Math.Min(cost, 255), 0, 0, 0);
        return new BattleGuestCommand(name, attack, cost, statuses);
    }
}
