using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private BattleGuestCommand SevenSpell(CrossoverFf7Guest member, CrossoverFf7Guest.SpellSource source)
    {
        Ff7BattleAttack record = source.Attack;
        int groupUses = source.GroupUses;
        int uses = source.Uses;
        Ff7LinkedCommandEffect link = source.Link;
        int quadraUses = link.QuadraMagicUses;
        if (source.Contacts <= 0)
        {
            return Unavailable(source.Name, record.CastingCost, "This action has no source contact.");
        }
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        BattleGuestCommand command = Present(Spell(source.Name, action, record, action.NativeElements, record.TargetFlags, record.CastingCost)) with
        {
            Contacts = source.Contacts,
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
                    amount => source.ScaleDamage(amount, quadra, grouped),
                    (amount, hp, mp) => Ff7NativeBattleActionResolver.LinkedRecovery(link.Effects, amount, hp, mp));
            }
        };
        if (source.Category == Ff7BattleCommand.Summon)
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
            if (summon.RequireLearnedLimit || summon.Attacks.Any(attack => attack.SummonEffect?.Kind == GuardianEffectKind.Howl))
            {
                return Unavailable(ability.Name, 0, "This summon needs the FFVIII effect selection process.");
            }
            BattleGuestCommand[] steps = summon.Attacks.Select(attack => EightContact(kit, ability, attack)).ToArray();
            if (steps.FirstOrDefault(step => step.UnavailableReason != null) is { } failed)
            {
                return failed;
            }
            if (steps.Any(step => step.Attack.Cursor != steps[0].Attack.Cursor || step.Attack.TargetsDead != steps[0].Attack.TargetsDead || step.RequiresReach != steps[0].RequiresReach))
            {
                return Unavailable(ability.Name, 0, "The summon requires a second target selection.");
            }
            BattleGuestCommand invocation = summon.Mode == GuardianEffectMode.Random
                ? steps[0] with { SelectContact = random => steps[summon.SelectAttackIndex(0, random)] }
                : steps[0] with { FollowUps = steps[1..] };
            return Guardian(kit, ability.NativeAction, invocation, resources);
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
        CombatContact? contact = Ff8CombatActions.DescribeContact(spell, kit.Attack, kit.HasGunblade, ability.AbilityLevel ?? kit.Level, ability.DamagePercent, ability.GuardianForceDamageLimit);
        BattleGuestCommand command = Ff9BattleProfile.BindContact(ability.Name, 0, contact);
        if (contact is null || command.UnavailableReason != null)
        {
            return command;
        }
        BattleAttack attack = command.Attack;
        if (ability.Command is not (2 or 15))
        {
            attack = attack with { Category = (byte)(attack.Category & ~2) };
        }
        command = command with { Attack = attack, Contacts = spell.HitCount, RandomTarget = command.RandomTarget || (spell.TargetFlags & 2) != 0 };
        if (Ff8CombatActions.UsesWeapon(ability.Command))
        {
            BattleCondition blind = ability.Command == EngineGuardianAbilities.SightUnseeingCommand ? BattleCondition.Blind : 0;
            command = command with
            {
                CompletionHpCost = ability.Command == 28 ? NativeBattleOrdinaryCommandRules.DarksideCost : null,
                RequiredCondition = blind,
                ConsumedCondition = blind,
                ActivateLinks = _ => new BattleGuestLinks(ScaleDamage: amount => amount * Ff8CombatActions.WeaponMultiplier(ability.Command))
            };
        }
        return Present(command);
    }

    private BattleGuestCommand Present(BattleGuestCommand command)
    {
        if (command.UnavailableReason != null || Ff9BattleProfile.DescribeSpell(command.Attack, (uint)command.Statuses) is not { } effect)
        {
            return command;
        }
        var catalog = session.Catalog;
        BattleAttack? visual = catalog.Menus.SelectMany(menu => menu).Distinct()
            .SelectMany(id => catalog.Commands[id].Abilities).Distinct()
            .Select(id => catalog.Abilities[id])
            .Where(ability => ability.Program == command.Attack.Program && ability.AddedStatus < catalog.AddedStatuses.Length && Ff9BattleProfile.DescribeSpell(ability, catalog.AddedStatuses[ability.AddedStatus]) == effect)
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
        return Ff9BattleProfile.Unavailable(name, cost, reason);
    }

    internal static BattleGuestCommand Spell(string name, Ff7BattleDamageAction action, Ff7BattleAttack? record, ushort elements, byte flags, int cost)
    {
        return Ff9BattleProfile.BindContact(name, cost, Ff7BattleProfile.DescribeContact(action, record, elements, flags));
    }
}
