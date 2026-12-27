using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private BattleGuestCommand SevenSpell(CrossoverFf7Guest member, Ff7BattleCommand category, Ff7BattleSpell spell, int uses = 0)
    {
        Ff7BattleAttack record = spell.Attack;
        int groupUses = member.Stats.GroupTargeting.FirstOrDefault(entry => entry.Command == category && entry.Ability == spell.AttackId).Uses ?? 0;
        Ff7LinkedCommandEffect link = Ff7NativeLinkedCommandEffects.ActionEntry(member.Stats.LinkedCommandEffects, (byte)category, spell.AttackId);
        int quadraUses = link.QuadraMagicUses;
        byte flags = record.TargetFlags;
        int contacts = Ff7BattleSession.ContactCount(category, record);
        if (contacts <= 0)
        {
            return Unavailable(member.SpellName(spell.AttackId), record.CastingCost, "This action has no source contact.");
        }
        if (record.AdditionalEffect == 0 && record.AdditionalEffectModifier > 0)
        {
            record = record with { AdditionalEffect = byte.MaxValue };
        }
        if (category == Ff7BattleCommand.Summon)
        {
            flags = 0x16;
        }
        else if ((flags & 8) != 0 && groupUses == 0)
        {
            flags &= 0xF3;
        }
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        BattleGuestCommand command = Present(Spell(member.SpellName(spell.AttackId), action, record, action.NativeElements, flags, record.CastingCost)) with
        {
            Contacts = contacts,
            Steal = link.Effects.HasFlag(Ff7MateriaCommandEffect.Steal),
            FollowUps = AddedCut(member, link),
            ActivateLinks = grouped =>
            {
                bool quadra = quadraUses > 0;
                if (quadra)
                {
                    quadraUses--;
                }
                return new BattleGuestLinks(quadra ? link.QuadraMagicCasts : 1,
                    amount => Math.Sign(amount) * Ff7NativeBattleDamage.LinkedDamage(Math.Abs(amount), quadra, grouped && (flags & 8) != 0, false, spell.MpTurboLevel),
                    (amount, hp, mp) => Ff7NativeBattleActionResolver.LinkedRecovery(link.Effects, amount, hp, mp));
            }
        };
        if (category == Ff7BattleCommand.Summon)
        {
            return command with
            {
                Stock = () => uses + quadraUses,
                Spend = () =>
                {
                    if (quadraUses == 0 && uses != byte.MaxValue)
                    {
                        uses--;
                    }
                    return true;
                }
            };
        }
        return groupUses == 0 ? command : command with
        {
            GroupUses = () => groupUses,
            SpendGroupUse = () =>
            {
                groupUses--;
            }
        };
    }

    private BattleDrawPolicy? DrawPolicy => appearance!.Ff8Host?.GameplayPolicy.DrawPolicy;

    private BattleGuestCommand EightAbility(CrossoverFf8BattleKit kit, CrossoverGuestAbility ability, BattleAssets resources)
    {
        if (ability.NativeAction == null || ability.RuleUnsupportedReason != null)
        {
            return Unavailable(ability.Name, 0, ability.RuleUnsupportedReason ?? "This command requires its source selection process.");
        }
        if (ability.GuardianSummon is { } summon)
        {
            if (summon.RequireLearnedLimit || summon.Mode == GuardianEffectMode.Random && summon.Attacks.Length > 1)
            {
                return Unavailable(ability.Name, 0, "This summon needs the FFVIII effect selection process.");
            }
            BattleGuestCommand[] steps = summon.Attacks.Select(attack => EightContact(kit, ability, attack)).ToArray();
            if (steps.FirstOrDefault(step => step.UnavailableReason != null) is { } failed)
            {
                return failed;
            }
            if (steps.Any(step => step.Attack.Cursor != steps[0].Attack.Cursor))
            {
                return Unavailable(ability.Name, 0, "The summon requires a second target selection.");
            }
            return Guardian(kit, ability.NativeAction, steps[0] with { FollowUps = steps[1..] }, resources);
        }
        BattleGuestCommand command = EightContact(kit, ability, ability.NativeAction);
        if (ability.Command == 254 && command.UnavailableReason == null)
        {
            return Guardian(kit, ability.NativeAction, command, resources);
        }
        if (ability.Command != 2 || command.UnavailableReason != null)
        {
            return command;
        }
        int spell = ability.NativeAction.ActionId;
        int? resistance = DrawPolicy?.RequireBattleMagicForSpell == true
            ? resources.ActionDefinitions.FirstOrDefault(definition => definition.Ability == BattleAbility.Magic && definition.Id == spell)?.DrawResist
            : null;
        command = command with { Completed = () => ApplyAffinity(kit.RecordRow, ability.NativeAction) };
        MagicCastQuote Quote() => CrossoverBattleBridge.QuoteStockedMagic(working!, CurrentKit(kit), spell, DrawPolicy, resistance);
        if (working!.HasEquippedCommand(kit.RecordRow, EngineGuardianAbilities.BloodMagic))
        {
            return command with
            {
                CompletionHpCost = BattleBloodMagic.Cost,
                Available = () => Quote().Allowed
            };
        }
        return command with
        {
            ChangesStats = true,
            Available = () => Quote().Allowed,
            Stock = () => Quote().Available,
            Spend = () => Spend(CurrentKit(kit), spell, resistance)
        };
    }

    private CrossoverFf8BattleKit CurrentKit(CrossoverFf8BattleKit kit) => eight.Values.Single(current => current.RecordRow == kit.RecordRow);

    private BattleGuestCommand EightContact(CrossoverFf8BattleKit kit, CrossoverGuestAbility ability, BattleNativeAction spell)
    {
        if (CrossoverBattleAbilityRules.UnsupportedReason(spell) is { } reason)
        {
            return Unavailable(ability.Name, 0, reason);
        }
        if (spell.TargetFlags is not byte targeting || spell.HitCount == 0 || (targeting & 0x30) == 0x30)
        {
            return Unavailable(ability.Name, 0, "This action needs its source target selection.");
        }
        Ff7BattleGuestPhysicalHit hit = CrossoverBattleAbilityRules.Describe(kit, spell, ability.AbilityLevel, ability.DamagePercent, ability.GuardianForceDamageLimit);
        Ff7BattleDamageAction action = hit.Attack;
        byte flags = CrossoverBattleAbilityRules.HostTargetFlags(targeting);
        if ((targeting & 2) != 0 || GuardianEffectRules.ChoosesRandomTarget(spell))
        {
            flags |= 0x80;
        }
        Func<int, int, int>? damage = null;
        if (action.BaseDamage != null && ability.AbilityLevel is int level && spell.AttackType is 11 or 15)
        {
            damage = (defense, random) => NativeBattleDamage.GuardianForce(Math.Clamp(defense, 0, 255), spell.Power, level, spell.LevelModifier ?? 0, spell.PowerModifier ?? 0, ability.DamagePercent, random);
            action = action with { BaseDamage = null };
        }
        BattleGuestCommand command = Spell(ability.Name, action, hit.StatusRecord, hit.Elements, flags, 0);
        BattleAttack attack = command.Attack;
        if (NativeBattleLimitRules.IsFixedAllyTarget(targeting))
        {
            attack = attack with { Command = (attack.Command & ~15u) | 13u };
        }
        if (ability.Command is not (2 or 15))
        {
            attack = attack with { Category = (byte)(attack.Category & ~2) };
        }
        command = command with { Attack = attack, Contacts = spell.HitCount, MagicDamage = damage };
        if (ability.Command is 28 or EngineGuardianAbilities.SightUnseeingCommand)
        {
            BattleCondition blind = ability.Command == EngineGuardianAbilities.SightUnseeingCommand ? BattleCondition.Blind : 0;
            command = command with
            {
                CompletionHpCost = ability.Command == 28 ? NativeBattleOrdinaryCommandRules.DarksideCost : null,
                RequiredCondition = blind,
                ConsumedCondition = blind,
                ActivateLinks = _ => new BattleGuestLinks(ScaleDamage: amount => amount * action.OriginDamageMultiplier)
            };
        }
        return Present(command);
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

    private bool Spend(CrossoverFf8BattleKit kit, int spell, int? resistance)
    {
        string action = $"{encounter}:{ordinal + 1}";
        MagicCastQuote quote = CrossoverBattleBridge.QuoteStockedMagic(working!, kit, spell, DrawPolicy, resistance, action);
        if (!quote.Allowed)
        {
            return false;
        }
        NativeCharacterVitals reserved = MagicCastingService.Reserve(working!, kit.RecordRow, spell, MagicCastContext.Battle, action, characterId: kit.CharacterId, preservesStock: DrawPolicy?.PreservesStock(kit.StatusPassives) == true);
        working = MagicCastingService.Commit(reserved, action);
        using BattleAssets resources = new(options.GameDirectory, appearance!.Ff8!.Resources, appearance.Ff8Host);
        foreach (int slot in eight.Keys.ToArray())
        {
            eight[slot] = eight[slot].Reproject(working, resources);
        }
        ordinal++;
        return true;
    }

    private static BattleGuestCommand Unavailable(string name, int cost, string reason)
    {
        return new BattleGuestCommand(name, new BattleAttack(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), cost, UnavailableReason: reason);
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
        if (action.ParameterOperation != null || action.GuestSupportEject || action.GuestSupportSearch || action.SourceMissingHitPoints || action.SourceMaximumHitPointMultiplier != 0 || action.GuestTargetLevelPower != 0 ||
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
        int rate = statuses == 0 ? 0 : record == null ? 100 : Ff7BattleProfile.StatusChance(record.StatusChange);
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
        else if (action.TargetsMagicPoints || action.BaseDamage != null || action.FractionDenominator != 0 || power == 0 && action.FixedDamage == null)
        {
            return Unavailable(name, cost, "This damage calculation requires its source battle system.");
        }
        else if (action.Healing && action.Formula == 0x25 && statuses == 0)
        {
            program = 10;
        }
        else if (action.UsePhysicalStats && !action.Healing && action.Formula == 0x11)
        {
            program = action.AlwaysHits ? (byte)100 : (byte)8;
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
        uint targeting = Ff9BattleProfile.Targets(Ff7BattleProfile.Targets(flags, revival));
        byte category = (byte)((action.UsePhysicalStats ? 8 : 2 | 16) | (action.Reflectable ? 1 : 0));
        BattleAttack attack = new(targeting, program, (byte)Math.Clamp(power, 0, 255), element, (byte)rate, category, 0, (byte)Math.Min(cost, 255), 0, 0, 0);
        return new BattleGuestCommand(name, attack, cost, statuses)
        {
            RandomTarget = (flags & 0x80) != 0,
            RequiresReach = action.UsePhysicalStats && !action.LongRange,
            TargetLevelMultiple = action.RequiredTargetLevelMultiple,
            IgnoreDefense = action.IgnoreDefense
        };
    }
}
