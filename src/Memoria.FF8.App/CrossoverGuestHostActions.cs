using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestFireHostState(Ff7BattleGuestInvocation Invocation, long HostTick, long Subticks, bool HalfSubtick, CrossoverGunbladeHostPlacement Placement, int TargetRadius, Ff7BattleGuestPhysicalHit Prepared, CrossoverBattleAction? StockAction, [property: System.Text.Json.Serialization.JsonConverter(typeof(CrossoverNativeMagicSnapshotConverter))] CrossoverNativeMagicPresentationState Presentation, bool ContactPublished)
{
    public ImmutableArray<Ff7BattleGuestPhysicalHit> GroupPrepared { get; init; } = [];
    public ImmutableArray<Ff7BattleGuestCompositeContact> CompositePrepared { get; init; } = [];
    public CrossoverGuestItemDebit? ItemCost { get; init; }
    public CrossoverDrawCastReceipt? DrawCast { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CompletionMessage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? PreparedMonsterCard { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestSearchPreparation? Search { get; init; }
    public bool PrepaidMagic { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public NativeBattleGuardianCameraProcess? RenderCameraBanks { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public NativeBattleCameraState? RenderCameraTrack { get; init; }
}
internal sealed record CrossoverGuestCommittedSpell(long Ordinal, ushort Spell, int OriginRow, int DrawQuantity = 0);
internal sealed record CrossoverGuestHostActionsSnapshot(CrossoverBattleStockSnapshot Stock, NativeCrtRandomState? OriginCrtRandom, NativeCrtRandomState CrtRandom, long NextOrdinal, CrossoverGuestFireHostState? Fire)
{
    public ImmutableArray<CrossoverGuestCommittedSpell>? CommittedSpells { get; init; }
    public bool LegacyBattleMaskContinuation { get; init; }
    public CrossoverGuestAudioState? Audio { get; init; }
    public CrossoverGuestItemInventory? Items { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<CrossoverGuestDrawSource>? ConsumedDrawSources { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestLimitLearningSettlement? LimitLearning { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<byte> KnownDrawMagic { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestDrawPolicy? DrawPolicy { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestGuardianProgress? GuardianProgress { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestGuardianCharge? GuardianCharge { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleGil? MiniMogGil { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeVibrationProcessState? VibrationProcess { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverNativeRenzokukenSelection? LimitSelection { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestRenzokukenHostState? Limit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleUiRandomState? LimitUiRandom { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestFallbackState? Fallback { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? AngelWingActive { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverAngelWingTurn? AngelWingTurn { get; init; }

    public CrossoverGuestEncounterSnapshot EncounterState() => new(Stock, OriginCrtRandom, CrtRandom, NextOrdinal, CommittedSpells, LegacyBattleMaskContinuation, Audio, Items) { ConsumedDrawSources = ConsumedDrawSources, LimitLearning = LimitLearning, KnownDrawMagic = KnownDrawMagic, DrawPolicy = DrawPolicy, GuardianProgress = GuardianProgress, GuardianCharge = GuardianCharge, MiniMogGil = MiniMogGil, VibrationProcess = VibrationProcess };
    public CrossoverGuestActorSnapshot ActorState() => new(Fire, LimitSelection, Limit, LimitUiRandom) { Fallback = Fallback, AngelWingActive = AngelWingActive, AngelWingTurn = AngelWingTurn };
}

internal sealed record CrossoverGuestActorSnapshot(CrossoverGuestFireHostState? Fire, CrossoverNativeRenzokukenSelection? LimitSelection, CrossoverGuestRenzokukenHostState? Limit, NativeBattleUiRandomState? LimitUiRandom)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestFallbackState? Fallback { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? AngelWingActive { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverAngelWingTurn? AngelWingTurn { get; init; }
}

/// <summary>One host provider for original attacks and source-owned abilities through the common encounter bridge.</summary>
internal sealed partial class CrossoverGuestHostActions : IFf7BattleGuestAttack, IFf7BattleGuestMagic, IFf7BattleGuestGroupMagic, IFf7BattleGuestCompositeActions, IFf7BattleGuestAbilities, IFf7BattleGuestCamera, IFf7BattleGuestItems, IFf7BattleGuestLimit, IFf7BattleGuestOperation
{
    private readonly CrossoverBattleRoster roster;
    private CrossoverFf8BattleKit kit;
    private readonly BattleAssets assets;
    private readonly NativeGuardianBoostProfile? guardianBoostProfile;
    private readonly Ff7BattleSession host;
    private readonly CrossoverGunbladeHostAttack attack;
    private readonly CrossoverNativeMagicPresentation fireProgram;
    private readonly CrossoverNativeSpriteRenderer compositor;
    private readonly CrossoverGuestEncounter encounter;
    private CrossoverGuestFireHostState? fire;
    private Ff7BattleGuestPhysicalHit? prepared;
    private readonly NativeBattleGraphicsRules graphicsRules;
    private Func<int, Ff7BattleActorGeometry>? readForeignGeometry;

    public CrossoverGuestHostActions(CrossoverBattleRoster roster, CrossoverFf8BattleKit kit, NativeCharacterVitals origin, NativeCrtRandomState? crt, CrossoverGunbladeHostAttack attack, Ff7BattleSession host, GameAssets game, BattleAssets assets, CrossoverGuestHostActionsSnapshot? saved = null, GameplaySaveEconomy? originEconomy = null, ushort? originLimitOptions = null, NativeBattleUiRandomState? originLimitUiRandom = null, GameplayPreferences? preferences = null, CrossoverGuestDrawPolicy? openingDrawPolicy = null)
        : this(roster, kit, attack, host, game, assets, new(roster, origin, host, attack.GlobalRandom, crt, originEconomy, saved?.EncounterState(), preferences, openingDrawPolicy), saved?.ActorState(), originLimitOptions, originLimitUiRandom)
    {
    }

    public CrossoverGuestHostActions(CrossoverBattleRoster roster, CrossoverFf8BattleKit kit, CrossoverGunbladeHostAttack attack, Ff7BattleSession host, GameAssets game, BattleAssets assets, CrossoverGuestEncounter encounter, CrossoverGuestActorSnapshot? saved, ushort? originLimitOptions, NativeBattleUiRandomState? originLimitUiRandom, bool useOpeningKit = false)
    {
        this.roster = roster;
        this.kit = kit;
        angelWing = saved?.AngelWingActive ?? (kit.Statuses.Battle & 0x2000000) != 0;
        this.assets = assets;
        guardianBoostProfile = NativeGuardianBoostResources.Read(game.Resources);
        supportNames = new(() => Memoria.FF8.GameUi.LiveMenuCatalog.ReadInstalled(game));
        this.encounter = encounter;
        abilityCatalog = new((working, currentKit, limits, crisis) => CrossoverGuestAbilityCatalog.Read(assets, working, currentKit, limits, crisis, encounter.DrawPolicy.Rules, encounter.GuardianDamageLimits, encounter.PocketStation));
        graphicsRules = game.ReadNativeBattleGraphicsRules();
        this.attack = attack;
        attack.RequestTriggerVibration = encounter.QueueTriggerVibration;
        this.host = host;
        // Older source saves without input settings use the selected installation's default speed.
        NativeBattleStatusRules sourceStatusRules = assets.ReadNativeStatusRules(encounter.OriginBattleSpeed ?? game.ReadNewGameInputConfiguration().NativeBattleSpeedByte ?? throw new InvalidDataException("Source status timing requires a saved or installed default battle-speed byte."));
        guardianBattleSpeed = sourceStatusRules.BattleSpeed;
        host.BindOriginStatusDurations(sourceStatusRules.Durations.Select(duration => unchecked((short)(4 * (sourceStatusRules.BattleSpeed + 1) * duration))).ToArray());
        ValidateItemQueue();
        fire = saved?.Fire;
        NativeBattleGraphicsResource sourceResource = attack.StandingResource;
        BindLoadoutFamilyResources();
        fireProgram = new(game, sourceResource, assets, ActorSlot, ReadPresentationOwner, ReadSceneParticipants, ReadPresentationParticipant, ReadPresentationSceneContext, () => host.Actors.Count(actor => actor.Actor.Slot < 3), sourcePrograms: CanUseLimitFamily(BattleLimitFamily.Renzokuken) ? game.ReadNativeRenzokukenResources() : default)
        {
            ResolveActionResource = ReadActionSource
        };
        limitResource = ReadLimitFamilyResource(BattleLimitFamily.Renzokuken);
        attack.BindNativeTargetGeometry((placement, slot) => encounter.GuestAt(slot) is null ? null : ReadAbilityForeign(placement, slot));
        limitProgram = new(game, limitResource, graphicsRules);
        limitOptions = originLimitOptions;
        limitUiRandom = limitOptions is null ? null : saved?.LimitUiRandom ?? originLimitUiRandom;
        limitSelection = saved?.LimitSelection ?? CrossoverNativeRenzokukenSelection.Begin(host.RequestId, host.Formation.FormationId);
        limitSelection?.Validate(host.Tick);
        limit = RestoreLimit(saved?.Limit);
        RestoreAngelWingTurn(saved?.AngelWingTurn);
        compositor = new(assets.ReadNativePrimitiveTables(), game.ReadNativeEffectMeshes(), graphicsRules.SummonColors!, game.ReadNativeBattleDefensiveResources, assets.ReadNativeSoftwarePrimitiveTable);
        if (fire is { Presentation.Action: null } legacy)
        {
            byte command = legacy.Invocation.GuestCommand == 4 ? (byte)4 : (byte)2;
            BattleNativeAction original = assets.NativeActions.SingleOrDefault(action => action.Command == command && action.ActionId == legacy.Invocation.GuestAbility) ?? throw new InvalidDataException("The recorded guest action has no original source ability.");
            fire = legacy with { Presentation = legacy.Presentation with { Action = original, GlobalRandom = encounter.GlobalRandom } };
        }
        if (fire is { } active && ((active.Invocation.GuestCommand == 4 && !CrossoverGuestItemInventory.Supports(active.Invocation.GuestAbility)) || active.Presentation.Action is null || ReadActiveAbility(active) != active.Invocation.GuestAbility || active.Invocation.RequestId != host.RequestId || active.Invocation.FormationId != host.Formation.FormationId || active.Invocation.ActorSlot != ActorSlot || !active.Presentation.Action.PresentationOnly && active.Prepared.PreparedContact?.Invocation != active.Invocation || !OwnsActiveCost(active)))
        {
            throw new InvalidDataException("The saved guest spell owner contradicts its native encounter and committed stock.");
        }
        if (fire is not null)
        {
            if ((fire.PreparedMonsterCard.HasValue != ((fire.Invocation.GuestAbility >> 8) == 29)) || IsMonsterOperation(fire.Invocation.GuestAbility) && fire.Presentation.Action is not { PresentationOnly: true })
            {
                throw new InvalidDataException("A mixed monster action has an invalid retained invocation result.");
            }
            fire = fire with { Presentation = CrossoverNativeMagicPresentation.Restore(fire.Presentation, ReadPresentationOwner) };
            if (IsDrawStock(fire.Invocation.GuestAbility))
            {
                completedDrawStock = fire.Invocation.GuestAbility;
            }
        }
        RestoreFallback(saved?.Fallback);
        // A fresh encounter resets spell-use masks and reservations, leaving the admitted stock and junctions intact.
        if (!useOpeningKit)
        {
            this.kit = kit.Reproject(encounter.Working, assets);
            attack.ReprojectKit(this.kit);
        }
        Ff7BattleGuestProjection currentProjection = Projection(this.kit);
        Ff7BattleGuestProjection savedProjection = host.GetGuestProjection(ActorSlot) ?? throw new InvalidDataException("The host guest has no original stat binding.");
        Ff7BattleGuestProjection restoredProjection = savedProjection with
        {
            Dexterity = savedProjection.Dexterity ?? currentProjection.Dexterity,
            Evasion = savedProjection.Evasion ?? currentProjection.Evasion,
            OriginElementDefenses = savedProjection.OriginElementDefenses ?? currentProjection.OriginElementDefenses,
            OriginElementRule = savedProjection.OriginElementRule ?? currentProjection.OriginElementRule,
            OriginStatusResistances = savedProjection.OriginStatusResistances ?? currentProjection.OriginStatusResistances
        };
        if (restoredProjection != currentProjection)
        {
            throw new InvalidDataException("The current host guest stats disagree with its native working magic stock.");
        }
        if (savedProjection != restoredProjection)
        {
            host.ReprojectGuestVitals(ActorSlot, currentProjection);
        }
        host.BindGuestSpeed(ActorSlot, ProjectSpeed(kit.Stats.Speed));
        encounter.Register(this);
    }

    internal void ReprojectWorkingKit()
    {
        kit = kit.Reproject(encounter.Working, assets);
        attack.ReprojectKit(kit);
        host.ReprojectGuestVitals(ActorSlot, Projection(kit));
    }

    private bool OwnsActiveCost(CrossoverGuestFireHostState active)
    {
        if (IsDrawStock(active.Invocation.GuestAbility))
        {
            return active.StockAction is null && active.ItemCost is null && active.DrawCast is null && !active.PrepaidMagic && !active.ContactPublished &&
                active.CompletionMessage is not null && active.Presentation.Action is { Command: 6, MagicId: 15, PresentationOnly: true } &&
                active.Invocation.TargetSlot is >= 4 and <= 9 && active.Presentation.BoundContacts is [{ HostSlot: var source }] && source == active.Invocation.TargetSlot &&
                OwnsDrawStock(active.Presentation.Ability, source);
        }
        BattleNativeAction action = active.Presentation.Action!;
        return (active.Invocation.GuestCommand != 4 || active.Presentation.Command == action.ReadPresentationInvocation().Command) &&
            OwnsAbilityCost(active.Invocation, action, active.StockAction, active.ItemCost, active.DrawCast, active.PrepaidMagic);
    }

    private bool OwnsDrawStock(ushort selection, int source)
    {
        if (selection >= 64)
        {
            var acquisition = new CrossoverGuestDrawnGuardian(selection - 64, kit.RecordRow, host.Formation.FormationId, source);
            return !encounter.GuardianProgress.Drawn.IsDefaultOrEmpty && encounter.GuardianProgress.Drawn.Contains(acquisition);
        }
        return encounter.CommittedSpells.LastOrDefault() is { DrawQuantity: > 0 } drawStock &&
            drawStock.Ordinal == encounter.NextOrdinal - 1 && drawStock.OriginRow == kit.RecordRow && drawStock.Spell == selection;
    }

    private bool OwnsAbilityCost(Ff7BattleGuestInvocation invocation, BattleNativeAction action, CrossoverBattleAction? stockAction, CrossoverGuestItemDebit? itemCost, CrossoverDrawCastReceipt? drawCast, bool prepaidMagic)
    {
        if (prepaidMagic)
        {
            return stockAction is null && itemCost is null && host.GuestMagicPrepaidAbility(ActorSlot) == invocation.GuestAbility;
        }
        if (drawCast is { } draw)
        {
            return stockAction is null && itemCost is null && IsDrawCast(draw.Ability) && draw.SourceSlot == DrawSource(draw.Ability) && draw.SourceSlot is >= 4 and <= 9 && draw.Magic == DrawMagic(draw.Ability) && draw.Magic is >= 1 and <= 56 && draw.Quantity >= 1 && draw.Quantity <= encounter.DrawPolicy.MaximumQuantity && action.Command == 2 && action.ActionId == draw.Magic;
        }
        if (invocation.GuestCommand == 4)
        {
            return stockAction is null && action.Command == 4 && itemCost is { Refunded: false } cost &&
                cost.Selection.ActorSlot == ActorSlot && cost.Selection.AutoPotion == (invocation.Reaction == Ff7BattleGuestReaction.AutoPotion) && cost.Selection.TargetSlot == invocation.TargetSlot && cost.Selection.ItemId == invocation.GuestAbility &&
                cost.Selection.SubmittedAt <= invocation.StartedAt &&
                encounter.Items?.Ledger.Any(debit => !debit.Refunded && debit.Ordinal == cost.Ordinal && debit.Selection == cost.Selection && debit.OriginSlot == cost.OriginSlot) == true;
        }
        if (action.Command != 2)
        {
            return stockAction is null && itemCost is null && (action.Command != 38 || encounter.CurrentGil is not null && encounter.CurrentGil != encounter.OriginalGil);
        }
        if (angelWingCast && processAction is { } wing && ProcessKey(wing) == invocation.GuestAbility || UsesBloodMagic(invocation.GuestAbility))
        {
            return stockAction is null && itemCost is null && drawCast is null;
        }
        return itemCost is null && stockAction is { } stock && stock.Actor.Occurrence == ActorSlot &&
            stock.Target.Occurrence == invocation.TargetSlot && stock.Ability.NativeId == invocation.GuestAbility &&
            encounter.CommittedSpells.Any(cost => cost.Ordinal == stock.Ordinal && cost.OriginRow == stock.OriginRow && cost.Spell == stock.Ability.NativeId) &&
            CrossoverBattleBridge.HasCommittedStock(roster, encounter.Working, stock);
    }

    private static ushort ReadActiveAbility(CrossoverGuestFireHostState active)
    {
        if (active.DrawCast is { } draw)
        {
            return draw.Ability;
        }
        if (active.Presentation.Action is { Command: 6, PresentationOnly: true })
        {
            return (ushort)(DrawStockKey | active.Presentation.Ability);
        }
        if (active.Invocation.Reaction == Ff7BattleGuestReaction.AutomaticGuardian && active.Presentation.Action is { Command: 0, ActionId: 8, AttackType: 5 })
        {
            return 0xF5FF;
        }
        return active.Invocation.GuestCommand == 4 ? active.Presentation.Ability : CrossoverGuestAbilityCatalog.Key(active.Presentation.Action!.Command, active.Presentation.Ability);
    }

    private void ValidateItemQueue()
    {
        if (host.Outcome != Ff7BattleOutcome.Fighting)
        {
            return;
        }
        Ff7BattleSnapshot snapshot = host.Capture();
        Ff7BattleCommandQueueState queue = snapshot.Queue;
        Ff7BattleQueuedCommand[] selected = queue.Ready.Concat(queue.Slots.Select(slot => slot?.Command)).Append(snapshot.PendingGuestDispatch?.Command)
            .OfType<Ff7BattleQueuedCommand>().Where(command => command is { GuestAttack: true, CommandId: (byte)Ff7BattleCommand.Item } && command.ActorSlot == ActorSlot).ToArray();
        foreach (bool autoPotion in new[] { false, true })
        {
            Ff7BattleQueuedCommand[] matching = selected.Where(command => (command.GuestReaction == Ff7BattleGuestReaction.AutoPotion) == autoPotion).ToArray();
            if (encounter.Items?.PendingFor(ActorSlot, autoPotion) is { Selection: { } pending })
            {
                if (matching is not [var command] || command.ActorSlot != pending.ActorSlot || command.Argument != pending.ItemId || System.Numerics.BitOperations.TrailingZeroCount(command.TargetMask) != pending.TargetSlot)
                {
                    throw new InvalidDataException("The saved guest item reservation does not match its one queued action.");
                }
            }
            else if (matching.Length != 0)
            {
                throw new InvalidDataException("A queued guest item has no original stock reservation.");
            }
        }
    }

    public float ViewTranslationY => (PresentedFire?.Presentation.ViewTranslationY ?? 0) * CrossoverGunbladeHostPlacement.OriginToHostScale;
    public void BindForeignGeometry(Func<int, Ff7BattleActorGeometry> geometry)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        if (readForeignGeometry is not null)
        {
            throw new InvalidOperationException("The guest already has a host geometry owner.");
        }
        readForeignGeometry = geometry;
        InvalidatePreparedCapabilities();
        capabilityVersion++;
    }

    public bool SuppressForeignActor(int slot) => PresentedFire?.Presentation.SuppressedForeignSlots.Contains(slot) == true;

    public bool SuppressForeignShadow(int slot)
    {
        if (PresentedFire is not { Presentation.Effect: { } effect } active)
        {
            return false;
        }
        CrossoverNativeMagicParticipant? target = active.Presentation.BoundParticipants.SingleOrDefault(target => target.HostSlot == slot);
        return target is not null && (effect.Graphics.ActorModels.Get(target.Owner).Flags0 & 0x20) != 0;
    }

    public Matrix4x4? ReadForeignPlacement(int hostSlot)
    {
        if (PresentedFire is not { Presentation.Effect: { } effect } active)
        {
            return null;
        }
        CrossoverNativeMagicParticipant? target = active.Presentation.BoundParticipants.SingleOrDefault(target => target.HostSlot == hostSlot);
        return target is null ? null : active.Placement.ResolvePresentationTransform(effect.ForeignPlacement(target.Owner));
    }
    public int ActorSlot => attack.ActorSlot;
    public Guid EncounterId => attack.EncounterId;
    public Ff7BattleGuestInvocation? Invocation => limit?.Invocation ?? fire?.Invocation ?? fallback?.Invocation ?? attack.Invocation;
    public long HostTick => limit?.HostTick ?? fire?.HostTick ?? fallback?.Invocation.StartedAt ?? attack.HostTick;
    public bool ContactPublished => limit is { } current ? current.Program.PublishedContacts > 0 : fallback is null && (fire?.ContactPublished ?? attack.ContactPublished);
    public CrossoverFf8BattleActorVisual? Visual
    {
        get
        {
            CrossoverFf8BattleActorVisual? visual = LimitVisual ?? (PresentedFire is { } current && attack.Visual is { } caster ? CastVisual(caster, current) : attack.Visual);
            int offset = host.RenderActorFloatOffset(ActorSlot);
            return visual is null || offset == 0 ? visual : visual with { OriginToHost = visual.OriginToHost * Matrix4x4.CreateTranslation(0, offset, 0), ShadowGroundOffsetY = offset };
        }
    }
    public ImmutableArray<NativeBattleModuleDraw> Draws => PresentedFire?.Presentation.Draws ?? [];
    public NativeBattleEffectTextureState? Textures => PresentedFire?.Presentation.Textures;
    public CrossoverNativeEffectVisual? EffectVisual
    {
        get
        {
            if (LimitEffectVisual is { } limitVisual)
            {
                return limitVisual;
            }
            if (PresentedFire is not { } current)
            {
                return attack.AttackEffectVisual(compositor);
            }
            NativeBattlePrimitiveFrame? frame = current.Presentation.Effect?.Graphics.PrimitiveFrame;
            NativeBattleStageColor stageColor = current.Presentation.StageColor;
            return new(compositor, current.Presentation.Draws, current.Presentation.Textures, current.Placement.Matrix, CrossoverGunbladeHostPlacement.OriginToHostScale)
            {
                Ordering = frame?.Pending,
                Memory = current.Presentation.Memory,
                PublishedFrame = frame,
                CompletedOverlay = frame?.NextSceneReplaySourceId is not null ? current.Presentation.Effect?.Overlay : null,
                HideArena = current.Presentation.Effect?.HidesHostStage == true,
                NativeSceneProjection = current.Presentation.RenderProjection is not null,
                SkipUnsupportedVisualOperations = current.Presentation.Action is { } action && UsesOrdinaryPresentationBridge(action),
                StageColor = stageColor.Depth is not 0 ? new(graphicsRules.SummonColors!, stageColor.Depth, stageColor.TargetRgb) : null
            };
        }
    }
    public string MagicName(ushort ability) => NativeAbility(ability).Name ?? throw new InvalidDataException("The original ability has no localized source name.");
    public ImmutableArray<NativeBattleModuleDraw> LastSounds { get; private set; } = [];
    public CrossoverGunbladeHostAttack Attack => attack;
    internal CrossoverGuestFireHostState? ActiveAbility => fire;
    public NativeCharacterVitals WorkingStock => encounter.Working;
    public NativeCrtRandomState CurrentCrtRandom => encounter.CrtRandom;

    public CrossoverGuestActorSnapshot CaptureActor()
    {
        if (mixedSlotsChecking || duelCapabilitySelection is not null)
        {
            throw new NotSupportedException("A confirmed native Limit selection cannot be saved while presentation admission is pending.");
        }
        if (mixedSlotsDeal is not null)
        {
            throw new NotSupportedException("A guest Card Slots deal cannot be captured before the turn continues.");
        }
        return new(fire is { } current ? current with { Presentation = CrossoverNativeMagicPresentation.Capture(current.Presentation) } : null, limitSelection, CaptureLimit(), limitUiRandom)
        {
            Fallback = fallback,
            AngelWingActive = angelWing || (kit.Statuses.Battle & 0x2000000) != 0 ? angelWing : null,
            AngelWingTurn = CaptureAngelWingTurn()
        };
    }

    public CrossoverGuestHostActionsSnapshot Capture()
    {
        CrossoverGuestEncounterSnapshot shared = encounter.Capture();
        CrossoverGuestActorSnapshot actor = CaptureActor();
        return new(shared.Stock, shared.OriginCrtRandom, shared.CrtRandom, shared.NextOrdinal, actor.Fire)
        {
            CommittedSpells = shared.CommittedSpells,
            LegacyBattleMaskContinuation = shared.LegacyBattleMaskContinuation,
            Audio = shared.Audio,
            Items = shared.Items,
            ConsumedDrawSources = shared.ConsumedDrawSources,
            LimitLearning = shared.LimitLearning,
            KnownDrawMagic = shared.KnownDrawMagic,
            DrawPolicy = shared.DrawPolicy,
            GuardianProgress = shared.GuardianProgress,
            GuardianCharge = shared.GuardianCharge,
            MiniMogGil = shared.MiniMogGil,
            VibrationProcess = shared.VibrationProcess,
            LimitSelection = actor.LimitSelection,
            Limit = actor.Limit,
            LimitUiRandom = actor.LimitUiRandom,
            Fallback = actor.Fallback,
            AngelWingActive = actor.AngelWingActive,
            AngelWingTurn = actor.AngelWingTurn
        };
    }

    public ImmutableArray<CrossoverGuestAudioReceipt> PeekSoundRequests() => encounter.Audio.Pending;
    public void AcknowledgeSoundRequests(long throughOrdinal) => encounter.Audio = encounter.Audio.Acknowledge(throughOrdinal);
    public bool Supports(Ff7BattleGuestAttackTarget target) => attack.Supports(target);

    public int MagicStock(ushort ability)
    {
        if (kit.Spells.Any(action => action.ActionId == ability))
        {
            return QuoteStockedMagic(ability).Available;
        }
        return ReadOriginAbilities().SingleOrDefault(choice => choice.Key == ability)?.Stock ?? 0;
    }

    private int? StockedSpellResistance(ushort spell)
    {
        return encounter.DrawPolicy.Rules?.RequireBattleMagicForSpell == true
            ? assets.ActionDefinitions.Single(definition => definition.Ability == BattleAbility.Magic && definition.Id == spell).DrawResist
            : null;
    }

    private MagicCastQuote QuoteStockedMagic(ushort spell) => CrossoverBattleBridge.QuoteStockedMagic(encounter.Working, kit, spell, encounter.DrawPolicy.Rules, StockedSpellResistance(spell));

    private MagicCastQuote QuoteStockedMagic(BattleActionDefinition spell) => CrossoverBattleBridge.QuoteStockedMagic(encounter.Working, kit, spell.Id, encounter.DrawPolicy.Rules, spell.DrawResist);

    public bool SupportsMagic(ushort ability, Ff7BattleGuestAttackTarget target) => SupportsAbility(Ff7BattleCommand.Magic, ability, target);

    public Ff7BattleGuestPhysicalHit DescribeMagic(ushort ability)
    {
        CrossoverGuestAbility choice = ReadAngeloSupportAbility(ability) ?? ReadOriginAbilities().Single(choice => choice.Key == ability && choice.NativeAction is not null);
        BattleNativeAction sourceAction = NativeAbility(ability);
        BattleNativeAction mechanics = ProcessActive ? sourceAction with { Statuses1 = sourceAction.Statuses1 & ~0x2000000u } : sourceAction;
        bool search = mechanics is { Command: 240, ActionId: 14, AttackType: 23 };
        BattleNativeAction projected = search ? mechanics with { AttackType = 35, Power = 0 } : mechanics;
        Ff7BattleGuestPhysicalHit description = DescribeOriginAction(projected, choice.AbilityLevel, choice.DamagePercent, choice.GuardianForceDamageLimit);
        if (search)
        {
            description = description with { Attack = description.Attack with { GuestSupportSearch = true } };
        }
        if (IsDrawCast(ability))
        {
            description = ApplyDrawCastScale(description);
        }
        if (encounter.Preferences.InvincibilityOncePerBattle && mechanics.GrantsInvincibility)
        {
            description = description with { Attack = description.Attack with { LimitGuestInvincibility = true } };
        }
        if (ProcessActive && (sourceAction.Statuses1 & 0x2000000) != 0)
        {
            description = description with { Attack = description.Attack with { HasStatusOperation = true, AlwaysHits = sourceAction.StatusAttack == 255, GuestProcessBattleStatuses = sourceAction.Statuses1 & 0x2000000 }, ProcessOperation = new(sourceAction.Statuses1 & 0x2000000, sourceAction.StatusAttack) };
        }
        return angelWingCast && sourceAction.Command == 2 ? AmplifyAngelWingMagic(sourceAction, description, angelWingCurrent is not null) : description;
    }

    private Ff7BattleGuestPhysicalHit DescribeOriginAction(BattleNativeAction action, int? level = null, int damagePercent = 0, int? guardianForceDamageLimit = null)
    {
        return ApplyOriginDamageLimit(CrossoverBattleAbilityRules.Describe(kit, action, level, damagePercent, guardianForceDamageLimit), action, guardianForceDamageLimit);
    }

    private Ff7BattleGuestPhysicalHit ApplyOriginDamageLimit(Ff7BattleGuestPhysicalHit hit, BattleNativeAction action, int? guardianForceDamageLimit = null)
    {
        int maximum = guardianForceDamageLimit ?? NativeBattleDamage.PrimaryHitPointLimit(action.AttackFlags, assets.NativePrimaryDamageLimit, encounter.Tuning.MaximumDamage);
        return hit with { Attack = hit.Attack with { GuestHitPointDamageLimit = maximum } };
    }

    public void PrepareMagic(Ff7BattleGuestPhysicalHit value)
    {
        if (prepared is not null || Invocation is not null || value.PreparedContact is not { Invocation.GuestAbility: > 0 })
        {
            throw new InvalidOperationException("The guest spell already has an active prepared receipt.");
        }
        prepared = value;
    }

    public void Begin(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target)
    {
        if (invocation.GuestCommand == 5)
        {
            BeginLimit(invocation, source, target);
            return;
        }
        if (invocation.GuestCommand == 4)
        {
            BeginItem(invocation, source, target);
            return;
        }
        if (invocation.GuestAbility == 0 || UsesWeaponAttack(invocation.GuestAbility))
        {
            attack.GlobalRandom = encounter.GlobalRandom;
            attack.Begin(invocation, source, target);
            encounter.GlobalRandom = attack.GlobalRandom;
            return;
        }
        // The host stages composite receipts before starting the caster presentation.
        bool composite = !preparedComposite.IsEmpty;
        if (Invocation is not null || prepared is not { PreparedContact: { } receipt } hit || (composite ? receipt.Invocation with { TargetSlot = invocation.TargetSlot } : receipt.Invocation) != invocation ||
            (invocation.Reflected ? !hit.Attack.Reflectable : !composite && !SupportsMagic(invocation.GuestAbility, target)))
        {
            throw new InvalidDataException("The mixed ability requires one prepared native receipt and an admitted target occurrence.");
        }
        BattleNativeAction original = NativeAbility(invocation.GuestAbility);
        CrossoverBattleAction? stockAction = null;
        NativeCharacterVitals reserved = encounter.Working;
        bool prepaidMagic = host.GuestMagicPrepaidAbility(ActorSlot) == invocation.GuestAbility;
        if (original.Command == 2 && !angelWingCast && !IsDrawCast(invocation.GuestAbility) && !prepaidMagic)
        {
            CrossoverBattleAbilityId ability = new(SessionGame.Ff8, CrossoverBattleAbilityKind.Spell, original.ActionId);
            CrossoverBattleActorId targetId = roster.Participants.Single(participant => participant.HostSlot == target.Slot).Combat;
            CrossoverBattleAdmission admission = CrossoverBattleBridge.Prepare(roster, kit, encounter.Working, encounter.NextOrdinal, ability, targetId, encounter.DrawPolicy.Rules, StockedSpellResistance(original.ActionId));
            CrossoverBattleAction action = admission.Action ?? throw new InvalidOperationException(admission.Reason);
            stockAction = action.StockReservation is null ? null : action;
            reserved = admission.Vitals;
        }
        CrossoverGunbladeHostPlacement placement = new(Ff7BattlePosition.FromVector(source.Position), source.Yaw);
        NativeBattleGraphicsModel model = attack.Visual?.Model ?? throw new InvalidDataException("The mixed spell has no loaded native caster.");
        CrossoverNativeMagicPresentationState? program;
        NativeBattleGil? previousGil = encounter.CurrentGil;
        if (original.Command == 38)
        {
            SpendMiniMogGil();
        }
        try
        {
            if (!preparedComposite.IsEmpty)
            {
                program = BeginCompositePresentation(model, invocation, original, preparedComposite, placement);
            }
            else
            {
                ImmutableArray<CrossoverNativeMagicTarget> targets = PresentationTargets(preparedGroup.IsEmpty ? [hit] : preparedGroup, original);
                program = fireProgram.Begin(model, target.Slot, encounter.CrtRandom, targets[0].Contact, original, encounter.GlobalRandom, CreateArena(placement), RetainedProcessOwner(original), ProcessParticipantBindings, RetainedProcessState(original), targets: targets, hostCameraPose: CrossoverBattleCamera.CaptureSummonPose(original, host.RenderCameraOutput, placement), sourceLimitFamily: RetainedCastFamily(original));
            }
        }
        catch (NotSupportedException error) when (CanOmitPresentation(original, error))
        {
            LastPresentationOmission = new(invocation, original.MagicId, error.Message);
            program = null;
        }
        catch
        {
            if (original.Command == 38)
            {
                encounter.CurrentGil = previousGil;
            }
            if (stockAction is not null)
            {
                encounter.Working = CrossoverBattleBridge.ReleaseStock(roster, reserved, stockAction);
            }
            throw;
        }
        processBackground = null;
        CommitProcessCost(original, target.Slot);
        if (ProcessActive)
        {
            encounter.LimitLearning = encounter.LimitLearning.Dispatch(original);
        }
        if (stockAction is not null)
        {
            encounter.Working = CrossoverBattleBridge.CommitStock(roster, reserved, stockAction);
            encounter.CommittedSpells = encounter.CommittedSpells.Add(new(encounter.NextOrdinal, original.ActionId, kit.RecordRow));
            encounter.NextOrdinal++;
            encounter.ReprojectKits(ActorSlot);
        }
        BattlePresentationCallbackStep clock = BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(HostTime(invocation.StartedAt)));
        if (IsDrawCast(invocation.GuestAbility))
        {
            if (preparedDrawCast is not { } draw || draw.Ability != invocation.GuestAbility)
            {
                throw new InvalidDataException("Draw Cast requires its committed source result before presentation.");
            }
            encounter.ConsumeDrawSource(draw.SourceSlot, draw.Magic);
            encounter.DiscoverDrawMagic(draw.Magic);
        }
        if (program is null)
        {
            fallback = new(invocation, original, hit) { StockAction = stockAction, DrawCast = preparedDrawCast, PrepaidMagic = prepaidMagic };
        }
        else
        {
            if (original.Command == 254 && GuardianEffectRules.UsesBoost(original))
            {
                program = program with { GuardianBoost = ReadGuardianBoost(original) };
            }
            fire = new(invocation, invocation.StartedAt, clock.Subticks, clock.HalfSubtick, placement, target.CollisionRadius, hit, stockAction, program, false) { DrawCast = preparedDrawCast, GroupPrepared = preparedGroup, CompositePrepared = preparedComposite, PrepaidMagic = prepaidMagic, Search = preparedSearch };
            encounter.CrtRandom = preparedSearch?.Crt ?? encounter.CrtRandom;
        }
        preparedSearch = null;
        preparedDrawCast = null;
        prepared = null;
        preparedGroup = [];
        preparedComposite = [];
    }

    public Ff7BattleGuestAttackUpdate Advance(long hostTick)
    {
        LastSounds = [];
        if (limit is { } activeLimit)
        {
            return AdvanceLimit(activeLimit, hostTick);
        }
        if (fallback is { } withoutPresentation)
        {
            if (hostTick != withoutPresentation.Invocation.StartedAt + 1)
            {
                throw new InvalidDataException("The guest action without presentation skipped its host contact tick.");
            }
            return FinishWithoutPresentation(withoutPresentation.Invocation, withoutPresentation.Action, withoutPresentation.Prepared, hostTick);
        }
        if (fire is not { } current)
        {
            attack.AttackCrtRandom = encounter.CrtRandom;
            attack.GlobalRandom = encounter.GlobalRandom;
            ushort ability = attack.Invocation?.GuestAbility ?? 0;
            Ff7BattleGuestAttackUpdate update = attack.Advance(hostTick);
            if (update.Hit is { } weaponHit)
            {
                Ff7BattleGuestPhysicalHit resolved = UsesWeaponAttack(ability) ? CrossoverGunbladeHostAttack.ProjectWeaponCommand(weaponHit, (byte)(ability >> 8)) : weaponHit;
                update = update with { Hit = ApplyOriginDamageLimit(resolved, kit.Attack) };
            }
            encounter.GlobalRandom = attack.GlobalRandom;
            encounter.CrtRandom = attack.AttackCrtRandom ?? encounter.CrtRandom;
            if (attack.Visual is { } visual)
            {
                foreach (NativeBattleModuleSound sound in attack.LastModuleSounds)
                {
                    QueueSound(hostTick, CrossoverGuestAudioKind.Module, sound, visual.OriginToHost);
                }
                foreach (NativeBattleAuxiliaryEmission emission in attack.LastAuxiliaryEmissions)
                {
                    if (emission.Sound is ushort sound)
                    {
                        NativeBattleVector point = emission.SoundAnchor ?? throw new InvalidDataException("The original guest auxiliary sound lost its bone position.");
                        QueueSound(hostTick, CrossoverGuestAudioKind.Auxiliary, new(sound, 0, new(point.X, point.Y, point.Z, 0)), visual.OriginToHost);
                    }
                }
                if (attack.LastTriggerSound)
                {
                    NativeBattleGraphicsResource source = attack.StandingResource;
                    NativeBattleVector point = NativeBattlePoseMatrices.ReadBone(visual.Model, source.PoseSource!, 241, 0);
                    byte pan = CrossoverNativeSpriteRenderer.Camera(host.CameraOutput, visual.OriginToHost).ReadPan(point);
                    NativeBattleModuleSound sound = NativeBattleTriggerAudio.Resolve501640(kit.CharacterId, point, pan, graphicsRules.ActorSounds1120);
                    QueueSound(hostTick, CrossoverGuestAudioKind.Trigger, sound, visual.OriginToHost);
                }
            }
            return update;
        }
        if (hostTick != current.HostTick + 1)
        {
            throw new InvalidDataException("The mixed ability advances once per native FFVII host tick.");
        }
        BattlePresentationCallbackStep clock = BattlePresentationTiming.Advance(current.Subticks, current.HalfSubtick, TimeSpan.FromTicks(HostTime(hostTick) - HostTime(current.HostTick)));
        Ff7BattleGuestPhysicalHit? hit = null;
        ImmutableArray<Ff7BattleGuestPhysicalHit> groupHits = [];
        ImmutableArray<int> compositeContacts = [];
        Func<Func<byte>, string>? operationContact = null;
        bool replaceGuardianContacts = false;
        if (clock.Callbacks != 0)
        {
            if (clock.Callbacks != 1)
            {
                throw new InvalidDataException("The mixed ability received multiple native callbacks in one host update.");
            }
            bool sourceInvoked = current.Presentation.Effect?.Invoked == true && !current.Presentation.ReinvokePending;
            bool sourceServiceComplete = current.Presentation.Effect?.ServiceComplete == true && !current.Presentation.ReinvokePending;
            NativeBattleEffectPresentation? cameraOwner = current.Presentation.InitialHostCamera is not null ? current.Presentation.Effect : null;
            NativeBattleGuardianCameraProcess? renderCameraBanks = cameraOwner?.Memory.GuardianCameraProcess;
            NativeBattleCameraState? renderCameraTrack = cameraOwner?.CameraState;
            if (current.Presentation.HostedScan)
            {
                current.Presentation.Effect?.PublishScanInput(scanButtons);
            }
            int presentationTarget = current.Presentation.HostTarget;
            CrossoverNativeMagicPresentationStep next;
            try
            {
                next = fireProgram.Advance(current.Presentation, () =>
                {
                    NativeBattleVector anchor = current.Placement.ResolvePosition(host.GuestEffectTargetAnchor(presentationTarget));
                    return new(anchor.X, anchor.Y, anchor.Z, Word(current.TargetRadius / CrossoverGunbladeHostPlacement.OriginToHostScale));
                }, () =>
                {
                    NativeBattleVector point = current.Placement.ResolvePosition(host.RenderActorPlacement(presentationTarget).Position);
                    short scale = checked((short)NativePrecision53.RoundInteger(current.TargetRadius / CrossoverGunbladeHostPlacement.OriginToHostScale * 4096 / 2000));
                    return new(point, point, 0, 0, scale);
                }, CrossoverNativeSpriteRenderer.Camera(host.RenderCameraOutput, current.Placement.Matrix), readForeignGeometry is null && encounter.GuestAt(presentationTarget) is null ? null : () => ReadAbilityForeign(current.Placement, presentationTarget, deferMesh: true),
                    readGroupForeign: readForeignGeometry is null && current.Presentation.BoundTargets.Any(target => encounter.GuestAt(target.HostSlot) is null) ? null : slot => ReadAbilityForeign(current.Placement, slot, deferMesh: true),
                    hostVibration: encounter.ReadVibrationProcess(), vibrationProfiles: encounter.VibrationProfiles);
            }
            catch (NotSupportedException error) when (current.Presentation.Action is { } action && CanOmitPresentation(action, error))
            {
                LastPresentationOmission = new(current.Invocation, current.Presentation.Action!.MagicId, error.Message);
                if (current.Presentation.Effect is { } effect)
                {
                    effect.Dispose();
                }
                else
                {
                    current.Presentation.Arena?.ClearPresentation();
                }
                NativeBattleGraphicsModel standing = attack.Visual?.Model ?? throw new InvalidDataException("The guest lost its standing model during native casting.");
                attack.ResumeStandingFromCast(standing, current.HostTick, current.Subticks, current.HalfSubtick);
                fire = null;
                return FinishWithoutPresentation(current.Invocation, action, current.Prepared, hostTick);
            }
            encounter.AdoptEffectVibration(next.VibrationProcess);
            if (!sourceInvoked && next.State.Effect?.Invoked == true && !next.State.ReinvokePending)
            {
                AcknowledgeProcessInvocation();
            }
            if (!sourceServiceComplete && next.State.Effect?.ServiceComplete == true && !next.State.ReinvokePending)
            {
                AcknowledgeProcessServiceCompletion();
            }
            if (next.OperationContact && !current.ContactPublished && IsMonsterOperation(current.Invocation.GuestAbility))
            {
                CrossoverGuestFireHostState pending = current;
                operationContact = random => ExecuteMonsterOperation(pending.Invocation.GuestAbility, pending.Invocation.TargetSlot, random, pending.PreparedMonsterCard);
            }
            replaceGuardianContacts = next.State.Action?.SplitOnDefeat == true && current.Presentation.GuardianBoost?.CommittedPercent is null &&
                next.State.GuardianBoost?.CommittedPercent is byte and not 100 && !current.ContactPublished && !next.Contact;
            current = current with { Presentation = next.State, ContactPublished = current.ContactPublished || next.Contact || operationContact is not null, RenderCameraBanks = renderCameraBanks, RenderCameraTrack = renderCameraTrack };
            if (next.Contact && current.Search is { } search)
            {
                current = current with { Search = null, CompletionMessage = CommitAngeloSearch(search, hostTick) };
            }
            if (current.Presentation.GuardianBoost is { } boost)
            {
                limitUiRandom = boost.Random;
            }
            foreach (NativeBattleForeignSequenceRequest sequence in next.Sequences)
            {
                int slot = current.Presentation.BoundParticipants.Single(target => target.Owner == sequence.Owner).HostSlot;
                if (sequence.Kind == NativeBattleForeignSequenceKind.Standing)
                {
                    host.PresentGuestStanding(ActorSlot, slot);
                }
                else if (sequence.Kind == NativeBattleForeignSequenceKind.Hit)
                {
                    host.PresentGuestReaction(ActorSlot, slot);
                }
                else
                {
                    throw new NotSupportedException("The host has no presentation operation for the requested target sequence.");
                }
            }
            encounter.CrtRandom = next.State.Random;
            encounter.GlobalRandom = next.State.GlobalRandom ?? encounter.GlobalRandom;
            LastSounds = next.Sounds;
            foreach (NativeBattleModuleDraw sound in next.Sounds)
            {
                QueueSound(hostTick, CrossoverGuestAudioKind.Module, new(sound.Sound, sound.SoundFlags, sound.Anchor), current.Placement.Matrix);
            }
            foreach (NativeBattleModuleSound sound in next.EffectSounds)
            {
                QueueSound(hostTick, CrossoverGuestAudioKind.Module, sound, current.Placement.Matrix);
            }
            if (next.Contact && current.Presentation.Action?.PresentationOnly != true)
            {
                if (!current.CompositePrepared.IsEmpty)
                {
                    compositeContacts = next.ContactOrdinals;
                }
                else if (current.GroupPrepared.IsEmpty)
                {
                    hit = current.Prepared;
                }
                else
                {
                    groupHits = next.ContactTargets.Select(slot => current.GroupPrepared.Single(value => value.PreparedContact!.Invocation.TargetSlot == slot)).ToImmutableArray();
                }
            }
        }
        current = current with { HostTick = hostTick, Subticks = clock.Subticks, HalfSubtick = clock.HalfSubtick };
        fire = current;
        PublishScanResult();
        if (current.Presentation.Complete && ProcessActive && current.Presentation.Cast.RetainsProcess && current.Presentation.Effect is { Complete: false })
        {
            processBackground = current with { Presentation = current.Presentation with { ContinueBackground = true } };
            fire = null;
        }
        else if (current.Presentation.Complete)
        {
            if (IsMonsterOperation(current.Invocation.GuestAbility) && !current.ContactPublished)
            {
                throw new InvalidDataException("The native monster action completed without its contact.");
            }
            CompleteGuardianAffinity(current.Presentation.Action, IsDrawCast(current.Invocation.GuestAbility));
            attack.ResumeStandingFromCast(current.Presentation.Cast.Model, hostTick, clock.Subticks, clock.HalfSubtick);
            current.Presentation.Effect?.Dispose();
            fire = null;
            activeScan = null;
            selectedContinuation = null;
        }
        return new(hit, fire is null) { GroupHits = groupHits, CompositeContacts = compositeContacts, CompletionMessage = fire is null ? current.CompletionMessage : null, GuardianBoostPercent = current.Presentation.GuardianBoost?.CommittedPercent, ReplaceGuardianContacts = replaceGuardianContacts ? ReplaceBoostedGuardianContacts : null, OperationContact = operationContact };
    }

    public void AdvanceIdle(long hostTick, uint statuses, long? reactionTick)
    {
        if ((statuses & 1) != 0)
        {
            angelWing = false;
        }
        if (processBackground is { } background)
        {
            fire = background;
            processBackground = null;
            Ff7BattleGuestAttackUpdate step = Advance(hostTick);
            processBackground = fire;
            fire = null;
            if (step.Hit is not null || step.GroupHits.Count != 0 || step.CompositeContacts.Count != 0)
            {
                throw new InvalidDataException("An idle source Limit process cannot publish another numerical phase contact.");
            }
            return;
        }
        attack.AdvanceIdle(hostTick, statuses, reactionTick);
    }

    public void CancelAtTerminal()
    {
        CancelProcess();
        selectedContinuation = null;
        limit = null;
        fallback = null;
        if (fire is { } current)
        {
            current.Presentation.Effect?.Dispose();
            NativeBattleGraphicsModel model = current.Presentation.Cast.Model;
            if (current.Presentation.Effect?.Source is { } released)
            {
                model = model with { Flags0 = released.Flags0, Color40 = released.Color40, Color44 = released.Color44, Alpha7 = released.Alpha7 };
            }
            attack.ResumeStandingFromCast(model, current.HostTick, current.Subticks, current.HalfSubtick, completed: false);
            fire = null;
        }
        if (encounter.Items?.PendingFor(ActorSlot) is { Selection: { } pending })
        {
            CancelItem(pending.TargetSlot, pending.ItemId);
        }
        if (encounter.Items?.PendingFor(ActorSlot, autoPotion: true) is { Selection: { } autoPotion })
        {
            CompleteCancelledAutoPotion(autoPotion.ItemId);
        }
        attack.CancelAtTerminal();
        encounter.StopVibration();
    }

    private static long HostTime(long tick) => checked(tick * TimeSpan.TicksPerSecond) / Ff7BattleSession.LogicUpdatesPerSecond;
    private static short Word(float value) => checked((short)NativePrecision53.RoundInteger(value));
    private void QueueSound(long hostTick, CrossoverGuestAudioKind kind, NativeBattleModuleSound sound, Matrix4x4 originToHost)
    {
        if (sound.Pan is null && sound.RawPan is null)
        {
            NativeBattleModuleAnchor anchor = sound.Anchor ?? throw new InvalidDataException("The guest sound has neither an explicit pan nor a native position.");
            sound = sound with { Pan = CrossoverNativeSpriteRenderer.Camera(host.CameraOutput, originToHost).ReadPan(new(anchor.X, anchor.Y, anchor.Z)) };
        }
        encounter.Audio = encounter.Audio.Append(EncounterId, hostTick, kind, sound);
    }
    internal static Ff7BattleGuestProjection Projection(CrossoverFf8BattleKit kit) => new(checked((ushort)kit.MaximumHitPoints), CrossoverGunbladeHostAttack.ProjectLevel(kit.Level), Project(kit.Stats.Luck, 16, 14, 255, 255), Project(kit.Stats.Vitality, 6, 24, 255, 255), Project(kit.Stats.Spirit, 5, 17, 255, 255))
    {
        Dexterity = ProjectSpeed(kit.Stats.Speed),
        Evasion = checked((byte)kit.Stats.Evasion),
        OriginElementDefenses = kit.Stats.ElementDefenses.ToImmutableArray(),
        OriginElementRule = kit.ElementRule,
        OriginStatusResistances = kit.Statuses.Resistances
    };

    internal static byte ProjectSpeed(int speed) => Project(speed, 21, 6, 255, 255);
    private static byte Project(int value, int from, int to, int sourceCap, int targetCap) => checked((byte)(value <= from ? value * to / from : to + (value - from) * (targetCap - to) / (sourceCap - from)));
}
