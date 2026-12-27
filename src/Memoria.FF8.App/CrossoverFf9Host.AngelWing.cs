using System.Collections.Immutable;
using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private BattleGuestCommand AngelWing(CrossoverFf8BattleKit kit, string name, BattleAssets assets)
    {
        var policy = appearance!.Ff8Host?.GameplayPolicy;
        AngelWingPolicy? tactics = policy?.AngelWingPolicy;
        AngelWingWeaponPolicy? weapons = policy?.AngelWingWeaponPolicy;
        NativeBattleDamageStages? stages = assets.NativeDamageStages;
        Dictionary<ushort, BattleNativeAction> spells = assets.NativeActions.Where(action => action.Command == 2).ToDictionary(action => action.ActionId);
        if (weapons != null && !weapons.CanSelectSpell(kit.Weapon, SupportedSpell))
        {
            return Unavailable(name, 0, "The equipped weapon has no supported Angel Wing spell table.");
        }

        BattleAttack activation = new(Ff9BattleProfile.Targets(new CombatTargeting(TargetScope.Self, true, false)), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        (ushort saved, uint battle) = CrossoverAngelWingRules.Immunity(tactics);
        return new BattleGuestCommand(name, activation, 0)
        {
            AutomaticTurn = Select,
            AutomaticImmunity = CrossoverFf9Affinity.FromEight(saved, battle)
        };

        BattleNativeAction? SupportedSpell(ushort id)
        {
            if (!spells.TryGetValue(id, out BattleNativeAction? action))
            {
                return null;
            }
            BattleGuestCommand spell = Bind(action);
            return spell.UnavailableReason == null && (tactics == null || spell.CanForecastMagic) ? action : null;
        }

        BattleGuestCommand Bind(BattleNativeAction action)
        {
            int multiplier = NativeBattleAngelWingRules.DamageMultiplier(action, stages, tactics == null || !Ff8CombatActions.IsHealing(action.AttackType)) ?? 1;
            return EightContact(CurrentKit(kit), CrossoverGuestAbilityCatalog.Choice(action, name, 1), action) with { DamageMultiplier = multiplier };
        }

        BattleGuestCommand? Select(BattleGuestSelection context)
        {
            if (tactics != null)
            {
                return SelectTactics(context, CurrentKit(kit), tactics, SupportedSpell, Bind);
            }
            byte? id = CrossoverAngelWingRules.SelectSpell(working!, CurrentKit(kit), weapons, SupportedSpell, () => checked((byte)context.RandomByte()));
            return id == null ? null : Bind(spells[id.Value]);
        }
    }

    private BattleGuestCommand? SelectTactics(BattleGuestSelection context, CrossoverFf8BattleKit kit, AngelWingPolicy policy, Func<ushort, BattleNativeAction?> read, Func<BattleNativeAction, BattleGuestCommand> bind)
    {
        ulong original = Ff8BattleProfile.Pack(kit.Statuses.Saved, kit.Statuses.Battle);
        ulong statuses = CrossoverFf9Affinity.TacticStatuses(context.Actor.Status, original) | 1UL << (int)NativeStatusId.AngelWing;
        CrossoverAngelWingTactics initial = Planner(context);
        ImmutableArray<CrossoverAngelWingCast> pending = initial.Plan(statuses);
        return Next(context, initial);

        BattleGuestCommand? Next(BattleGuestSelection selection, CrossoverAngelWingTactics? first = null)
        {
            if (pending.IsEmpty || selection.Actor.AutomaticAbility == null || (selection.Actor.Status & (uint)BattleCondition.Silence) != 0)
            {
                return null;
            }
            if ((first ?? Planner(selection)).Next(ref pending, first == null) is not { } cast || read(cast.Spell) is not { } action)
            {
                return null;
            }
            BattleGuestCommand next = At(bind(action), selection.Units.Single(unit => unit.Slot == cast.Anchor));
            return next with { NextContact = pending.IsEmpty ? null : current => Next(current) };
        }

        CrossoverAngelWingTactics Planner(BattleGuestSelection selection)
        {
            Dictionary<BattleNativeAction, BattleGuestCommand> bound = [];
            IEnumerable<int> anchors = selection.Units.OrderBy(unit => unit.IsPlayer).ThenBy(unit => unit.Slot).Select(unit => unit.Slot);
            return new(working!, kit.RecordRow, policy, read, anchors, Targets, Forecast, BattleGuestSelection.RandomShare);

            BattleGuestCommand Command(BattleNativeAction action)
            {
                if (!bound.TryGetValue(action, out BattleGuestCommand? command))
                {
                    command = bind(action);
                    bound.Add(action, command);
                }
                return command;
            }

            ushort Targets(BattleNativeAction action, int slot)
            {
                BattleUnit anchor = selection.Units.Single(unit => unit.Slot == slot);
                int targets = selection.Targets(At(Command(action), anchor));
                return (targets & anchor.Mask) == 0 ? (ushort)0 : checked((ushort)targets);
            }

            AngelWingRecipientScore Forecast(BattleNativeAction action, int slot, ushort targets)
            {
                BattleUnit unit = selection.Units.Single(candidate => candidate.Slot == slot);
                CombatForecast result = selection.Forecast(Command(action), unit, targets);
                CombatForecast source = result with { Added = CrossoverFf9Affinity.TacticStatuses(result.Added), Removed = CrossoverFf9Affinity.TacticStatuses(result.Removed) };
                return CrossoverAngelWingTactics.ScoreRecipient(action, policy, slot, unit.IsPlayer, unit.Hp, unit.MaxHp, source, Resistance);

                int Resistance(int bit)
                {
                    ulong status = 1UL << bit;
                    BattleCondition condition = CrossoverFf9Affinity.FromEight((ushort)status, (uint)(status >> 16));
                    return unit.Guest?.Resistances?.GetValueOrDefault(condition) ?? 0;
                }
            }
        }

        static BattleGuestCommand At(BattleGuestCommand command, BattleUnit anchor)
        {
            CombatTargeting targets = Ff9BattleProfile.Targets(command.Attack);
            if (targets.EitherSide)
            {
                targets = targets with { Allies = anchor.IsPlayer, EitherSide = false };
            }
            bool single = !command.RandomTarget && targets.Scope is TargetScope.Single or TargetScope.SelectableGroup;
            return command with
            {
                Attack = command.Attack with { Command = Ff9BattleProfile.Targets(targets) },
                SelectOwnTargets = true,
                CanTarget = unit => (!single || unit == anchor) && command.CanTarget?.Invoke(unit) != false
            };
        }
    }
}
