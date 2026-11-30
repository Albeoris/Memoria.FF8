using System.Collections.Immutable;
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
    private CapabilityRound? capabilityRound;
    private IReadOnlyList<CrossoverGuestAbility>? preparationCatalog;
    private CrossoverGuestItemInventory? preparationItems;
    private CrossoverSelectedActionContinuation? preparationContinuation;
    private bool preparationLimitReady;
    private bool preparationPrioritizedOnly;
    private bool preparationDirty = true;
    private (int ActorSlot, CapabilityKey Key)? prioritizedCapability;
    private readonly CapabilityActor[] preparationActors = new CapabilityActor[10];
    private DeferredDispatchProbe? dispatchProbe;
    public object CapabilityPreparationState { get; private set; } = new();

    private readonly record struct CapabilityActor(int Identity, uint Statuses, ushort Origin, uint OriginBattle, bool Present, bool Alive, bool Targetable, bool PresentationReady);
    private readonly record struct MenuProbe(BattleNativeAction Action, ushort Ability, int Target, ushort Targets);

    internal void EnableCapabilityPreparation(CrossoverGuestCapabilityPreparation preparation)
    {
        capabilityPreparation = preparation;
        preparationDirty = true;
    }

    private void InvalidatePreparedCapabilities()
    {
        StopCapabilityPreparation();
        preparationDirty = true;
        CapabilityPreparationState = new();
    }

    internal void StopCapabilityPreparation()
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
        if (capabilityPreparation is null || attack.Visual is not { } visual || ProcessActive)
        {
            return;
        }
        IReadOnlyList<CrossoverGuestAbility> catalog = ReadNativeAbilities();
        Span<CapabilityActor> actors = stackalloc CapabilityActor[10];
        actors.Clear();
        foreach (var actor in host.Actors)
        {
            int slot = actor.Actor.Slot;
            actors[slot] = new(actor.Identity, actor.Actor.Statuses, host.GetOriginSavedStatuses(slot), host.GetOriginBattleStatuses(slot), true, actor.Actor.HitPoints != 0, (actor.Actor.Conditions & 8) != 0, host.IsActorPresentationReady(slot));
        }
        bool limitReady = LimitReady;
        bool actorsChanged = !actors.SequenceEqual(preparationActors);
        if (preparationDirty || preparationPrioritizedOnly != prioritizedOnly || !ReferenceEquals(catalog, preparationCatalog) || !ReferenceEquals(encounter.Items, preparationItems) || !ReferenceEquals(selectedContinuation, preparationContinuation) || preparationLimitReady != limitReady || actorsChanged)
        {
            StopCapabilityPreparation();
            preparationDirty = false;
            preparationPrioritizedOnly = prioritizedOnly;
            preparationCatalog = catalog;
            preparationItems = encounter.Items;
            preparationContinuation = selectedContinuation;
            preparationLimitReady = limitReady;
            actors.CopyTo(preparationActors);
            CapabilityPreparationState = new();
            if (actorsChanged)
            {
                abilityCapabilities.Clear();
                capabilityVersion++;
            }
            MenuProbe[] probes = ReadCapabilityRequests(limitReady).Where(request => !prioritizedOnly || (ActorSlot, AbilityCapabilityKey(request.Ability, request.Target, request.Targets)) == prioritizedCapability).ToArray();
            if (probes.Length != 0)
            {
                capabilityRound = new(probes, CreateProbeCapture(visual.Model));
            }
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
            Dictionary<(BattleNativeAction Action, ushort Targets, int SelectedTarget, bool Zombie), (object QueueKey, Task<string?> Proof)> shared = [];
            foreach (MenuProbe request in current.Requests.OrderByDescending(request => (ActorSlot, AbilityCapabilityKey(request.Ability, request.Target, request.Targets)) == prioritizedCapability))
            {
                var key = AbilityCapabilityKey(request.Ability, request.Target, request.Targets);
                bool zombie = Ff7OriginSavedStatusRules.IsZombie(host.GetOriginSavedStatuses(request.Target));
                // Explicit group geometry and a nonsampling contact schedule leave the selected host slot unused.
                int selected = readForeignGeometry is not null && (request.Action.TargetFlags.GetValueOrDefault() & 2) == 0 ? -1 : request.Target;
                if (!shared.TryGetValue((request.Action, request.Targets, selected, zombie), out var job))
                {
                    object queueKey = (ActorSlot, key);
                    bool urgent = Equals(queueKey, prioritizedCapability);
                    job = (queueKey, capabilityPreparation.Enqueue(queueKey, current.Cancel.Token, (game, assets, stop) => context.ProbeMenu(game, assets, request, zombie, stop), urgent));
                    shared.Add((request.Action, request.Targets, selected, zombie), job);
                }
                current.Results.Add((key, job.QueueKey, job.Proof));
            }
            current.Enqueued = true;
        }
        for (int index = current.Results.Count - 1; index >= 0; index--)
        {
            var result = current.Results[index];
            if (result.Proof.IsCompletedSuccessfully)
            {
                abilityCapabilities[result.Key] = result.Proof.Result;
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
            capabilityPreparation?.Prioritize(result.QueueKey ?? (object)prioritized);
        }
    }

    private Task<string?> ScheduleDispatchProbe(BattleNativeAction action, NativeBattleGraphicsModel model, ImmutableArray<CrossoverNativeMagicTarget> targets, ImmutableArray<CrossoverNativeMagicTarget> contacts, bool allowSingleTargetGeometry = false, Action<string?>? publish = null)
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
        DeferredDispatchProbe dispatch = new(publish);
        dispatch.Proof = capabilityPreparation!.Enqueue(dispatch, dispatch.Cancel.Token, (game, assets, stop) =>
            context.Probe(game, assets, action, contacts[0].HostSlot, contacts[0].Contact, targets, contacts, allowSingleTargetGeometry, stop), urgent: true);
        dispatchProbe = dispatch;
        return dispatch.Result.Task;
    }

    private void PrepareDispatchCapability(DeferredDispatchProbe dispatch)
    {
        if (dispatch.Proof.IsCompletedSuccessfully)
        {
            dispatch.Publish?.Invoke(dispatch.Proof.Result);
            dispatch.Result.TrySetResult(dispatch.Proof.Result);
        }
        else if (dispatch.Proof.IsFaulted)
        {
            Exception error = dispatch.Proof.Exception!.GetBaseException();
            if (IsProbeFailure(error))
            {
                dispatch.Publish?.Invoke(error.Message);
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
                if (!CanSelectTarget(flags, slot) || SourceStatusTargetUnsupportedReason(action, slot) is not null || IsSelectedContinuationTarget(choice.Key, slot))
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
                if (CanSelectTarget(action.TargetFlags!.Value, slot) && ItemOriginStatusUnsupportedReason(action, slot) is null && Request(action, key, slot) is { } request)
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
        // Give each native command category a chance to publish before probing every spell in a larger category.
        return first.GroupBy(request => request.Action.Command).SelectMany(group => group.Select((request, index) => (request, index)))
            .OrderBy(item => item.index).Select(item => item.request).Concat(rest);
    }

    private MenuProbe? Request(BattleNativeAction action, ushort key, int slot)
    {
        ushort targets = AbilityTargetMask(action, slot);
        return targets != 0 && !host.Actors.Any(actor => (targets & (1 << actor.Actor.Slot)) != 0 && !host.IsActorPresentationReady(actor.Actor.Slot)) &&
            !abilityCapabilities.ContainsKey(AbilityCapabilityKey(key, slot, targets)) ? new(action, key, slot, targets) : null;
    }

    private ProbeCapture CreateProbeCapture(NativeBattleGraphicsModel source)
    {
        var hostPlacement = host.VisualPlacement(ActorSlot);
        CrossoverGunbladeHostPlacement placement = new(Ff7BattlePosition.FromVector(hostPlacement.Position), hostPlacement.Yaw);
        var participants = ReadSceneParticipants();
        int[] slots = host.Actors.Select(actor => actor.Actor.Slot).ToArray();
        bool hasGeometry = readForeignGeometry is not null;
        ushort geometrySlots = (ushort)slots.Where(slot => hasGeometry || encounter.GuestAt(slot) is not null).Sum(slot => 1 << slot);
        return new(ActorSlot, limitResource, kit.Limit.Command == 5, source, encounter.CrtRandom, encounter.GlobalRandom, slots, participants, host.Actors.Count(actor => actor.Actor.Slot < 3), geometrySlots,
            CaptureProbeValue(() => CrossoverNativeSpriteRenderer.Camera(host.RenderCameraOutput, placement.Matrix)),
            () => readArenaGeometry is null ? null : CrossoverNativeArena.Read(readArenaGeometry(), placement.Matrix),
            ReadPresentationOwner, slot => ReadAbilityForeign(placement, slot), slot => ReadAbilityAnchor(placement, slot), slot => ReadAbilityTransform(placement, slot),
            slot => CapturePresentationParticipantFallback(slot, ReadPresentationOwner(slot), placement));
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
        internal List<(CapabilityKey Key, object QueueKey, Task<string?> Proof)> Results { get; } = [];
        internal bool Enqueued { get; set; }
    }

    private sealed class DeferredDispatchProbe(Action<string?>? publish)
    {
        internal CancellationTokenSource Cancel { get; } = new();
        internal TaskCompletionSource<string?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task<string?> Proof { get; set; } = null!;
        internal Action<string?>? Publish { get; } = publish;
    }

    private sealed class ProbeCapture(int sourceSlot, NativeBattleGraphicsResource resource, bool readSourcePrograms, NativeBattleGraphicsModel source, NativeCrtRandomState random, NativeGlobalRandomState? globalRandom,
        int[] slots, ImmutableArray<int> participants, int partyCount, ushort geometrySlots, Func<NativeBattleCameraProjection> readProjection, Func<NativeBattleArenaGeometry?> readArena,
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

        internal CapturedProbeContext Complete() => new(sourceSlot, resource, readSourcePrograms, source, random, globalRandom, participants, partyCount, geometrySlots, readProjection,
            arena ?? throw new InvalidOperationException("The guest probe capture is incomplete."), owners.ToImmutableDictionary(), foreign.ToImmutableDictionary(), anchors.ToImmutableDictionary(), transforms.ToImmutableDictionary(), fallbacks.ToImmutableDictionary());
    }

    private sealed class CapturedProbeContext(int sourceSlot, NativeBattleGraphicsResource resource, bool readSourcePrograms, NativeBattleGraphicsModel source, NativeCrtRandomState random, NativeGlobalRandomState? globalRandom,
        ImmutableArray<int> participants, int partyCount, ushort geometrySlots, Func<NativeBattleCameraProjection> readProjection, Func<NativeBattleArenaGeometry?> readArena,
        ImmutableDictionary<int, Func<BattleModelOwner>> owners, ImmutableDictionary<int, Func<CrossoverNativeForeignTarget>> foreign,
        ImmutableDictionary<int, Func<NativeBattleModuleAnchor>> anchors, ImmutableDictionary<int, Func<NativeBattleModelTransform>> transforms, ImmutableDictionary<int, Func<NativeBattleForeignActor>> fallbacks)
    {
        internal string? ProbeMenu(GameAssets game, BattleAssets assets, MenuProbe request, bool zombie, CancellationToken stop)
        {
            BattleNativeAction action = request.Action;
            ImmutableArray<CrossoverNativeMagicTarget> targets = owners.Keys.Where(slot => (request.Targets & (1 << slot)) != 0).Order()
                .Select(slot => new CrossoverNativeMagicTarget(slot, NominalContact(action, owners[slot](), zombie))).ToImmutableArray();
            ImmutableArray<CrossoverNativeMagicTarget> contacts = NominalContactSchedule(action, request.Target, targets);
            return Probe(game, assets, action, request.Target, targets[0].Contact, targets, contacts, allowSingleTargetGeometry: true, stop);
        }

        internal string? Probe(GameAssets game, BattleAssets assets, BattleNativeAction action, int target, NativeBattleContactHalf contact, ImmutableArray<CrossoverNativeMagicTarget> targets, ImmutableArray<CrossoverNativeMagicTarget> contacts, bool allowSingleTargetGeometry, CancellationToken stop)
        {
            CrossoverNativeMagicPresentation program = new(game, resource, assets, sourceSlot, slot => owners[slot](), () => participants,
                ReadParticipant, ReadSceneContext, () => partyCount, sourcePrograms: readSourcePrograms ? game.ReadNativeRenzokukenResources() : default);
            NativeBattleArenaHost? arena = readArena() is { } geometry ? new(geometry) : null;
            CrossoverNativeMagicPresentationState state = program.Begin(source, target, random, contact, action, globalRandom, arena, targets: targets, contacts: contacts);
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
