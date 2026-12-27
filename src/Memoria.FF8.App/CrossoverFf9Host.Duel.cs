using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private BattleGuestCommand Duel(string name, CrossoverFf8BattleKit kit, BattleAssets assets, Func<CrossoverNativeRenzokukenSelection?> read, Action<CrossoverNativeRenzokukenSelection> write)
    {
        bool Visible() => read() is { Crisis: > 0 };
        if (kit.LimitWeaponUnavailable(BattleLimitFamily.Duel) is { } reason)
        {
            return Unavailable(name, 0, reason) with { Visible = Visible };
        }
        BattleNativeLimitDefinition rules = kit.ReadLimitFamily(BattleLimitFamily.Duel)!;
        GameplayTuning tuning = document!.Progression?.Rules.Preferences.Tuning ?? new();
        ushort learned = document.Limits.DuelFlags;
        ushort options = document.Limits.Options ?? appearance!.Ff8!.ReadNewGameLimitProgress().Options978 ?? throw new InvalidDataException("Duel requires the source input options.");
        BattleNativeAction[] actions = assets.NativeActions.Where(action => action.Command is 241 or 239).ToArray();
        Dictionary<BattleNativeAction, BattleGuestCommand> commands = [];
        BattleGuestCommand Bind(BattleNativeAction action)
        {
            if (!commands.TryGetValue(action, out BattleGuestCommand? command))
            {
                command = EightContact(kit, CrossoverGuestAbilityCatalog.Choice(action, name, 1), action) with { SelectOwnTargets = true };
                commands.Add(action, command);
            }
            return command;
        }
        BattleGuestCommand Opening(byte id) => Bind(actions.Single(action => action.Command == 241 && action.ActionId == id));
        BattleGuestCommand initial = Opening(NativeBattleDuelRules.ActionId(rules, NativeBattleDuelRules.InitialMoveSet(rules, 1)));
        return initial with
        {
            Name = name,
            Visible = Visible,
            SelectContact = Begin
        };

        BattleGuestCommand? Begin(BattleGuestSelection context)
        {
            if (read() is not { Crisis: > 0 } ready)
            {
                return null;
            }
            BattleUnit? enemy = context.Units.FirstOrDefault(unit => !unit.IsPlayer && unit.Alive && (context.Requested & unit.Mask) != 0);
            if (enemy == null)
            {
                return null;
            }
            BattleTargetSelection selection = new BattleTargetSelection.Explicit([new BattleEnemyActorReference($"enemy:{enemy.Slot}")]);
            BattleNativeDuelState state = CrossoverGuestDuel.Start(kit, tuning, ready.Crisis, new(selection, BattleTargetEligibility.Living, false, BattleTargetReplacement.None), out byte opening);
            BattleGuestCommand first = Opening(opening);
            return first with
            {
                BeginInteraction = () => new DuelSeries(name, state, first, rules, actions, learned, options, tuning, Bind, Draw)
            };
        }

        ushort Draw()
        {
            uiRandom = ReadUiRandom().Draw(out ushort roll);
            return roll;
        }
    }

    internal sealed class DuelSeries(string name, BattleNativeDuelState initial, BattleGuestCommand opening, BattleNativeLimitDefinition rules, IReadOnlyList<BattleNativeAction> actions,
        ushort learned, ushort options, GameplayTuning tuning, Func<BattleNativeAction, BattleGuestCommand> bind, Func<ushort> draw) : IBattleGuestSeries, IBattleButtonSequence
    {
        private readonly Queue<(ushort Pulse, ushort Held)> pulses = new();
        private ushort buttons;
        private int elapsed;

        public string Name => name;
        public string Value => (NativeBattleDuelRules.DisplayHundredths(State.RemainingTimer) / 100m).ToString("0.00");
        public bool AcceptsInput => State is { Phase: BattleNativeDuelPhase.Ready, WidgetPhase: 4 } && (options & 2) == 0;
        public bool Warning { get; private set; }
        public BattleGuestCommand? Selected { get; private set; }
        internal BattleNativeDuelState State { get; private set; } = initial;
        internal IReadOnlyList<BattleNativeDuelChoice> Choices { get; private set; } = [];

        public void SampleButtons(KeyboardInput keyboard)
        {
            SetButtons(keyboard.HeldDuelButtons);
        }

        public IReadOnlyList<string> Hints(KeyboardInput keyboard)
        {
            return State.WidgetRevealQ12 == 0 ? [] : Choices.Where(choice => choice.Learned).Select(choice =>
            {
                string controls = string.Join(" ", choice.Buttons.Select(keyboard.DuelButtonBindingHint));
                return $"{choice.Name}  {controls}";
            }).ToArray();
        }

        internal void SetButtons(ushort held)
        {
            ushort pulse = (ushort)(held & ~buttons);
            buttons = held;
            if (AcceptsInput && pulse != 0)
            {
                pulses.Enqueue((pulse, held));
            }
        }

        public bool Advance(int held, int pressed)
        {
            if (State.Phase == BattleNativeDuelPhase.Opening)
            {
                Selected = opening;
                return true;
            }
            int polls = checked((int)(Polls(elapsed + 1) - Polls(elapsed)));
            elapsed++;
            for (int i = 1; i <= polls && !State.WidgetClosed; i++)
            {
                (ushort pulse, ushort down) = pulses.TryDequeue(out var pending) ? pending : ((ushort)0, buttons);
                bool frame33 = i % BattlePresentationTiming.NativeUiServicePollsPerCallback == 0;
                BattleNativeDuelState next = CrossoverGuestDuel.Advance(State, frame33, pulse, down, options, tuning, Choices, draw, out BattleNativeDuelChoice? choice, out _);
                if (choice != null)
                {
                    BattleGuestCommand command = bind(CrossoverGuestDuel.Action(actions, choice));
                    Warning = command.UnavailableReason != null;
                    if (Warning)
                    {
                        State = CrossoverGuestDuel.Reopen(State, next);
                        continue;
                    }
                    State = next;
                    Selected = command;
                    return true;
                }
                State = next;
            }
            return State.WidgetClosed;
        }

        public bool Resume(BattleGuestSelection context)
        {
            Selected = null;
            pulses.Clear();
            if (State.Phase == BattleNativeDuelPhase.Finisher || (context.Targets(opening) & context.Requested) == 0)
            {
                return false;
            }
            State = NativeBattleDuelRules.AcknowledgeWidgetReady(State);
            Choices = NativeBattleDuelRules.Choices(rules, State.MoveSetId, learned, actions);
            return true;
        }
    }
}
