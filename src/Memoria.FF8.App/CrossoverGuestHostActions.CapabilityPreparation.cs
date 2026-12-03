using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    private const string CapabilityPreparing = "The original presentation is being checked.";
    private CrossoverGuestCapabilityPreparation? capabilityPreparation;
    private CrossoverGuestMenuCapabilityCache? menuCapabilityCache;
    private ImmutableArray<CrossoverBattleParticipant> capabilityRoster;
    private ReusableCapabilityScene? cachedMenuScene;
    private CapabilityRound? capabilityRound;
    private IReadOnlyList<CrossoverGuestAbility>? preparationCatalog;
    private CrossoverGuestItemInventory? preparationItems;
    private CrossoverSelectedActionContinuation? preparationContinuation;
    private bool preparationLimitReady;
    private bool preparationPrioritizedOnly;
    private ProcessCapabilityInput? preparationProcess;
    private bool preparationDirty = true;
    private (int ActorSlot, CapabilityKey Key)? prioritizedCapability;
    private readonly CapabilityActor[] preparationActors = new CapabilityActor[10];
    private DeferredDispatchProbe? dispatchProbe;
    private RetainedDuelProbe? retainedDuelProbe;
    public object CapabilityPreparationState { get; private set; } = new();

    internal readonly record struct CapabilityActor(int Identity, uint Statuses, ushort Origin, uint OriginBattle, bool Present, bool Alive, bool Targetable, bool PresentationReady, byte? GuestWeapon, byte? GuestCostume);
    private readonly record struct MenuProbe(BattleNativeAction Action, ushort Ability, int Target, ushort Targets);
    private readonly record struct ProcessCapabilityInput(int SlotsMagic, int DuelMoveSet, ImmutableArray<CrossoverNativeMagicParticipant> Bindings, NativeBattleEffectPresentation? RetainedEffect, bool? RetainedServiceComplete);

    private ProcessCapabilityInput? CurrentProcessCapabilityInput()
    {
        int slots = SlotsChoosing ? mixedSlots!.MagicId : -1;
        int duel = mixedDuel is { Phase: BattleNativeDuelPhase.Ready, WidgetClosed: false } state ? state.MoveSetId : -1;
        NativeBattleEffectPresentation? effect = PresentedFire?.Presentation.Effect;
        return slots < 0 && duel < 0 ? null : new(slots, duel, ProcessParticipantBindings, effect, effect?.ServiceComplete);
    }

    internal void EnableCapabilityPreparation(CrossoverGuestCapabilityPreparation preparation, CrossoverGuestMenuCapabilityCache? menuCache = null)
    {
        capabilityPreparation = preparation;
        menuCapabilityCache = menuCache;
        capabilityRoster = menuCache is null ? [] : roster.Participants.OrderBy(participant => participant.HostSlot).ToImmutableArray();
        cachedMenuScene = null;
        fireProgram.UseSharedPreparationCache(menuCache);
        preparationDirty = true;
    }

    internal readonly record struct ReusableMenuCapability(short Arena, byte Layout, byte InitialCamera, ReusableCapabilityScene Scene, int ActorSlot, int Character, byte Weapon, bool HasArena, CapabilityKey Target, ushort Effect, byte Hits, byte? TargetFlags, byte AttackType, byte DamagePresentation, BattleNativePresentationInvocation Invocation);

    internal sealed class ReusableCapabilityScene : IEquatable<ReusableCapabilityScene>
    {
        private readonly ImmutableArray<CrossoverBattleParticipant> roster;
        private readonly ImmutableArray<CapabilityActor> actors;
        private readonly int hash;

        internal ReusableCapabilityScene(ImmutableArray<CrossoverBattleParticipant> roster, ReadOnlySpan<CapabilityActor> actors)
        {
            this.roster = roster;
            this.actors = [.. actors];
            HashCode contents = new();
            foreach (CrossoverBattleParticipant participant in roster)
            {
                contents.Add(participant);
            }
            foreach (CapabilityActor actor in actors)
            {
                contents.Add(actor);
            }
            hash = contents.ToHashCode();
        }

        internal bool Matches(ReadOnlySpan<CapabilityActor> current) => actors.AsSpan().SequenceEqual(current);

        public bool Equals(ReusableCapabilityScene? other) => ReferenceEquals(this, other) ||
            other is not null && hash == other.hash && roster.AsSpan().SequenceEqual(other.roster.AsSpan()) && Matches(other.actors.AsSpan());

        public override bool Equals(object? obj) => obj is ReusableCapabilityScene other && Equals(other);
        public override int GetHashCode() => hash;
    }

    private ReusableMenuCapability? ReadReusableMenuCapability(BattleNativeAction action, CapabilityKey target)
    {
        if (menuCapabilityCache is null || ProcessActive || selectedContinuation is not null || IsDrawCast(target.Ability) || action.Command is not (2 or 4 or 254) || action.PresentationOnly || action.DispatchCommand is not null)
        {
            return null;
        }
        // Compare resource owners and scene conditions. The selected action still proves its exact
        // motion, random state and contact stream in the dispatch reservation.
        Span<CapabilityActor> actors = stackalloc CapabilityActor[10];
        ReadCapabilityActors(actors);
        if (cachedMenuScene is null || !cachedMenuScene.Matches(actors))
        {
            cachedMenuScene = new(capabilityRoster, actors);
        }
        return new(host.Formation.LocationId, host.Layout, host.Formation.InitialCamera, cachedMenuScene, ActorSlot, kit.CharacterId, kit.Weapon, readArenaGeometry is not null, target,
            action.MagicId, action.HitCount, action.TargetFlags, action.AttackType, action.DamagePresentation, action.ReadPresentationInvocation());
    }

    private void ReadCapabilityActors(Span<CapabilityActor> actors)
    {
        actors.Clear();
        foreach (Ff7BattleActorState actor in host.Actors)
        {
            int slot = actor.Actor.Slot;
            CrossoverFf8BattleKit? guestKit = encounter.GuestAt(slot)?.kit;
            actors[slot] = new(actor.Identity, actor.Actor.Statuses, host.GetOriginSavedStatuses(slot), host.GetOriginBattleStatuses(slot), true, actor.Actor.HitPoints != 0, (actor.Actor.Conditions & 8) != 0, host.IsActorPresentationReady(slot), guestKit?.Weapon, guestKit?.Costume);
        }
    }

    private bool TryReadPreparedMenuCapability(BattleNativeAction action, CapabilityKey key, out string? reason)
    {
        if (abilityCapabilities.TryGetValue(key, out reason))
        {
            return true;
        }
        if (menuCapabilityCache is { HasResults: true } cache && ReadReusableMenuCapability(action, key) is { } reusable && cache.Contains(reusable))
        {
            abilityCapabilities.Add(key, null);
            return true;
        }
        return false;
    }

    private void InvalidatePreparedCapabilities()
    {
        StopCapabilityPreparation();
        preparationDirty = true;
        CapabilityPreparationState = new();
    }

    internal void StopCapabilityPreparation()
    {
        StopRetainedDuelProbe();
        StopMenuPreparation();
    }

    private void StopMenuPreparation()
    {
        if (capabilityRound is { } round)
        {
            round.Cancel.Cancel();
            capabilityPreparation?.Retire(round.Cancel.Token);
            round.Cancel.Dispose();
            capabilityRound = null;
            preparationDirty = true;
        }
    }

    internal void PrepareCommandCapabilities(bool prioritizedOnly = false)
    {
        if (dispatchProbe is { } dispatch)
        {
            PrepareDispatchCapability(dispatch);
            return;
        }
        ProcessCapabilityInput? process = ProcessActive ? CurrentProcessCapabilityInput() : null;
        if (capabilityPreparation is null || attack.Visual is not { } visual || ProcessActive && process is null)
        {
            StopCapabilityPreparation();
            if (preparationProcess is not null)
            {
                preparationProcess = null;
                preparationDirty = true;
                abilityCapabilities.Clear();
                capabilityVersion++;
            }
            return;
        }
        IReadOnlyList<CrossoverGuestAbility> catalog = ReadNativeAbilities();
        Span<CapabilityActor> actors = stackalloc CapabilityActor[10];
        ReadCapabilityActors(actors);
        bool limitReady = LimitReady;
        bool actorsChanged = !actors.SequenceEqual(preparationActors);
        bool processChanged = preparationProcess != process;
        if (preparationDirty || processChanged || preparationPrioritizedOnly != prioritizedOnly || !ReferenceEquals(catalog, preparationCatalog) || !ReferenceEquals(encounter.Items, preparationItems) || !ReferenceEquals(selectedContinuation, preparationContinuation) || preparationLimitReady != limitReady || actorsChanged)
        {
            StopCapabilityPreparation();
            preparationDirty = false;
            preparationPrioritizedOnly = prioritizedOnly;
            preparationProcess = process;
            preparationCatalog = catalog;
            preparationItems = encounter.Items;
            preparationContinuation = selectedContinuation;
            preparationLimitReady = limitReady;
            actors.CopyTo(preparationActors);
            CapabilityPreparationState = new();
            if (actorsChanged || processChanged)
            {
                abilityCapabilities.Clear();
                capabilityVersion++;
            }
            IEnumerable<MenuProbe> requests = process.HasValue ? ReadProcessCapabilityRequests() : ReadCapabilityRequests(limitReady);
            MenuProbe[] probes = requests.Where(request => !prioritizedOnly || (ActorSlot, AbilityCapabilityKey(request.Ability, request.Target, request.Targets)) == prioritizedCapability).ToArray();
            if (probes.Length != 0)
            {
                capabilityRound = new(probes, CreateProbeCapture(visual.Model, process.HasValue));
            }
        }
        if (AdvanceRetainedDuelProbe(visual.Model))
        {
            return;
        }
        if (capabilityRound is not { } current)
        {
            return;
        }
        if (!current.Enqueued)
        {
            if (!current.Capture.CaptureNext())
            {
                return;
            }
            CapturedProbeContext context = current.Capture.Complete();
            var requests = current.Requests.Select(request => (Request: request, Key: AbilityCapabilityKey(request.Ability, request.Target, request.Targets)))
                .OrderByDescending(entry => (ActorSlot, entry.Key) == prioritizedCapability);
            foreach (var group in requests.GroupBy(entry => SharedInputs(entry.Request)))
            {
                var (request, key) = group.First();
                object queueKey = (roster.EncounterId, ActorSlot, key);
                bool urgentlyRequested = (ActorSlot, key) == prioritizedCapability;
                CrossoverMenuChoice choice = MenuChoice(request);
                ImmutableArray<CrossoverMenuChoice> aliases = group.Skip(1).Select(entry => MenuChoice(entry.Request)).Where(alias => alias != choice).Distinct().ToImmutableArray();
                // Native Limit processes and an owned dispatch reservation establish their own
                // demand outside the ordinary command menu or target picker.
                CrossoverMenuProbe? menu = process.HasValue || prioritizedOnly ? null : new(ActorSlot, choice, request.Targets, aliases);
                bool zombie = group.Key.Zombie;
                Task<string?> proof = capabilityPreparation.Enqueue(queueKey, current.Cancel.Token, (game, stop) => context.ProbeMenu(game, request, zombie, stop), urgentlyRequested, menu);
                foreach (var entry in group)
                {
                    current.Results.Add((entry.Key, queueKey, proof, ReadReusableMenuCapability(entry.Request.Action, entry.Key)));
                }
            }
            current.Enqueued = true;
        }

        (BattleNativeAction Action, ushort Targets, int SelectedTarget, bool Zombie) SharedInputs(MenuProbe request)
        {
            bool zombie = Ff7OriginSavedStatusRules.IsZombie(host.GetOriginSavedStatuses(request.Target));
            // Explicit group geometry and a nonsampling contact schedule leave the selected host slot unused.
            int selected = readForeignGeometry is not null && (request.Action.TargetFlags.GetValueOrDefault() & 2) == 0 ? -1 : request.Target;
            return (request.Action, request.Targets, selected, zombie);
        }

        static CrossoverMenuChoice MenuChoice(MenuProbe request) => CrossoverMenuChoice.FromNative(request.Action.Command, request.Action.ActionId, request.Ability);
        for (int index = current.Results.Count - 1; index >= 0; index--)
        {
            var result = current.Results[index];
            if (result.Proof.IsCompletedSuccessfully)
            {
                string? reason = result.Proof.Result;
                abilityCapabilities[result.Key] = reason;
                if (reason is null && result.Reusable is { } reusable)
                {
                    menuCapabilityCache!.Remember(reusable);
                }
                capabilityVersion++;
                current.Results.RemoveAt(index);
            }
            else if (result.Proof.IsFaulted)
            {
                Exception error = result.Proof.Exception!.GetBaseException();
                if (!IsProbeFailure(error))
                {
                    ExceptionDispatchInfo.Throw(error);
                }
                abilityCapabilities[result.Key] = error.Message;
                capabilityVersion++;
                current.Results.RemoveAt(index);
            }
        }
    }

    private sealed record RetainedDuelProbe(CapabilityKey Key, NativeBattleEffectPresentation Effect, CrossoverNativeMagicPresentation.Preflight Probe);

    private void CaptureConfirmedDuelProbe(BattleNativeAction action)
    {
        if (preparationProcess == CurrentProcessCapabilityInput() && attack.Visual is { } visual &&
            RetainedProcessState(action) is { Effect.ServiceComplete: true } state && ProcessActionTarget(action) is int target && target >= 0)
        {
            BeginRetainedDuelProbe(visual.Model, action, target, state);
        }
    }

    private bool AdvanceRetainedDuelProbe(NativeBattleGraphicsModel source)
    {
        if (duelCapabilitySelection is not { } selection || DuelChoiceAction(selection.Choice) is not { Command: 241 } action ||
            RetainedProcessState(action) is not { Effect: { ServiceComplete: true } effect } state)
        {
            StopRetainedDuelProbe();
            return false;
        }
        int target = ProcessActionTarget(action);
        if (target < 0)
        {
            StopRetainedDuelProbe();
            return false;
        }
        CapabilityKey key = AbilityCapabilityKey(ProcessKey(action), target, AbilityTargetMask(action, target));
        if (abilityCapabilities.ContainsKey(key))
        {
            StopRetainedDuelProbe();
            return false;
        }
        if (retainedDuelProbe is not { } pending || pending.Key != key || !ReferenceEquals(pending.Effect, effect))
        {
            BeginRetainedDuelProbe(source, action, target, state);
            return true;
        }
        long start = Stopwatch.GetTimestamp();
        for (int callback = 0; callback < 4; callback++)
        {
            if (pending.Probe.Advance(1))
            {
                abilityCapabilities[key] = pending.Probe.Reason;
                capabilityVersion++;
                StopRetainedDuelProbe();
                preparationDirty = true;
                break;
            }
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 1)
            {
                break;
            }
        }
        return true;
    }

    private void BeginRetainedDuelProbe(NativeBattleGraphicsModel source, BattleNativeAction action, int target, CrossoverNativeMagicPresentationState state)
    {
        StopRetainedDuelProbe();
        StopMenuPreparation();
        preparationDirty = false;
        ushort mask = AbilityTargetMask(action, target);
        CapabilityKey key = AbilityCapabilityKey(ProcessKey(action), target, mask);
        try
        {
            ProbeCapture capture = CreateProbeCapture(source, process: true);
            while (!capture.CaptureNext())
            {
            }
            bool zombie = Ff7OriginSavedStatusRules.IsZombie(host.GetOriginSavedStatuses(target));
            retainedDuelProbe = new(key, state.Effect!, capture.Complete().BeginRetained(fireProgram, action with { DispatchCommand = action.Command }, target, mask, zombie, state));
        }
        catch (Exception error) when (IsProbeFailure(error))
        {
            abilityCapabilities[key] = error.Message;
            capabilityVersion++;
        }
    }

    private void StopRetainedDuelProbe()
    {
        if (retainedDuelProbe is { } pending)
        {
            pending.Probe.Dispose();
            retainedDuelProbe = null;
        }
    }

    private IEnumerable<MenuProbe> ReadProcessCapabilityRequests()
    {
        IEnumerable<BattleNativeAction> choices = SlotsChoosing ? [SlotsCastAction(mixedSlots!)] : DuelProcessChoices.Select(DuelChoiceAction);
        foreach (BattleNativeAction choice in choices)
        {
            BattleNativeAction action = choice with { DispatchCommand = choice.Command };
            int target = ProcessActionTarget(action);
            if (target >= 0 && ProcessActionRuleReason(action) is null && !HasOpenRetainedAction(action) && RetainedProcessState(action) is null && Request(action, ProcessKey(action), target) is { } probe)
            {
                yield return probe;
            }
        }
    }

    private void PrioritizeCapability(CapabilityKey key)
    {
        var prioritized = (ActorSlot, key);
        if (preparationPrioritizedOnly && prioritized != prioritizedCapability)
        {
            preparationDirty = true;
        }
        prioritizedCapability = prioritized;
        if (capabilityRound is { Enqueued: true } round)
        {
            var result = round.Results.Find(result => result.Key == key);
            capabilityPreparation?.Prioritize(result.QueueKey ?? (object)(roster.EncounterId, ActorSlot, key));
        }
    }

    private Task<string?> ScheduleDispatchProbe(BattleNativeAction action, NativeBattleGraphicsModel model, ImmutableArray<CrossoverNativeMagicTarget> targets, ImmutableArray<CrossoverNativeMagicTarget> contacts, bool allowSingleTargetGeometry = false)
    {
        if (dispatchProbe is not null)
        {
            throw new InvalidOperationException("The guest already has a captured dispatch check.");
        }
        StopCapabilityPreparation();
        preparationDirty = true;
        ProbeCapture capture = CreateProbeCapture(model);
        while (!capture.CaptureNext())
        {
        }
        CapturedProbeContext context = capture.Complete();
        ReusableMenuCapability? reusable = null;
        if (menuCapabilityCache is not null && action.Command is 2 or 4 or 254 && action.ActionId <= byte.MaxValue)
        {
            int target = contacts[0].HostSlot;
            ushort targetMask = checked((ushort)targets.Sum(selected => 1 << selected.HostSlot));
            if (targetMask == AbilityTargetMask(action, target))
            {
                ushort ability = CrossoverGuestAbilityCatalog.Key(action.Command, action.ActionId);
                reusable = ReadReusableMenuCapability(action, AbilityCapabilityKey(ability, target, targetMask));
            }
        }
        DeferredDispatchProbe dispatch = new(reusable);
        dispatch.Proof = capabilityPreparation!.Enqueue(dispatch, dispatch.Cancel.Token, (game, stop) =>
            context.Probe(game, action, contacts[0].HostSlot, contacts[0].Contact, targets, contacts, allowSingleTargetGeometry, stop), urgent: true);
        dispatchProbe = dispatch;
        return dispatch.Result.Task;
    }

    private void PrepareDispatchCapability(DeferredDispatchProbe dispatch)
    {
        if (dispatch.Proof.IsCompletedSuccessfully)
        {
            string? reason = dispatch.Proof.Result;
            if (reason is null && dispatch.Reusable is { } reusable)
            {
                menuCapabilityCache!.Remember(reusable);
            }
            dispatch.Result.TrySetResult(reason);
        }
        else if (dispatch.Proof.IsFaulted)
        {
            Exception error = dispatch.Proof.Exception!.GetBaseException();
            if (IsProbeFailure(error))
            {
                dispatch.Result.TrySetResult(error.Message);
            }
            else
            {
                dispatch.Result.TrySetException(error);
            }
        }
        if (dispatch.Result.Task.IsCompleted)
        {
            dispatch.Cancel.Dispose();
            dispatchProbe = null;
        }
    }

    internal void StopDispatchPreparation()
    {
        if (dispatchProbe is { } dispatch)
        {
            dispatch.Cancel.Cancel();
            capabilityPreparation?.Retire(dispatch.Cancel.Token);
            dispatch.Result.TrySetCanceled(dispatch.Cancel.Token);
            dispatch.Cancel.Dispose();
            dispatchProbe = null;
        }
    }

    private IEnumerable<MenuProbe> ReadCapabilityRequests(bool limitReady)
    {
        List<MenuProbe> first = [];
        List<MenuProbe> rest = [];
        foreach (CrossoverGuestAbility choice in ReadOriginAbilities())
        {
            if (choice.NativeAction is not { TargetFlags: byte flags } action || HandlesOperation(choice.Key) || choice.RuleUnsupportedReason is not null || CrossoverBattleAbilityRules.UnsupportedReason(action) is not null || TargetingUnsupportedReason(action) is not null ||
                IsDrawCast(choice.Key) && !OperationAvailable((ushort)(DrawStockKey | DrawMagic(choice.Key)), DrawSource(choice.Key)))
            {
                continue;
            }
            bool primary = true;
            foreach (var actor in host.Actors.OrderByDescending(actor => (actor.Actor.Slot >= 4) == ((flags & 0x40) != 0)))
            {
                int slot = actor.Actor.Slot;
                if (!CanSelectTarget(flags, slot, AllowsPetrifiedTarget(action)) || SourceStatusTargetUnsupportedReason(action, slot) is not null || IsSelectedContinuationTarget(choice.Key, slot))
                {
                    continue;
                }
                if (Request(action, choice.Key, slot) is { } request)
                {
                    (primary ? first : rest).Add(request);
                    primary = false;
                }
            }
        }
        IEnumerable<ushort> items = ItemIds;
        if (encounter.Items?.PendingFor(ActorSlot)?.Selection is { } reserved && !ItemIds.Contains(reserved.ItemId))
        {
            items = items.Append(reserved.ItemId);
        }
        foreach (ushort item in items)
        {
            BattleNativeAction action = OriginalItem(item);
            if (OriginItemUnsupportedReason(action) is not null)
            {
                continue;
            }
            ushort key = CrossoverGuestAbilityCatalog.Key(4, item);
            foreach (var actor in host.Actors)
            {
                int slot = actor.Actor.Slot;
                if (CanSelectTarget(action.TargetFlags!.Value, slot, ItemCuresPetrify(action)) && ItemOriginStatusUnsupportedReason(action, slot) is null && Request(action, key, slot) is { } request)
                {
                    first.Add(request);
                }
            }
        }
        if (limitReady && limitSelection is { } selection)
        {
            _ = selection.Select(kit.FinisherFlags, out CrossoverNativeRenzokukenPlan plan);
            if (plan.Finisher is byte finisher)
            {
                BattleNativeAction action = SelectedFinisherAction(finisher);
                foreach (var actor in host.Actors)
                {
                    int slot = actor.Actor.Slot;
                    if (attack.Supports(host.GuestAbilityTarget(slot)) && Request(action, CrossoverGuestAbilityCatalog.Key(249, finisher), slot) is { } request)
                    {
                        rest.Add(request);
                    }
                }
            }
        }
        // Interleave native command categories before checking additional targets.
        return first.GroupBy(request => request.Action.Command).SelectMany(group => group.Select((request, index) => (request, index)))
            .OrderBy(item => item.index).Select(item => item.request).Concat(rest);
    }

    private MenuProbe? Request(BattleNativeAction action, ushort key, int slot)
    {
        ushort targets = AbilityTargetMask(action, slot);
        return targets != 0 && !host.Actors.Any(actor => (targets & (1 << actor.Actor.Slot)) != 0 && !host.IsActorPresentationReady(actor.Actor.Slot)) &&
            !TryReadPreparedMenuCapability(action, AbilityCapabilityKey(key, slot, targets), out _) ? new(action, key, slot, targets) : null;
    }

    private ProbeCapture CreateProbeCapture(NativeBattleGraphicsModel source, bool process = false)
    {
        var hostPlacement = host.VisualPlacement(ActorSlot);
        CrossoverGunbladeHostPlacement placement = new(Ff7BattlePosition.FromVector(hostPlacement.Position), hostPlacement.Yaw);
        var participants = ReadSceneParticipants();
        int[] slots = host.Actors.Select(actor => actor.Actor.Slot).ToArray();
        bool hasGeometry = readForeignGeometry is not null;
        ushort geometrySlots = (ushort)slots.Where(slot => hasGeometry || encounter.GuestAt(slot) is not null).Sum(slot => 1 << slot);
        Func<int, BattleModelOwner> readOwner = process ? ReadProcessParticipantOwner : ReadPresentationOwner;
        ImmutableArray<CrossoverNativeMagicParticipant> processBindings = process ? ProcessParticipantBindings : [];
        return new(ActorSlot, attack.StandingResource, fireProgram.CaptureStandingInputs(), source, encounter.CrtRandom, encounter.GlobalRandom, slots, participants, host.Actors.Count(actor => actor.Actor.Slot < 3), geometrySlots, processBindings,
            CaptureProbeValue(() => CrossoverBattleCamera.CaptureHostPose(host.RenderCameraOutput, placement)), CaptureProbeValue(() => CrossoverNativeSpriteRenderer.Camera(host.RenderCameraOutput, placement.Matrix)),
            () => readArenaGeometry is null ? null : CrossoverNativeArena.Read(readArenaGeometry(), placement.Matrix),
            readOwner, slot => ReadAbilityForeign(placement, slot), slot => ReadAbilityAnchor(placement, slot), slot => ReadAbilityTransform(placement, slot),
            slot => CapturePresentationParticipantFallback(slot, readOwner(slot), placement));
    }

    private static Func<T> CaptureProbeValue<T>(Func<T> read)
    {
        try
        {
            T value = read();
            return () => value;
        }
        catch (Exception error) when (IsProbeFailure(error))
        {
            var captured = ExceptionDispatchInfo.Capture(error);
            return () =>
            {
                captured.Throw();
                return default!;
            };
        }
    }

    private static bool IsProbeFailure(Exception error) => error is NotSupportedException or InvalidDataException or InvalidOperationException or ArgumentException or OverflowException;

    private sealed class CapabilityRound(MenuProbe[] requests, ProbeCapture capture)
    {
        internal CancellationTokenSource Cancel { get; } = new();
        internal MenuProbe[] Requests { get; } = requests;
        internal ProbeCapture Capture { get; } = capture;
        internal List<(CapabilityKey Key, object QueueKey, Task<string?> Proof, ReusableMenuCapability? Reusable)> Results { get; } = [];
        internal bool Enqueued { get; set; }
    }

    private sealed class DeferredDispatchProbe(ReusableMenuCapability? reusable)
    {
        internal ReusableMenuCapability? Reusable { get; } = reusable;
        internal CancellationTokenSource Cancel { get; } = new();
        internal TaskCompletionSource<string?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task<string?> Proof { get; set; } = null!;
    }

    private sealed class ProbeCapture(int sourceSlot, NativeBattleGraphicsResource resource, CrossoverNativeMagicPresentation.StandingInputs standing, NativeBattleGraphicsModel source, NativeCrtRandomState random, NativeGlobalRandomState? globalRandom,
        int[] slots, ImmutableArray<int> participants, int partyCount, ushort geometrySlots, ImmutableArray<CrossoverNativeMagicParticipant> processBindings, Func<NativeBattleCameraPose> readCameraPose, Func<NativeBattleCameraProjection> readProjection, Func<NativeBattleArenaGeometry?> readArena,
        Func<int, BattleModelOwner> readOwner, Func<int, CrossoverNativeForeignTarget> readForeign, Func<int, NativeBattleModuleAnchor> readAnchor, Func<int, NativeBattleModelTransform> readTransform,
        Func<int, NativeBattleForeignActor> readFallback)
    {
        private readonly Dictionary<int, Func<BattleModelOwner>> owners = [];
        private readonly Dictionary<int, Func<CrossoverNativeForeignTarget>> foreign = [];
        private readonly Dictionary<int, Func<NativeBattleModuleAnchor>> anchors = [];
        private readonly Dictionary<int, Func<NativeBattleModelTransform>> transforms = [];
        private readonly Dictionary<int, Func<NativeBattleForeignActor>> fallbacks = [];
        private Func<NativeBattleArenaGeometry?>? arena;
        private int next;

        internal bool CaptureNext()
        {
            if (next < slots.Length)
            {
                int slot = slots[next++];
                owners.Add(slot, CaptureProbeValue(() => readOwner(slot)));
                anchors.Add(slot, CaptureProbeValue(() => readAnchor(slot)));
                transforms.Add(slot, CaptureProbeValue(() => readTransform(slot)));
                if (slot != sourceSlot)
                {
                    foreign.Add(slot, CaptureProbeValue(() => readForeign(slot)));
                    if ((geometrySlots & (1 << slot)) == 0)
                    {
                        fallbacks.Add(slot, CaptureProbeValue(() => readFallback(slot)));
                    }
                }
                return false;
            }
            arena ??= CaptureProbeValue(readArena);
            return true;
        }

        internal CapturedProbeContext Complete() => new(sourceSlot, resource, standing, source, random, globalRandom, participants, partyCount, geometrySlots, processBindings, readCameraPose, readProjection,
            arena ?? throw new InvalidOperationException("The guest probe capture is incomplete."), owners.ToImmutableDictionary(), foreign.ToImmutableDictionary(), anchors.ToImmutableDictionary(), transforms.ToImmutableDictionary(), fallbacks.ToImmutableDictionary());
    }

    private sealed class CapturedProbeContext(int sourceSlot, NativeBattleGraphicsResource resource, CrossoverNativeMagicPresentation.StandingInputs standing, NativeBattleGraphicsModel source, NativeCrtRandomState random, NativeGlobalRandomState? globalRandom,
        ImmutableArray<int> participants, int partyCount, ushort geometrySlots, ImmutableArray<CrossoverNativeMagicParticipant> processBindings, Func<NativeBattleCameraPose> readCameraPose, Func<NativeBattleCameraProjection> readProjection, Func<NativeBattleArenaGeometry?> readArena,
        ImmutableDictionary<int, Func<BattleModelOwner>> owners, ImmutableDictionary<int, Func<CrossoverNativeForeignTarget>> foreign,
        ImmutableDictionary<int, Func<NativeBattleModuleAnchor>> anchors, ImmutableDictionary<int, Func<NativeBattleModelTransform>> transforms, ImmutableDictionary<int, Func<NativeBattleForeignActor>> fallbacks)
    {
        internal string? ProbeMenu(GameAssets game, MenuProbe request, bool zombie, CancellationToken stop)
        {
            BattleNativeAction action = request.Action;
            ImmutableArray<CrossoverNativeMagicTarget> targets = ReadMenuTargets(action, request.Targets, zombie);
            ImmutableArray<CrossoverNativeMagicTarget> contacts = NominalContactSchedule(action, request.Target, targets);
            return Probe(game, action, request.Target, targets[0].Contact, targets, contacts, allowSingleTargetGeometry: true, stop);
        }

        internal CrossoverNativeMagicPresentation.Preflight BeginRetained(CrossoverNativeMagicPresentation program, BattleNativeAction action, int target, ushort mask, bool zombie, CrossoverNativeMagicPresentationState retained)
        {
            CrossoverNativeMagicPresentation captured = program.WithProbeReaders(slot => owners[slot](), () => participants, ReadParticipant, ReadSceneContext, () => partyCount);
            ImmutableArray<CrossoverNativeMagicTarget> targets = ReadMenuTargets(action, mask, zombie);
            ImmutableArray<CrossoverNativeMagicTarget> contacts = NominalContactSchedule(action, target, targets);
            NativeBattleArenaHost? arena = readArena() is { } geometry ? new(geometry) : null;
            CrossoverNativeMagicPresentationState state = captured.Begin(source, target, random, targets[0].Contact, action, globalRandom, arena, retained.Effect, processBindings, retained, targets: targets, contacts: contacts, hostCameraPose: CrossoverBattleCamera.IsSummon(action) ? readCameraPose() : null);
            Func<CrossoverNativeForeignTarget>? readTarget = (geometrySlots & (1 << target)) != 0 ? () => ReadForeign(target) : null;
            Func<int, CrossoverNativeForeignTarget>? readGroup = targets.All(value => (geometrySlots & (1 << value.HostSlot)) != 0) ? ReadForeign : null;
            return captured.BeginPreflight(state, anchors[target], transforms[target], readProjection(), readTarget, readGroup,
                owner => ReadParticipant(processBindings.Single(participant => participant.Owner == owner).HostSlot, owner), ReadSceneContext().ReadOpposingTransforms);
        }

        private ImmutableArray<CrossoverNativeMagicTarget> ReadMenuTargets(BattleNativeAction action, ushort mask, bool zombie) =>
            owners.Keys.Where(slot => (mask & (1 << slot)) != 0).Order()
                .Select(slot => new CrossoverNativeMagicTarget(slot, NominalContact(action, owners[slot](), zombie))).ToImmutableArray();

        internal string? Probe(GameAssets game, BattleNativeAction action, int target, NativeBattleContactHalf contact, ImmutableArray<CrossoverNativeMagicTarget> targets, ImmutableArray<CrossoverNativeMagicTarget> contacts, bool allowSingleTargetGeometry, CancellationToken stop)
        {
            CrossoverNativeMagicPresentation program = new(game, resource, standing, sourceSlot, slot => owners[slot](), () => participants, ReadParticipant, ReadSceneContext, () => partyCount);
            NativeBattleArenaHost? arena = readArena() is { } geometry ? new(geometry) : null;
            CrossoverNativeMagicPresentationState state = program.Begin(source, target, random, contact, action, globalRandom, arena, participantBindings: processBindings, targets: targets, contacts: contacts, hostCameraPose: CrossoverBattleCamera.IsSummon(action) ? readCameraPose() : null);
            Func<CrossoverNativeForeignTarget>? readTarget = allowSingleTargetGeometry && (geometrySlots & (1 << target)) != 0 ? () => ReadForeign(target) : null;
            Func<int, CrossoverNativeForeignTarget>? readGroup = targets.All(value => (geometrySlots & (1 << value.HostSlot)) != 0) ? ReadForeign : null;
            return program.TryPreflightCaptured(state, anchors[target], transforms[target], readProjection(), readTarget, out string? reason, readGroup, stop) ? null : reason;
        }

        private CrossoverNativeForeignTarget ReadForeign(int slot) => foreign[slot]();

        private NativeBattleForeignActor ReadParticipant(int slot, BattleModelOwner owner)
        {
            if (fallbacks.TryGetValue(slot, out var fallback))
            {
                return fallback() with { Owner = owner };
            }
            CrossoverNativeForeignTarget target = ReadForeign(slot);
            return target.ToActor(owner) with { ReadGeometry = () => target.Anchors };
        }

        private NativeBattleEffectSceneContext ReadSceneContext() =>
            new(NativeBattleSummonFloorMode.BelowTargetPlane, NativeBattleTargetBoundsMode.AllContacts)
            {
                MirroredSurfaceMode = NativeBattleMirroredSurfaceMode.InitialCapture,
                ReadOpposingTransforms = () => participants.Where(slot => slot >= 4).Select(slot => ReadForeign(slot).Transform).ToImmutableArray()
            };
    }
}
