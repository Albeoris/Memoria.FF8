using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private CrossoverGuestItemInventory? shotItems;
    private long shotRequest;
    private long shotTick;

    private IEnumerable<BattleGuestCommand> Shots(string name, CrossoverFf8BattleKit kit, BattleAssets assets, Func<CrossoverNativeRenzokukenSelection?> read, Action<CrossoverNativeRenzokukenSelection> write)
    {
        shotItems ??= CrossoverGuestItemInventory.Begin(document!.Economy);
        GameplayTuning tuning = document!.Progression?.Rules.Preferences.Tuning ?? new();
        foreach (BattleNativeAction header in CrossoverGuestShot.Choices(assets.NativeActions, shotItems, limitLearning!.CurrentShot))
        {
            ushort id = header.ActionId;
            BattleNativeAction source = CrossoverGuestShot.Contact(assets.NativeActions, id);
            string label = header.Name ?? name;
            CrossoverGuestAbility ability = new(CrossoverGuestAbilityCatalog.Key(source.Command, id), source.Command, name, label, source, 1, null);
            BattleGuestCommand strike = EightContact(kit, ability, source) with { RequiresReach = false, SelectOwnTargets = true };
            byte Count() => CrossoverGuestShot.Count(shotItems, id);
            BattleAttack invocation = new(strike.Attack.Command, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            string? reason = limitLearning.ShotBefore == null ? "Shot requires the original source learned-ammunition flags." : strike.UnavailableReason;
            BattleGuestCommand start = new(label, invocation, 0, UnavailableReason: reason);
            yield return start with
            {
                Visible = () => read() is { Crisis: > 0 },
                Available = () => Count() > 0,
                MenuLabel = () => $"{name} · {label} ({Count()})",
                SelectContact = Begin
            };

            BattleGuestCommand? Begin(BattleGuestSelection context)
            {
                if (read() is not { Crisis: > 0 } ready || Count() == 0 || (context.Targets(strike) & context.Requested) == 0)
                {
                    return null;
                }
                short timer = CrossoverGuestShot.Timer(kit, tuning, ready.Crisis);
                return start with
                {
                    BeginInteraction = () =>
                    {
                        write(ready with { ReadyTick = null, Crisis = 0 });
                        return new ShotSeries(label, timer, strike, Count, Commit);
                    }
                };

                bool Commit()
                {
                    int targets = context.Targets(strike);
                    if (Count() == 0 || context.Units.FirstOrDefault(unit => !unit.IsPlayer && (unit.Mask & targets) != 0) is not { } target)
                    {
                        return false;
                    }
                    shotItems = CrossoverGuestShot.Consume(shotItems!, id, shotRequest, ++shotTick, context.Actor.Member!.Slot, target.Slot);
                    limitLearning = limitLearning!.Dispatch(source);
                    return true;
                }
            }
        }
    }

    internal sealed class ShotSeries(string name, short timer, BattleGuestCommand strike, Func<byte> count, Func<bool> commit) : IBattleGuestSeries, IBattleInteractionHints
    {
        private NativeBattleShotWidgetState widget = NativeBattleShotWidgetState.Register(timer).Advance(false, false, false, count()).Widget;
        private int elapsed;

        public IReadOnlyList<string> Hints(KeyboardInput keyboard)
        {
            string fire = AcceptsInput ? keyboard.BindingHint(ControlAction.Card) : "…";
            return [$"{fire}   {keyboard.BindingHint(ControlAction.Cancel)} ↩"];
        }

        public string Name => name;
        public string Value => $"{Math.Clamp(100 * widget.RemainingTimer / timer, 0, 100)}%   ×{count()}";
        public bool AcceptsInput => (widget.Phase == 5 || widget.Phase == 7 && widget.Rearmed) && count() > 0;
        public bool Warning => widget.Closing;
        public BattleGuestCommand? Selected { get; private set; }

        public bool Advance(int held, int pressed)
        {
            AdvanceWidget(pressed, AcceptsInput);
            return Selected != null || widget.Closed;
        }

        public void AdvanceDuringContact(int held, int pressed)
        {
            AdvanceWidget(pressed, false);
        }

        private void AdvanceWidget(int pressed, bool enabled)
        {
            int polls = checked((int)(Polls(elapsed + 1) - Polls(elapsed)));
            elapsed++;
            bool close = (pressed & Ff9Session.CancelButton) != 0;
            bool fire = enabled && (pressed & Ff9Session.SpecialButton) != 0;
            for (int i = 1; i <= polls && !widget.Closed; i++)
            {
                bool frame33 = i % BattlePresentationTiming.NativeUiServicePollsPerCallback == 0;
                NativeBattleShotWidgetStep step = CrossoverGuestShot.Poll(widget, frame33, count(), fire && i == 1, close && i == 1, commit);
                widget = step.Widget;
                if (step.Fired)
                {
                    Selected = strike;
                }
            }
        }

        public bool Resume(BattleGuestSelection context)
        {
            Selected = null;
            widget = widget.Rearm();
            return !widget.Closed && context.Targets(strike) != 0;
        }
    }
}
