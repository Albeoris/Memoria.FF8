using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private Action<BattleGuestSelection, int>? AddLimits(List<BattleGuestCommand> commands, CrossoverFf8BattleKit kit, BattleAssets assets, int scene)
    {
        if (kit.LoadoutLimitsDisabled)
        {
            return null;
        }
        CrossoverNativeRenzokukenSelection? selection = null;
        CrossoverNativeRenzokukenSelection? Read() => selection;
        void Write(CrossoverNativeRenzokukenSelection next) => selection = next;
        Dictionary<byte, BattleLimitFamily> interactive = kit.AssignedLimitFamilies
            .Where(entry => entry.Family is BattleLimitFamily.Renzokuken or BattleLimitFamily.Duel or BattleLimitFamily.Shot or BattleLimitFamily.Slot && kit.HasLimitFamily(entry.Family))
            .ToDictionary(entry => entry.Definition.Command, entry => entry.Family);
        GameplaySaveBattleFlags? saved = document!.Progression?.Story.BattleFlags;
        byte? flags = saved?.Value;
        int originalCount = commands.Count;
        for (byte level = 1; level <= 4; level++)
        {
            byte crisis = level;
            List<CrossoverGuestAbility> available = [];
            CrossoverGuestAbilityCatalog.AddLimits(available, assets.NativeActions, assets.ReadNativeCommand, kit, document!.Limits, crisis);
            if (kit.HasLimitFamily(BattleLimitFamily.Combine) || kit.HasLimitFamily(BattleLimitFamily.AngelWing))
            {
                flags ??= appearance!.Ff8!.ReadNewGameSavedBattleFlags().Value;
                CrossoverGuestAbilityCatalog.ExpandPartnerLimits(available, kit, document.Limits, crisis, flags.Value, saved?.KnownMask ?? byte.MaxValue, (family, id, choice) =>
                {
                    if (family == BattleLimitFamily.AngelWing)
                    {
                        return choice;
                    }
                    BattleNativeAction action = assets.NativeActions.Single(action => action.Command == choice.Command && action.ActionId == id && (action.CrisisLevel == null || action.CrisisLevel == crisis));
                    return choice with { NativeAction = action };
                });
            }
            foreach (CrossoverGuestAbility ability in available)
            {
                if (interactive.TryGetValue(ability.Command, out BattleLimitFamily family))
                {
                    if (level == 1)
                    {
                        commands.AddRange(family switch
                        {
                            BattleLimitFamily.Renzokuken => [Renzokuken(ability.Name, kit, assets, Read, Write)],
                            BattleLimitFamily.Duel => [Duel(ability.Name, kit, assets, Read, Write)],
                            BattleLimitFamily.Shot => Shots(ability.Name, kit, assets, Read, Write),
                            BattleLimitFamily.Slot => [Slots(ability.Name, kit, assets, Read, Write)],
                            _ => throw new InvalidOperationException()
                        });
                    }
                    continue;
                }
                if (ability.LimitFamily == BattleLimitFamily.AngelWing && ability.RuleUnsupportedReason == null)
                {
                    if (level == 1)
                    {
                        commands.Add(AngelWing(kit, ability.Name, assets) with { Visible = () => selection is { Crisis: > 0 } });
                    }
                    continue;
                }
                BattleGuestCommand command = EightAbility(kit, ability, assets);
                commands.Add(command with { Visible = () => selection?.Crisis == crisis && command.Visible?.Invoke() != false });
            }
        }
        return commands.Count == originalCount ? null : Ready;

        void Ready(BattleGuestSelection context, int frame)
        {
            BattleUnit actor = context.Actor;
            selection ??= CrossoverNativeRenzokukenSelection.Begin(context.RandomByte(), scene);
            CrossoverFf8BattleKit current = CurrentKit(kit);
            ulong original = Ff8BattleProfile.Pack(current.Statuses.Saved, current.Statuses.Battle);
            ulong status = Ff8BattleProfile.Conditions.Merge(original, Ff9BattleProfile.Conditions.Read(actor.Status), Ff9BattleProfile.Conditions.Supported);
            int dead = context.Units.Count(unit => unit.IsPlayer && unit.Active && !unit.Alive);
            byte level = CrossoverGuestAbilityCatalog.SelectLimitLevel(current, actor.Hp, actor.MaxHp, (byte)status, (uint)(status >> 8), dead, false, selection.Random, out NativeBattleRandomState random);
            selection = new(random, frame, level);
        }
    }

    private BattleGuestCommand Renzokuken(string name, CrossoverFf8BattleKit kit, BattleAssets assets, Func<CrossoverNativeRenzokukenSelection?> read, Action<CrossoverNativeRenzokukenSelection> write)
    {
        byte power = CrossoverNativeRenzokukenPlan.BasePower(kit);
        if (power == 0)
        {
            return Unavailable(name, 0, "The selected Limit has no character power.") with { Visible = () => read() is { Crisis: > 0 } };
        }
        IReadOnlyList<ushort> selectors = CrossoverNativeRenzokukenSelection.ReadDefaultTargetSelectors(assets);
        GameAssets game = appearance!.Ff8!;
        CombatContact contact = new(new(CombatOperation.Damage), new(TargetScope.Single, false, false), CrossoverNativeRenzokukenPlan.ContactPower(power, 0), 100)
        {
            Physical = true,
            AlwaysHits = true,
            RequiresReach = true
        };
        BattleGuestCommand start = Ff9BattleProfile.BindContact(name, 0, contact);
        Dictionary<ushort, BattleGuestCommand> finishers = assets.NativeActions.Where(attack => attack.Command == 249)
            .ToDictionary(attack => attack.ActionId, attack => EightContact(kit, CrossoverGuestAbilityCatalog.Choice(attack, "Limit", 1), attack));
        return start with
        {
            Visible = () => read() is { Crisis: > 0 },
            SelectContact = Begin
        };

        BattleGuestCommand? Begin(BattleGuestSelection context)
        {
            if (read() is not { Crisis: > 0 } ready)
            {
                return null;
            }
            CrossoverNativeRenzokukenSelection next = ready.Select(kit.FinisherFlags, selectors, out CrossoverNativeRenzokukenPlan plan);
            BattleGuestCommand? finish = null;
            if (plan.Finisher is byte selected)
            {
                if (!finishers.TryGetValue(selected, out finish) || finish.UnavailableReason != null)
                {
                    return null;
                }
                finish = finish with { SelectOwnTargets = true };
            }
            BattleNativeRenzokukenResource resource = game.ReadNativeRenzokukenResources().Single(entry => entry.MagicId == plan.Variant);
            BattleNativeRenzokukenBlock block = new(resource.ShowBar, resource.Segments, resource.Timeline);
            ushort options = document!.Limits.Options ?? game.ReadNewGameLimitProgress().Options978 ?? throw new InvalidDataException("The selected Limit requires its source input options.");
            BattleGunbladeMode mode = document.Progression?.Rules.Preferences.GunbladeMode ?? BattleGunbladeMode.Manual;
            uint publication = game.ReadNativeBattleGraphicsRules().UiPublicationDuration ?? throw new InvalidDataException("A Limit requires the source publication period.");
            return start with
            {
                BeginInteraction = () =>
                {
                    write(next);
                    return new LimitTrigger(name, context.Actor.Slot, power, block, publication, options, mode, ReadUiRandom(), random => uiRandom = random, finish);
                }
            };
        }
    }

    internal sealed class LimitTrigger : IBattleGuestInteraction
    {
        private readonly byte power;
        private readonly BattleModelRoster roster;
        private readonly uint publication;
        private readonly Action<NativeBattleUiRandomState> commit;
        private readonly BattleGuestCommand? finisher;
        private readonly List<short> hits = [];
        private CrossoverNativeRenzokukenTrigger input;
        private int elapsed;

        public LimitTrigger(string name, int slot, byte power, BattleNativeRenzokukenBlock block, uint publication, ushort options, BattleGunbladeMode mode, NativeBattleUiRandomState random, Action<NativeBattleUiRandomState> commit, BattleGuestCommand? finisher)
        {
            Name = name;
            this.power = power;
            this.publication = publication;
            this.commit = commit;
            this.finisher = finisher;
            BattlePartyActorModel owner = new(new($"party:{slot}"));
            roster = new([owner]);
            input = new CrossoverNativeRenzokukenTrigger(NativeBattleUiServices.Initialize(), options, random) { GunbladeMode = mode }.Register(owner, roster, block);
        }

        public string Name { get; }
        public string Value => input.Gauge is { } gauge ? $"{Math.Min(gauge.ContactIndex + 1, gauge.TotalContacts)}/{gauge.TotalContacts}" : string.Empty;
        public bool AcceptsInput => input.Gauge?.ShowTriggerPrompt == true;
        public bool Warning => false;

        public bool Advance(int held, int pressed)
        {
            if ((pressed & Ff9Session.SpecialButton) != 0)
            {
                input = input.Press();
            }
            int callbacks = checked((int)(Polls(elapsed + 1) - Polls(elapsed)) / BattlePresentationTiming.NativeUiServicePollsPerCallback);
            elapsed++;
            for (int i = 0; i < callbacks && input.Widget != null; i++)
            {
                (input, NativeBattleTriggerReceipt? receipt) = input.BeforeGraphics(roster);
                if (receipt != null)
                {
                    hits.Add(receipt.Timing);
                }
                (input, _) = input.AfterGraphics(roster, publication);
            }
            if (input.Widget != null)
            {
                return false;
            }
            commit(input.Random!);
            return true;
        }

        public BattleGuestCommand Resolve(BattleGuestCommand command)
        {
            if (input.Widget != null || hits.Count == 0)
            {
                throw new InvalidOperationException("The selected Limit requires its completed trigger receipts.");
            }
            return Strike(0);

            BattleGuestCommand Strike(int index)
            {
                byte adjusted = CrossoverNativeRenzokukenPlan.ContactPower(power, hits[index]);
                return command with
                {
                    Attack = command.Attack with { Power = adjusted },
                    BeginInteraction = null,
                    NextContact = _ => index + 1 < hits.Count ? Strike(index + 1) : finisher
                };
            }
        }
    }
}
