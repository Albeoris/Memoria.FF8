using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private CrossoverGuestLimitLearningSettlement? limitLearning;
    private NativeGlobalRandomState? slotsGlobal;

    private BattleGuestCommand Slots(string name, CrossoverFf8BattleKit kit, BattleAssets assets, Func<CrossoverNativeRenzokukenSelection?> read, Action<CrossoverNativeRenzokukenSelection> write)
    {
        BattleNativeLimitDefinition rules = kit.ReadLimitFamily(BattleLimitFamily.Slot)!;
        GameplayPreferences preferences = document!.Progression?.Rules.Preferences ?? new();
        if (preferences.SelphieCardSlots && slotsGlobal == null)
        {
            return Unavailable(name, 0, "The suspended game has no global RNG for a card deal.") with { Visible = () => read() is { Crisis: > 0 } };
        }
        Dictionary<ushort, BattleNativeAction> spells = assets.NativeActions.Where(action => action.Command == rules.Command).ToDictionary(action => action.ActionId);
        BattleAttack invocation = new(Ff9BattleProfile.Targets(new CombatTargeting(TargetScope.Self, true, false)), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        BattleGuestCommand start = new(name, invocation, 0);
        return start with
        {
            Visible = () => read() is { Crisis: > 0 },
            SelectContact = context => start with
            {
                BeginInteraction = () => Begin(context)
            }
        };

        SlotChoice Begin(BattleGuestSelection context)
        {
            CrossoverNativeRenzokukenSelection selection = read()!;
            BattleNativeSlotsDeal? deal = null;
            if (preferences.SelphieCardSlots)
            {
                deal = CrossoverGuestSlots.Deal(context.Actor.Slot, kit, selection.Crisis, preferences.Tuning.Slots, selection.Random, slotsGlobal!, out NativeBattleRandomState next, out NativeGlobalRandomState global);
                slotsGlobal = global;
                selection = selection with { Random = next };
                write(selection);
            }
            return new SlotChoice(name, context, kit, preferences.Tuning.Slots, selection, write, spells, Bind, Learn, deal);
        }

        BattleGuestCommand Bind(BattleNativeAction action)
        {
            CrossoverGuestAbility ability = CrossoverGuestAbilityCatalog.Choice(action, name, 1);
            if (NativeBattleLimitLearningRules.SlotsMask(action) != 0 && limitLearning?.SlotsBefore == null)
            {
                return Unavailable(ability.Name, 0, "The suspended character has no learned magic record.");
            }
            return EightContact(kit, ability, action);
        }

        void Learn(BattleNativeAction action)
        {
            limitLearning = limitLearning!.Dispatch(action);
        }
    }

    internal sealed class SlotChoice : IBattleGuestChoice
    {
        private readonly BattleGuestSelection context;
        private readonly CrossoverFf8BattleKit kit;
        private readonly NativeSlotsPolicy? policy;
        private readonly Action<CrossoverNativeRenzokukenSelection> write;
        private readonly IReadOnlyDictionary<ushort, BattleNativeAction> spells;
        private readonly Func<BattleNativeAction, BattleGuestCommand> bind;
        private readonly Action<BattleNativeAction> learn;
        private CrossoverNativeRenzokukenSelection selection;
        private BattleGuestCommand? option;
        private BattleNativeAction? action;

        internal SlotChoice(string name, BattleGuestSelection context, CrossoverFf8BattleKit kit, NativeSlotsPolicy? policy, CrossoverNativeRenzokukenSelection selection, Action<CrossoverNativeRenzokukenSelection> write,
            IReadOnlyDictionary<ushort, BattleNativeAction> spells, Func<BattleNativeAction, BattleGuestCommand> bind, Action<BattleNativeAction> learn, BattleNativeSlotsDeal? deal)
        {
            Name = name;
            this.context = context;
            this.kit = kit;
            Deal = deal;
            this.policy = policy;
            this.selection = selection;
            this.write = write;
            this.spells = spells;
            this.bind = bind;
            this.learn = learn;
            Roll();
        }

        public string Name { get; }
        public BattleNativeSlotsDeal? Deal { get; private set; }
        public int Index { get; private set; }
        public bool CanCycle => Deal?.SelectedIndex == null;
        private bool Hidden => Deal is { SelectedIndex: null } cards && (cards.RevealMask & (1 << Index)) == 0;
        public string Value
        {
            get
            {
                string position = Deal == null ? "" : $"{Index + 1}/{Deal.Candidates.Length} ";
                return Hidden ? $"{position}????" : $"{position}{action?.Name ?? "?"} ×{Current.Repetitions}{(AcceptsInput ? "" : " (Unavailable)")}";
            }
        }
        public bool AcceptsInput => Hidden || option != null;
        public bool Warning => !AcceptsInput;
        public BattleGuestCommand? Selected { get; private set; }
        public BattleNativeSlotsRoll Current { get; private set; } = null!;

        private void Roll()
        {
            if (Deal != null)
            {
                Current = Deal.Candidates[Index];
            }
            else
            {
                NativeBattleRandomState random = selection.Random;
                Current = CrossoverGuestSlots.Roll(kit, selection.Crisis, policy, ref random);
                selection = selection with { Random = random };
                write(selection);
            }
            option = null;
            if (!spells.TryGetValue(Current.MagicId, out action))
            {
                return;
            }
            BattleGuestCommand candidate = bind(action);
            if (candidate.UnavailableReason != null)
            {
                return;
            }
            bool revive = (action.TargetFlags & 1) != 0;
            candidate = candidate with
            {
                SelectOwnTargets = true,
                CanTarget = unit => revive ? !unit.Alive && unit.IsPlayer || (unit.Status & (uint)BattleCondition.Zombie) != 0 : (unit.Status & (uint)BattleCondition.Petrify) == 0
            };
            // A preview must not consume the random target draw.
            if (context.Targets(candidate) != 0)
            {
                option = candidate with { PickSingle = Choose };
            }
        }

        public bool Advance(int held, int pressed)
        {
            if ((pressed & Ff9Session.CancelButton) != 0)
            {
                return true;
            }
            if (CanCycle && (pressed & Ff9Session.SpecialButton) != 0)
            {
                if (Deal != null)
                {
                    Index = (Index + 1) % Deal.Candidates.Length;
                }
                Roll();
                return false;
            }
            if ((pressed & Ff9Session.ConfirmButton) != 0 && Deal is { SelectedIndex: null } cards && AcceptsInput)
            {
                Deal = cards with { SelectedIndex = Index };
                return false;
            }
            if ((pressed & Ff9Session.ConfirmButton) == 0 || option == null)
            {
                return false;
            }
            selection = selection with { ReadyTick = null, Crisis = 0 };
            write(selection);
            learn(action!);
            Selected = Repetition(Current.Repetitions);
            return true;
        }

        private BattleGuestCommand Repetition(int remaining)
        {
            return option! with { NextContact = remaining > 1 ? _ => Repetition(remaining - 1) : null };
        }

        private BattleUnit Choose(IReadOnlyList<BattleUnit> candidates)
        {
            selection = selection with { Random = selection.Random.Draw(out byte roll) };
            write(selection);
            BattleNativeAction spell = action!;
            bool enemy = (spell.TargetFlags & 0x40) != 0;
            return NativeBattleSlotsRules.SelectPriorityTarget(spell, enemy, candidates[roll % candidates.Count], candidates,
                unit => (unit.Elements.Absorb & option!.Attack.Element) != 0,
                Priority, unit => unit.Hp, unit => unit.Slot);

            int Priority(BattleUnit unit)
            {
                ulong status = Ff8BattleProfile.Conditions.Write(Ff9BattleProfile.Conditions.Read(unit.Status));
                return NativeBattleSlotsRules.StatusPriority(spell, enemy, (byte)status, (uint)(status >> 8), (saved, battle) => ((uint)CrossoverFf9Affinity.FromEight(saved, battle) & ~unit.ImmuneStatuses) != 0);
            }
        }
    }
}
