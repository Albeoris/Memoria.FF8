using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    private GameplaySaveLimitProgress? originLimitProgress;
    private readonly CrossoverGuestAbilityCatalogCache abilityCatalog;
    private IReadOnlyList<CrossoverGuestAbility>? menuCatalog;
    private CrossoverGuestItemInventory? menuItems;
    private NativeBattleGil? menuGil;
    private ImmutableArray<CrossoverGuestDrawSource> menuDrawSources;
    private bool menuLimitReady;
    private ushort menuPresentationReady;
    private ushort menuSceneParticipants;
    private long capabilityVersion;
    private long menuCapabilityVersion;
    private CrossoverGuestGuardianProgress? menuGuardianProgress;
    private (int Caster, ushort Ability)? menuGuardianCharge;
    private object? menuState;
    private readonly Dictionary<CapabilityKey, string?> abilityCapabilities = [];

    internal readonly record struct CapabilityKey(ushort Ability, int Target, ushort Targets, ushort SceneParticipants, bool Geometry, ushort PresentTargets, ulong Statuses0To3, ulong Statuses4To7, ulong Statuses8To9, GuardianEffect? SummonEffect = null);

    public void BindLimitProgress(GameplaySaveLimitProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        progress.Validate();
        originLimitProgress = progress;
        encounter.LimitLearning = encounter.LimitLearning.Bind(sourceShotFlags, progress.SpecialMagicFlags);
    }

    private IReadOnlyList<CrossoverGuestAbility> ReadNativeAbilities() => ApplyFamilyPresentationAvailability(abilityCatalog.Read(encounter.Working, kit, originLimitProgress, limitSelection?.Crisis ?? 0));

    public string? PlayerAttackUnsupportedReason => kit.AttackLoadoutUnsupportedReason;
    public ushort? PlayerAttackTheftLevel => !kit.Commands.IsDefaultOrEmpty && kit.Commands[0] == 12 ? checked((ushort)kit.Level) : null;

    internal IReadOnlyList<BattleNativeCommandBinding> ReadEquippedBattleCommands()
    {
        return kit.Commands.Where(command => command != 0).Distinct().Select(assets.ReadNativeCommand)
            .Select(binding => binding.Command == 2 && BloodMagicEquipped ? binding with { Name = encounter.Working.MenuDefinitions.Extensions.Single(extension => extension.Id == EngineGuardianAbilities.BloodMagic).Name! } : binding).ToArray();
    }

    private IReadOnlyList<CrossoverGuestAbility> ReadOriginAbilities()
    {
        IReadOnlyList<CrossoverGuestAbility> choices = ProcessAbilities(ReadIntegratedAbilities(ReadNativeAbilities()));
        if (GuardianCharge is { Queued: true } charge)
        {
            GuardianAttackSelection selection = new(charge.AttackIndex, charge.Howl);
            choices = choices.Select(choice => choice.Key == charge.Ability && choice.GuardianSummon is { } summon ? choice with { NativeAction = selection.Resolve(summon) } : choice).ToArray();
        }
        if (SelectedContinuationAbility is { } continuation)
        {
            choices = choices.Append(continuation).ToArray();
        }
        if (host.GuestMagicPrepaidAbility(ActorSlot) is ushort prepaid)
        {
            CrossoverGuestAbility? choice = choices.SingleOrDefault(entry => entry.Key == prepaid);
            if (choice is null)
            {
                BattleNativeAction action = kit.Spells.Single(entry => entry.ActionId == prepaid);
                return choices.Append(new(prepaid, 2, "Magic", action.Name!, action, 1, null)).ToArray();
            }
            if (choice.Stock == 0 || choice.RuleUnsupportedReason is not null)
            {
                return choices.Select(entry => entry.Key == prepaid ? entry with { Stock = 1, RuleUnsupportedReason = null } : entry).ToArray();
            }
        }
        return choices;
    }

    public object CommandMenuState
    {
        get
        {
            IReadOnlyList<CrossoverGuestAbility> catalog = ReadNativeAbilities();
            bool ready = LimitReady;
            ushort sceneParticipants = ReadSceneParticipantMask();
            ushort presentationReady = 0;
            if (attack.Visual is not null)
            {
                foreach (var actor in host.Actors)
                {
                    if (host.IsActorPresentationReady(actor.Actor.Slot))
                    {
                        presentationReady |= (ushort)(1 << actor.Actor.Slot);
                    }
                }
            }
            (int Caster, ushort Ability)? charging = encounter.GuardianCharge is { } charge ? (charge.Caster, charge.Ability) : null;
            if (menuState is null || !ReferenceEquals(menuCatalog, catalog) || !ReferenceEquals(menuItems, encounter.Items) || menuGil != encounter.CurrentGil || menuDrawSources != encounter.ConsumedDrawSources || menuLimitReady != ready || menuPresentationReady != presentationReady || menuSceneParticipants != sceneParticipants || menuCapabilityVersion != capabilityVersion || !ReferenceEquals(menuGuardianProgress, encounter.GuardianProgress) || menuGuardianCharge != charging)
            {
                menuCatalog = catalog;
                menuItems = encounter.Items;
                menuGil = encounter.CurrentGil;
                menuDrawSources = encounter.ConsumedDrawSources;
                menuLimitReady = ready;
                menuPresentationReady = presentationReady;
                menuSceneParticipants = sceneParticipants;
                menuCapabilityVersion = capabilityVersion;
                menuGuardianProgress = encounter.GuardianProgress;
                menuGuardianCharge = charging;
                menuState = new object();
            }
            return menuState;
        }
    }

    private BattleNativeAction NativeAbility(ushort ability) => ReadAngeloSupportAbility(ability)?.NativeAction ?? ReadOriginAbilities().SingleOrDefault(choice => choice.Key == ability)?.NativeAction ?? throw new InvalidOperationException("The selected ability is not available in the original guest's current command state.");

    internal (ushort Elements, uint Statuses) ReadResistanceProfile(Ff7BattleCommandOption option, BattleSmartAttackPreview? smartPreview)
    {
        Ff7BattleGuestPhysicalHit hit;
        if (option.Command == Ff7BattleCommand.Attack && smartPreview is not { Ability: BattleAbility.Magic or BattleAbility.Draw })
        {
            hit = CrossoverGunbladeHostAttack.ProjectContact(kit, 0);
        }
        else
        {
            BattleNativeAction? action = option.Command switch
            {
                Ff7BattleCommand.Attack when smartPreview is { Ability: BattleAbility.Magic or BattleAbility.Draw } preview => kit.Spells.FirstOrDefault(spell => spell.ActionId == preview.ActionId),
                Ff7BattleCommand.Magic or Ff7BattleCommand.Summon => ReadOriginAbilities().FirstOrDefault(choice => choice.Key == option.Argument)?.NativeAction,
                _ => null
            };
            if (action is null || CrossoverBattleAbilityRules.UnsupportedReason(action) is not null)
            {
                return default;
            }
            hit = DescribeOriginAction(action);
        }

        if (hit.Attack.Healing)
        {
            return default;
        }
        ushort elements = hit.Attack.IgnoreNativeAffinity || hit.ElementPercent == 0 ? (ushort)0 : hit.Elements;
        uint statuses = Ff7NativeBattleStatuses.ReadRecordMode(hit.StatusRecord) == 0 ? Ff7NativeBattleStatuses.ReadRecordMask(hit.StatusRecord) : 0;
        return (elements, statuses & ~Ff7NativeBattleStatuses.BeneficialDispelMask);
    }

    internal string? AbilityTargetUnsupportedReason(ushort ability, int target)
    {
        CrossoverGuestAbility? choice = ReadOriginAbilities().SingleOrDefault(choice => choice.Key == ability);
        if (choice is null)
        {
            return "The original ability is not available.";
        }
        if (IsSelectedContinuationTarget(ability, target))
        {
            return null;
        }
        return choice.NativeAction is { TargetFlags: byte flags } action && TargetSelectionUnsupportedReason(flags, target, AllowsPetrifiedTarget(action)) is { } reason ? reason : AbilityUnsupportedReason(choice, target);
    }

    public string? PrepareMagicUnsupportedReason(Ff7BattleGuestPhysicalHit prepared) => PreparedAbilityUnsupportedReason(prepared, false);
    public string? PrepareItemUnsupportedReason(Ff7BattleGuestPhysicalHit prepared) => PreparedAbilityUnsupportedReason(prepared, true);

    private string? PreparedAbilityUnsupportedReason(Ff7BattleGuestPhysicalHit prepared, bool item)
    {
        Ff7BattleGuestPreparedContact receipt = prepared.PreparedContact ?? throw new InvalidDataException("The native action requires its prepared host contact.");
        BattleNativeAction original = item ? OriginalItem(receipt.Invocation.GuestAbility) : NativeAbility(receipt.Invocation.GuestAbility);
        if (SourceStatusTargetUnsupportedReason(original, receipt.Invocation.TargetSlot) is { } unsupported)
        {
            return unsupported;
        }
        if (UsesOrdinaryPresentationBridge(original))
        {
            return null;
        }
        NativeBattleContactHalf contact = PreparedPresentationContact(original, receipt, ReadPresentationOwner(receipt.Invocation.TargetSlot));
        string? reason = ProbeAbility(original, receipt.Invocation.TargetSlot, contact);
        RecordPreparedRejection(original, receipt.Invocation, item, reason);
        return reason;
    }

    internal static NativeBattleContactHalf PreparedPresentationContact(BattleNativeAction original, Ff7BattleGuestPreparedContact receipt, BattleModelOwner owner)
    {
        byte flags = PreparedContactFlags(original, receipt);
        byte healing = receipt.Receipt.Damage.Damage < 0 ? (byte)1 : (byte)0;
        NativeBattleContactPresentation presentation = NativeBattleContactPresentations.Complete(original.DamagePresentation, flags, healing, original.AttackType, false);
        bool split = original.SplitOnDefeat && owner.Side == BattleSide.Enemies && receipt.TargetBefore.Hp != 0 &&
            receipt.Receipt is { Damage: { Missed: false, Damage: > 0 }, Target.Hp: 0 };
        return NativeBattleContactHalf.FromScratch(owner, presentation.Sequence, presentation.Flags2, presentation.HitFlags3, (ushort)(receipt.Receipt.Target.Statuses & 1), Math.Abs(receipt.Receipt.Damage.Damage), 0) with { SplitOnImpact = split };
    }

    private void RecordPreparedRejection(BattleNativeAction original, Ff7BattleGuestInvocation invocation, bool item, string? reason)
    {
        if (reason is not null)
        {
            ushort key = item ? CrossoverGuestAbilityCatalog.Key(4, original.ActionId) : invocation.GuestAbility;
            abilityCapabilities[AbilityCapabilityKey(key, invocation.TargetSlot, AbilityTargetMask(original, invocation.TargetSlot), original.SummonEffect)] = reason;
            capabilityVersion++;
        }
    }

    public IReadOnlyList<Ff7BattleGuestAbility> Abilities => ReadAbilities(autoPlay: false);

    public IReadOnlyList<Ff7BattleGuestAbility> ReadAutoPlayAbilities() => ReadAbilities(autoPlay: true);

    public Ff7BattleGuestAbility? ReadAbility(Ff7BattleCommand command, ushort ability)
    {
        if (command == Ff7BattleCommand.Magic && ReadAngeloSupportAbility(ability) is { } support)
        {
            return new(command, ability, support.Name, CrossoverBattleAbilityRules.HostTargetFlags(support.NativeAction!.TargetFlags ?? 0x19), 1)
            {
                RequiresMagic = false,
                CanTargetDead = ability is 0xF00D or 0xF5FF,
                AllTargets = support.Command == 245 || ability == 0xF5FF
            };
        }
        Ff7BattleGuestAbility? result = null;
        IReadOnlyList<CrossoverGuestAbility> choices = ReadOriginAbilities();
        for (int index = 0; index < choices.Count; index++)
        {
            CrossoverGuestAbility choice = choices[index];
            if (command == Ff7BattleCommand.Magic ? choice.Key != ability : command != Ff7BattleCommand.Limit || ability != 0 || choice.Command != 5 || choice.NativeAction is not null)
            {
                continue;
            }

            Ff7BattleGuestAbility projected = ProjectAbility(choice);
            if (projected.Command == command && projected.Ability == ability)
            {
                if (result is not null)
                {
                    throw new InvalidOperationException("The selected source ability has multiple command rows.");
                }
                result = projected;
            }
        }
        return result;
    }

    private IReadOnlyList<Ff7BattleGuestAbility> ReadAbilities(bool autoPlay)
    {
        List<Ff7BattleGuestAbility> result = [];
        foreach (CrossoverGuestAbility choice in ReadOriginAbilities())
        {
            if (autoPlay && !(choice.Command == 5 && choice.NativeAction is null && LimitReady))
            {
                if (IsProcessInvocation(choice.Key) || IsTargetOperation(choice.Key) || choice.RuleUnsupportedReason is not null || choice.NativeAction is not { } action)
                {
                    continue;
                }
                BattleNativeAction mechanics = ProcessActive ? action with { Statuses1 = action.Statuses1 & ~0x2000000u } : action;
                if (CrossoverBattleAbilityRules.UnsupportedReason(mechanics) is not null || TargetingUnsupportedReason(action) is not null)
                {
                    continue;
                }
                Ff7BattleGuestPhysicalHit description = DescribeMagic(choice.Key);
                if (Ff7BattleSession.ClassifyRecovery(description.Attack, description.StatusRecord) == Ff7BattleRecoveryKind.None)
                {
                    continue;
                }
            }
            result.Add(ProjectAbility(choice));
        }
        return result;
    }

    private Ff7BattleGuestAbility ProjectAbility(CrossoverGuestAbility choice)
    {
        if (IsGuardianForceAbility(choice.Key))
        {
            choice = choice with { Stock = encounter.GuardianProgress.GuardianHp(encounter.Working, GuardianId(choice.Key)), RuleUnsupportedReason = GuardianUnavailableReason(choice.Key, choice.GuardianSummon) ?? choice.RuleUnsupportedReason };
        }
        if (IsProcessInvocation(choice.Key))
        {
            return new(Ff7BattleCommand.Magic, choice.Key, choice.Name, StartsLimitSelectionWithoutTarget(choice.Key) ? (byte)0x10 : (byte)0x12, 1, ProcessInvocationUnsupportedReason(choice)) { Category = choice.Category, RequiresMagic = false };
        }
        if (ProcessActive && processAction is { } activeProcess && ProcessKey(activeProcess) == choice.Key)
        {
            byte processFlags = activeProcess.TargetFlags.GetValueOrDefault();
            return new(Ff7BattleCommand.Magic, choice.Key, choice.Name, CrossoverBattleAbilityRules.HostTargetFlags(processFlags), 1) { Category = "Limit", RequiresMagic = false, SelfTargetOnly = NativeBattleLimitRules.IsFixedAllyTarget(processFlags), AllTargets = (processFlags & 0x30) == 0x20 };
        }
        if (IsTargetOperation(choice.Key))
        {
            bool available = host.Actors.Any(actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints > 0 && OperationAvailable(choice.Key, actor.Actor.Slot));
            string? operationReason = choice.RuleUnsupportedReason ?? (available ? null : "No compatible enemy is available.");
            bool magic = !IsMonsterOperation(choice.Key) && !IsTaunt(choice.Key);
            return new(Ff7BattleCommand.Magic, choice.Key, choice.Name, 0x12, choice.Stock, operationReason) { Category = choice.Category, RequiresMagic = magic, CanInspectPetrifiedTarget = magic, MagicStockCapacity = choice.MagicStockCapacity };
        }
        if (choice.Command == 5 && choice.NativeAction is null && LimitReady)
        {
            string?[] refusals = host.Actors.Where(actor => actor.Actor.Slot >= 4 && (actor.Actor.Conditions & 8) != 0 && Ff7GuestBattleStatuses.IsLivingTarget(actor.Actor, allowsPetrify: false))
                .Select(actor => LimitTargetUnsupportedReason(host.GuestAbilityTarget(actor.Actor.Slot))).ToArray();
            bool usable = refusals.Any(reason => reason is null);
            bool checking = !usable && refusals.Contains(CapabilityPreparing);
            string? refusal = usable || checking ? null : refusals.FirstOrDefault() ?? "No valid target is available for this ability.";
            return new(Ff7BattleCommand.Limit, 0, choice.Name, 0x12, UnsupportedReason: refusal) { Category = choice.Category, RequiresMagic = false, CapabilityPending = checking };
        }
        byte flags = choice.NativeAction?.TargetFlags ?? 0;
        bool curesPetrify = choice.NativeAction is { } source && CrossoverBattleAbilityRules.CuresPetrify(source);
        bool includesPetrifiedGroupTargets = choice.NativeAction is { } group && IncludesPetrifiedGroupTargets(group);
        bool allowsPetrify = curesPetrify || includesPetrifiedGroupTargets;
        string? reason = choice.RuleUnsupportedReason ?? (choice.NativeAction is { } original ? CrossoverBattleAbilityRules.UnsupportedReason(original) ?? TargetingUnsupportedReason(original) : "This ability requires its native command selection process.");
        bool pending = false;
        if (reason is null)
        {
            string? lastReason = null;
            bool supported = false;
            IReadOnlyList<Ff7BattleActorState> targets = host.Actors;
            for (int index = 0; index < targets.Count; index++)
            {
                Ff7BattleActorState target = targets[index];
                int slot = target.Actor.Slot;
                if (!AbilityTargetIsLegal(flags, target.Actor, host.GetOriginSavedStatuses(slot), allowsPetrify) || TargetSelectionUnsupportedReason(flags, target, allowsPetrify) is not null)
                {
                    continue;
                }
                string? capability = AbilityUnsupportedReason(choice, slot);
                if (capability is null)
                {
                    supported = true;
                    break;
                }
                if (capability == CapabilityPreparing)
                {
                    pending = true;
                }
                else
                {
                    lastReason = capability;
                }
            }
            pending &= !supported;
            reason = supported || pending ? null : lastReason ?? "No valid target is available for this ability.";
        }
        byte hostFlags = CrossoverBattleAbilityRules.HostTargetFlags(flags);
        return new(Ff7BattleCommand.Magic, choice.Key, choice.Name, hostFlags, choice.Stock, reason) { Category = choice.Category, RequiresMagic = choice.Command is 2 or 15 || IsDrawCast(choice.Key), CanTargetDead = (flags & 1) != 0, CuresPetrify = curesPetrify, IncludesPetrifiedGroupTargets = includesPetrifiedGroupTargets, SelfTargetOnly = NativeBattleLimitRules.IsFixedAllyTarget(flags), AllTargets = (flags & 0x30) == 0x20, CapabilityPending = pending, MagicStockCapacity = choice.MagicStockCapacity };
    }

    public string? TargetUnsupportedReason(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target)
    {
        return TargetUnsupportedReason(command, ability, target, prioritize: false);
    }

    public void PrioritizeTargetCapability(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target)
    {
        _ = TargetUnsupportedReason(command, ability, target, prioritize: true);
    }

    public bool IsTargetCapabilityPending(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target)
    {
        return TargetUnsupportedReason(command, ability, target, prioritize: false) == CapabilityPreparing;
    }

    private string? TargetUnsupportedReason(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target, bool prioritize)
    {
        if (command == Ff7BattleCommand.Magic && ReadAngeloSupportAbility(ability) is { } support)
        {
            bool enemy = support.Command == 245 || ability == 0xF00B;
            bool valid = enemy ? target.Slot >= 4 && Ff7GuestBattleStatuses.IsLivingTarget(target.Actor, allowsPetrify: false) :
                target.Slot < 3 && (target.Actor.HitPoints == 0) == (ability is 0xF00D or 0xF5FF);
            return valid ? null : "The target is no longer available for automatic support.";
        }
        if (command == Ff7BattleCommand.Magic && IsProcessInvocation(ability))
        {
            return ProcessInvocationTargetIsLegal(ability, target.Slot) ? null : "This native Limit selects its own targets.";
        }
        if (command == Ff7BattleCommand.Magic && IsTargetOperation(ability))
        {
            return OperationAvailable(ability, target.Slot) ? null : "The selected operation is unavailable for this target.";
        }
        if (command == Ff7BattleCommand.Limit)
        {
            return ability == 0 ? LimitTargetUnsupportedReason(target, prioritize) : "The selected native Limit process cannot target this actor.";
        }
        CrossoverGuestAbility? choice = ReadOriginAbilities().SingleOrDefault(choice => choice.Key == ability);
        if (choice?.NativeAction is not { TargetFlags: byte flags } action)
        {
            return "The original ability has no target selection contract.";
        }
        if (TargetSelectionUnsupportedReason(flags, target.Slot, AllowsPetrifiedTarget(action)) is { } reason)
        {
            return reason;
        }
        return AbilityUnsupportedReason(choice, target.Slot, prioritize);
    }

    public bool SupportsAbility(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target)
    {
        if (command == Ff7BattleCommand.Magic && IsProcessInvocation(ability))
        {
            return ProcessInvocationTargetIsLegal(ability, target.Slot) && ProcessInvocationUnsupportedReason(ReadOriginAbilities().Single(choice => choice.Key == ability)) is null;
        }
        if (command == Ff7BattleCommand.Magic && IsTargetOperation(ability))
        {
            return OperationAvailable(ability, target.Slot);
        }
        if (command == Ff7BattleCommand.Magic && IsPresentationOnly(ability))
        {
            return true;
        }
        if (command == Ff7BattleCommand.Limit)
        {
            return ability == 0 && LimitReady && SupportsLimit(target);
        }
        CrossoverGuestAbility? choice = ReadOriginAbilities().SingleOrDefault(choice => choice.Key == ability);
        return command == Ff7BattleCommand.Magic && choice?.NativeAction is { TargetFlags: byte flags } action && (IsSelectedContinuationTarget(ability, target.Slot) || CanSelectTarget(flags, target.Slot, AllowsPetrifiedTarget(action)) && AbilityUnsupportedReason(choice, target.Slot) is null);
    }

    private bool AllowsPetrifiedTarget(BattleNativeAction action) => CrossoverBattleAbilityRules.CuresPetrify(action) || IncludesPetrifiedGroupTargets(action);

    private bool IncludesPetrifiedGroupTargets(BattleNativeAction action)
    {
        return !ProcessActive && action is { Command: 2, PresentationInvocation: null, AttackType: 2, Power: > 0, HitCount: 1, Statuses0: 0, Statuses1: 0, TargetFlags: byte flags } && (flags & 0x13) == 0 &&
            (host.GetOriginBattleStatuses(ActorSlot) & Ff7GuestBattleStatuses.OriginMulticast) == 0;
    }

    private bool CanSelectTarget(byte flags, int target, bool allowsPetrify) => TargetSelectionUnsupportedReason(flags, target, allowsPetrify) is null;

    private string? TargetSelectionUnsupportedReason(byte flags, int target, bool allowsPetrify)
    {
        Ff7BattleActorState? selected = null;
        if (target is >= 0 and not 3 and <= 9)
        {
            IReadOnlyList<Ff7BattleActorState> actors = host.Actors;
            for (int index = 0; index < actors.Count; index++)
            {
                if (actors[index].Actor.Slot == target)
                {
                    selected = actors[index];
                    break;
                }
            }
        }
        return selected is null ? "The selected actor is not present." : TargetSelectionUnsupportedReason(flags, selected, allowsPetrify);
    }

    private string? TargetSelectionUnsupportedReason(byte flags, Ff7BattleActorState selected, bool allowsPetrify)
    {
        int target = selected.Actor.Slot;
        bool revive = (flags & 1) != 0;
        bool knockedOut = selected.Actor.HitPoints == 0 || (selected.Actor.Statuses & 1) != 0;
        bool zombie = Ff7OriginSavedStatusRules.IsZombie(host.GetOriginSavedStatuses(target));
        if (revive && !knockedOut && !zombie)
        {
            return "The original ability requires a knocked-out or Zombie target.";
        }
        if (revive && knockedOut && target >= 4)
        {
            return "The host cannot restore a knocked-out enemy after its removal lifecycle.";
        }
        if (!revive && !Ff7GuestBattleStatuses.IsLivingTarget(selected.Actor, allowsPetrify))
        {
            return "The original ability requires a living, non-petrified target.";
        }
        if ((selected.Actor.Conditions & 8) == 0 && !(revive && target < 3))
        {
            return "The selected actor is not currently targetable.";
        }
        if (NativeBattleLimitRules.IsFixedAllyTarget(flags) && target != ActorSlot)
        {
            return "The original ability can only target its user.";
        }
        if ((flags & 0x30) == 0x20 || NativeBattleLimitRules.CanSelectEitherSide(flags))
        {
            return null;
        }
        bool selectedSide = (flags & 0x40) != 0 ? target >= 4 : target < 3;
        return selectedSide ? null : "The original ability cannot select this side.";
    }

    internal static bool AbilityTargetIsLegal(byte flags, Ff7BattleAiActor actor, ushort originSavedStatuses = 0, bool allowsPetrify = false)
    {
        bool revive = (flags & 1) != 0;
        bool alive = Ff7GuestBattleStatuses.IsLivingTarget(actor, allowsPetrify);
        bool knockedOut = actor.HitPoints == 0 || (actor.Statuses & 1) != 0;
        bool zombie = Ff7OriginSavedStatusRules.IsZombie(originSavedStatuses);
        return actor.Slot is >= 0 and < 10 and not 3 && (!revive || !knockedOut || actor.Slot < 3) && (revive ? knockedOut || zombie : alive) && ((actor.Conditions & 8) != 0 || revive && knockedOut && actor.Slot < 3);
    }

    private static string? TargetingUnsupportedReason(BattleNativeAction action)
    {
        if (action.TargetFlags is not byte flags)
        {
            return "The native command has no target selection contract.";
        }
        return (flags & 0x30) == 0x30 ? "The native command uses an unsupported target selection mode." : null;
    }

    private string? AbilityUnsupportedReason(CrossoverGuestAbility choice, int target, bool prioritize = false)
    {
        if (IsGuardianForceAbility(choice.Key) && GuardianUnavailableReason(choice.Key, choice.GuardianSummon) is { } guardian)
        {
            return guardian;
        }
        if (IsDrawCast(choice.Key) && !OperationAvailable((ushort)(DrawStockKey | DrawMagic(choice.Key)), DrawSource(choice.Key)))
        {
            return "The Draw source is no longer available.";
        }
        if (choice.RuleUnsupportedReason is { } rule)
        {
            return rule;
        }
        if (choice.NativeAction is not { } original)
        {
            return "This ability requires its native command selection process.";
        }
        if (choice.GuardianSummon is { Attacks.Length: > 1 } summon && GuardianCharge is not { Queued: true })
        {
            foreach (BattleNativeAction attack in summon.Attacks)
            {
                if (attack.TargetFlags is not byte flags)
                {
                    return "A Guardian Force effect has no target selection.";
                }
                foreach (Ff7BattleActorState actor in host.Actors)
                {
                    if (TargetSelectionUnsupportedReason(flags, actor, AllowsPetrifiedTarget(attack)) is not null)
                    {
                        continue;
                    }
                    if (AttackUnsupportedReason(choice.Key, attack, actor.Actor.Slot, prioritize) is { } reason)
                    {
                        return reason;
                    }
                    if (!GuardianEffectRules.ChoosesRandomTarget(attack))
                    {
                        break;
                    }
                }
            }
            return null;
        }
        return AttackUnsupportedReason(choice.Key, original, target, prioritize);
    }

    private string? AttackUnsupportedReason(ushort key, BattleNativeAction original, int target, bool prioritize)
    {
        BattleNativeAction mechanics = ProcessActive ? original with { Statuses1 = original.Statuses1 & ~0x2000000u } : original;
        if ((CrossoverBattleAbilityRules.UnsupportedReason(mechanics) ?? TargetingUnsupportedReason(original)) is { } unsupported)
        {
            return unsupported;
        }
        if (original.Command == 38 && (encounter.PocketStation is null || encounter.CurrentGil is null))
        {
            return "MiniMog requires the saved PocketStation and Gil wallets.";
        }
        if (original.AttackType is 13 or 16 && !host.CanChangeGuestEnemyLevel(target))
        {
            return "This target has no supported level-rebinding profile.";
        }
        if (UsesWeaponAttack(key))
        {
            if (ConsumesDarkness(key) && (target < 4 || ReadOrdinaryInvocationFailure(key) is not null))
            {
                return target < 4 ? "Sight Unseeing targets an enemy." : "Sight Unseeing requires Blind.";
            }
            return PlayerAttackUnsupportedReason ?? (attack.Supports(host.GuestAbilityTarget(target)) ? null : "The equipped weapon cannot reach this target.");
        }
        return SourceStatusTargetUnsupportedReason(original, target) ?? PresentationUnsupportedReason(original, key, target, prioritize);
    }

    private bool UsesOrdinaryPresentationBridge(BattleNativeAction action)
    {
        return !mixedProcessActive && selectedContinuation is null && (action.Command is 2 or 4 or 254 && action.DispatchCommand is null || action.Command is >= 23 and <= 34 or 38) && !action.PresentationOnly && !IsPhoenixPinion(action);
    }

    private string? PresentationUnsupportedReason(BattleNativeAction original, ushort ability, int target, bool prioritize = false, bool processUi = false)
    {
        if (UsesOrdinaryPresentationBridge(original))
        {
            return null;
        }
        ushort targets = AbilityTargetMask(original, target);
        if (attack.Visual is null || host.Actors.Any(actor => (targets & (1 << actor.Actor.Slot)) != 0 && !host.IsActorPresentationReady(actor.Actor.Slot)))
        {
            return "The original actor presentation is not ready.";
        }
        var key = AbilityCapabilityKey(ability, target, targets, original.SummonEffect);
        if (!abilityCapabilities.TryGetValue(key, out string? reason))
        {
            if (capabilityPreparation is not null && (!ProcessActive || processUi))
            {
                if (prioritize)
                {
                    PrioritizeCapability(key);
                }
                return CapabilityPreparing;
            }
            reason = ProbeAbility(original, target);
            abilityCapabilities.Add(key, reason);
            capabilityVersion++;
        }
        return reason;
    }

    private ImmutableArray<int> ReadSceneParticipants()
    {
        return host.Actors.Where(actor => actor.Actor.Slot != ActorSlot && (actor.Actor.Slot < 3 || (actor.Actor.Conditions & 8) != 0)).Select(actor => actor.Actor.Slot).ToImmutableArray();
    }

    private ushort ReadSceneParticipantMask()
    {
        ushort mask = 0;
        foreach (Ff7BattleActorState actor in host.Actors)
        {
            int slot = actor.Actor.Slot;
            if (slot != ActorSlot && (slot < 3 || (actor.Actor.Conditions & 8) != 0))
            {
                mask |= checked((ushort)(1 << slot));
            }
        }
        return mask;
    }

    private CapabilityKey AbilityCapabilityKey(ushort ability, int target, ushort targets, GuardianEffect? effect = null)
    {
        Span<ushort> statuses = stackalloc ushort[12];
        statuses.Clear();
        ushort presentTargets = 0;
        ushort participants = 0;
        IReadOnlyList<Ff7BattleActorState> actors = host.Actors;
        for (int index = 0; index < actors.Count; index++)
        {
            Ff7BattleAiActor actor = actors[index].Actor;
            int slot = actor.Slot;
            ushort bit = checked((ushort)(1 << slot));
            if (slot != ActorSlot && (slot < 3 || (actor.Conditions & 8) != 0))
            {
                participants |= bit;
            }
            if ((targets & bit) != 0)
            {
                presentTargets |= bit;
                statuses[slot] = host.GetOriginSavedStatuses(slot);
            }
        }
        ReadOnlySpan<ulong> packed = MemoryMarshal.Cast<ushort, ulong>(statuses);
        return new(ability, target, targets, participants, readForeignGeometry is not null, presentTargets, packed[0], packed[1], packed[2], effect);
    }

    private string? ProbeAbility(BattleNativeAction original, int target, NativeBattleContactHalf? preparedContact = null)
    {
        if (attack.Visual is not { } visual)
        {
            return "The original caster model is not ready.";
        }
        try
        {
            using var probe = BeginAbilityProbe(visual.Model, original, target, preparedContact);
            return probe.Finish();
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidDataException or InvalidOperationException or ArgumentException or OverflowException)
        {
            return exception.Message;
        }
    }

    private CrossoverNativeMagicPresentation.Preflight BeginAbilityProbe(NativeBattleGraphicsModel source, BattleNativeAction original, int target, NativeBattleContactHalf? preparedContact = null)
    {
        var hostPlacement = host.VisualPlacement(ActorSlot);
        CrossoverGunbladeHostPlacement placement = new(Ff7BattlePosition.FromVector(hostPlacement.Position), hostPlacement.Yaw);
        bool zombie = Ff7OriginSavedStatusRules.IsZombie(host.GetOriginSavedStatuses(target));
        NativeBattleContactHalf contact = preparedContact ?? NominalContact(original, ReadPresentationOwner(target), zombie);
        ushort mask = AbilityTargetMask(original, target);
        int[] slots = host.Actors.Where(actor => (mask & (1 << actor.Actor.Slot)) != 0).Select(actor => actor.Actor.Slot).Order().ToArray();
        ImmutableArray<CrossoverNativeMagicTarget> targets = BindPresentationTargets(slots, (_, index) => contact with { Recipient = index });
        ImmutableArray<CrossoverNativeMagicTarget> contacts = NominalContactSchedule(original, target, targets);
        CrossoverNativeMagicPresentationState state = fireProgram.Begin(source, target, encounter.CrtRandom, targets[0].Contact, original, encounter.GlobalRandom, CreateArena(placement), RetainedProcessOwner(original), ProcessParticipantBindings, RetainedProcessState(original), targets: targets, contacts: contacts, hostCameraPose: CrossoverBattleCamera.CaptureSummonPose(original, host.RenderCameraOutput, placement), sourceLimitFamily: RetainedCastFamily(original));
        return fireProgram.BeginPreflight(state, () => ReadAbilityAnchor(placement, target), () => ReadAbilityTransform(placement, target), CrossoverNativeSpriteRenderer.Camera(host.RenderCameraOutput, placement.Matrix),
            readForeignGeometry is null && encounter.GuestAt(target) is null ? null : () => ReadAbilityForeign(placement, target), readForeignGeometry is null && slots.Any(slot => encounter.GuestAt(slot) is null) ? null : slot => ReadAbilityForeign(placement, slot));
    }

    private static NativeBattleContactHalf NominalContact(BattleNativeAction action, BattleModelOwner owner, bool zombie)
    {
        NativeBattleContactPresentation presentation = NativeBattleContactPresentations.Complete(action.DamagePresentation, !zombie && action.AttackType is 5 or 6 ? (byte)4 : (byte)0, !zombie && action.AttackType is 3 or 4 or 5 or 6 or 21 or 25 or 32 ? (byte)1 : (byte)0, action.AttackType, false);
        return NativeBattleContactHalf.FromScratch(owner, presentation.Sequence, presentation.Flags2, presentation.HitFlags3, 0, 0, 0);
    }

    private static ImmutableArray<CrossoverNativeMagicTarget> NominalContactSchedule(BattleNativeAction action, int target, ImmutableArray<CrossoverNativeMagicTarget> targets)
    {
        return ((action.TargetFlags ?? throw new InvalidDataException("The original action has no target contract.")) & 2) != 0
            ? Enumerable.Range(0, action.HitCount).Select(_ => targets.Single(selected => selected.HostSlot == target)).ToImmutableArray()
            : Enumerable.Range(0, action.HitCount).SelectMany(_ => targets).ToImmutableArray();
    }

    private ushort AbilityTargetMask(BattleNativeAction action, int target)
    {
        if (selectedContinuation is { } continuation && action.Command == continuation.Action.Command && action.ActionId == continuation.Action.ActionId)
        {
            return continuation.Targets;
        }
        byte flags = action.TargetFlags ?? throw new InvalidDataException("The original action has no target contract.");
        if ((flags & 0x30) == 0x10)
        {
            return checked((ushort)(1 << target));
        }
        bool all = (flags & 0x30) == 0x20;
        bool allowsPetrify = AllowsPetrifiedTarget(action);
        ushort mask = 0;
        foreach (var actor in host.Actors)
        {
            int slot = actor.Actor.Slot;
            if (AbilityTargetIsLegal(flags, actor.Actor, host.GetOriginSavedStatuses(slot), allowsPetrify) && (all || (slot < 3) == (target < 3)))
            {
                mask |= (ushort)(1 << slot);
            }
        }
        return mask;
    }

    internal static byte PreparedContactFlags(BattleNativeAction action, Ff7BattleGuestPreparedContact prepared)
    {
        if (prepared.Receipt.Damage.Missed)
        {
            return 1;
        }
        return action.AttackType is 5 or 6 && !Ff7OriginSavedStatusRules.IsZombie(prepared.TargetBefore.OriginSavedStatuses) ? (byte)4 : (byte)0;
    }

    private NativeBattleModuleAnchor ReadAbilityAnchor(CrossoverGunbladeHostPlacement placement, int target)
    {
        NativeBattleVector anchor = placement.ResolvePosition(host.GuestEffectTargetAnchor(target));
        return new(anchor.X, anchor.Y, anchor.Z, Word(host.GuestAbilityTarget(target).CollisionRadius / CrossoverGunbladeHostPlacement.OriginToHostScale));
    }

    private NativeBattleModelTransform ReadAbilityTransform(CrossoverGunbladeHostPlacement placement, int target)
    {
        NativeBattleVector point = placement.ResolvePosition(host.RenderActorPlacement(target).Position);
        short scale = checked((short)NativePrecision53.RoundInteger(host.GuestAbilityTarget(target).CollisionRadius / CrossoverGunbladeHostPlacement.OriginToHostScale * 4096 / 2000));
        return new(point, point, 0, 0, scale);
    }
}
