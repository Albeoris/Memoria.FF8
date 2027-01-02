using System.Numerics;
using Albeoris.Games.FF8.Jsm.Core;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;

namespace Memoria.FF8;

/// <summary>Runs the current native world callbacks and presents their retained scene state.</summary>
internal sealed partial class WorldMapScene : IDisposable
{
    public const double SimulationFps = ModelExchange.WorldFramesPerSecond;
    private const double NativeAngleUnit = 0.0015339808305725455;
    private const double NativeAtanScale = 651.8986206054688;
    private GameSession session;
    private readonly WorldAssets assets;
    internal NativeSalaryTable? SelectedSalaryTable { get; set; }
    internal Func<NativeMenuRules>? ResolveNativeMenuRules { get; set; }
    private readonly ResourceService? resources;
    private readonly IReadOnlyDictionary<int, int> replacements;
    private readonly byte storyByte;
    private WorldTerrainRenderer? renderer;
    internal ICrossoverAppearance? AppearanceProvider { get; set; }
    private readonly WorldPresentation presentation = new();
    private bool disposed;
    private bool rebound;
    public Func<WorldFieldSelection, WorldState, short, NativeWorldSalaryState, Action>? PrepareFieldEntry { get; set; }
    public Func<NativeSalaryResult, NativeSalaryPresentation?, NativeGlobalSoundProcess?, NativeSalaryEffects>? PrepareSalaryEffects { get; set; }
    public Func<uint, uint, uint, uint, NativeGlobalSoundProcess, PreparedGlobalSoundEmission>? PrepareGlobalSound { get; set; }
    public Action<NativeSalaryEffects>? PublishSalaryEffects { get; set; }
    public Func<WorldState, WorldState, NativeGlobalSoundProcess?, NativeWorldMusicLoad?, Func<int, NativeWorldMusicResource>, PreparedChocoboDismountMusic?>? PrepareChocoboDismountMusic { get; set; }
    public Action<PreparedChocoboDismountMusic>? PublishChocoboDismountMusic { get; set; }
    public Action<GlobalSoundRequest>? PublishFootstepSound { get; set; }
    public Action<WorldVehicleSoundFrame>? PublishVehicleSound { get; set; }
    public Func<WorldState, int, RandomEncounterSessionState?, (WorldState World, RandomEncounterSessionState? Encounters)>? ProcessRandomEncounters { get; set; }
    private int encounterMovementMagnitude;
    public Func<bool>? HasPendingBattle { get; set; }
    public Func<int>? ReadBattlePartyCapacity { get; set; }
    public Action<NativeCharacterVitals>? PublishPartySelection { get; set; }
    public WorldState? LastDeparture { get; private set; }
    private int playerMovementSpeedPercent = PlayerMovementSpeed.DefaultPercent;

    public int PlayerMovementSpeedPercent
    {
        get => playerMovementSpeedPercent;
        set => playerMovementSpeedPercent = PlayerMovementSpeed.ValidatePercent(value);
    }

    internal byte BattleReturnFadeStrength => State.NativeFootRuntime?.Rule == NativeFootWorldRuntimeState.BattleReloadRule ? NativeWorldEntryControl.BattleReturnFadeStrength(State.Frame, assets.UsesRemasteredRuntime) : (byte)0;

    private static int ScalePlayerMovement(int movement, int percent) => PlayerMovementSpeed.Scale(movement, percent);

    public WorldMapScene(GameSession session, string gameDirectory, ResourceService? resources = null, NativeSavedWorldFootReturn? battleReload = null, IModelOverrideSource? modelOverrides = null, string? nativeSourceFieldName = null)
    {
        this.session = session;
        this.resources = resources;
        session.State.World?.OrbitCamera?.Validate();
        if (session.State.Scene != SceneKind.WorldMap || session.State.WorldArrival is not WorldTransition arrival)
        {
            throw new InvalidOperationException("A world scene requires its original field-to-world transition.");
        }
        bool battleMode2 = battleReload is not null || session.State.World?.NativeFootRuntime?.Rule == NativeFootWorldRuntimeState.BattleReloadRule;
        battleReload ??= battleMode2 ? session.State.World?.NativeFootRuntime is { Rule: NativeFootWorldRuntimeState.BattleReloadRule } ? session.State.SavedWorld?.FootReturn : null : null;
        bool parkedCarFoot = session.State.World?.NativeFootRuntime?.ParkedCar is not null;
        bool car = !battleMode2 && !parkedCarFoot && (session.State.World?.NativeCarRuntime is not null || session.State.World is null && NativeCarWorldRuntimeState.IsSupportedEntity(unchecked((byte)arrival.Mode)));
        bool chocobo = !battleMode2 && (session.State.World?.NativeChocoboRuntime is not null || session.State.World is null && unchecked((byte)arrival.Mode) == 49);
        bool garden = !battleMode2 && !car && !parkedCarFoot && (session.State.World?.NativeGardenRuntime is not null || session.State.World is null && unchecked((byte)arrival.Mode) == 48);
        bool ragnarok = !battleMode2 && !car && !parkedCarFoot && (session.State.World?.NativeRagnarokRuntime is not null || session.State.World is null && unchecked((byte)arrival.Mode) == 50);
        bool stationFoot = !battleMode2 && session.State.World?.NativeFootRuntime?.StationTrains is not null;
        bool ridingTrain = !car && !garden && !ragnarok && !parkedCarFoot && !stationFoot && (session.State.World?.NativeTrainRuntime is not null || session.State.World is null && IsRidingTrainPacket(arrival));
        bool scripted = !battleMode2 && !car && !garden && !ragnarok && !parkedCarFoot && (session.State.World?.NativeScriptedRuntime is not null || session.State.World is null && NativeWorldScriptedPathState.SupportsPacket(arrival) || ridingTrain);
        byte footEntityType = battleMode2 ? battleReload?.EntityType105 ?? session.State.World!.NativeFootRuntime!.EntityType : session.State.World?.NativeFootRuntime?.EntityType ?? unchecked((byte)arrival.Mode);
        if (!car && !chocobo && !garden && !ragnarok && !scripted && session.State.World is { } restoredFoot)
        {
            NativeFootWorldRuntimeState runtime = restoredFoot.NativeFootRuntime ?? throw new NotSupportedException("Native foot restoration requires executed entity-type loader authority.");
            if (arrival.EntryIndex == 62 && runtime.Rule is not (NativeFootWorldRuntimeState.SavedReloadRule or NativeFootWorldRuntimeState.BattleReloadRule) && !(runtime.Rule == NativeFootWorldRuntimeState.CarDismountRule && runtime.ParkedCar is not null))
            {
                throw new NotSupportedException("Historical entry62 world state has no proved native foot-reload authority.");
            }
        }
        if (!NativeWorldEntityTypes.IsSupportedFoot(footEntityType) && !car && !chocobo && !garden && !ragnarok && !scripted)
        {
            throw new NotSupportedException($"World entity type {unchecked((sbyte)arrival.Mode)} has no implemented original model/control path.");
        }
        int entry = unchecked((sbyte)arrival.EntryIndex);
        if (session.State.SavedWorld is null)
        {
            throw new NotSupportedException("Native saved-world provenance is unknown; original vehicle state must be established before world use.");
        }
        WorldEntryVariables inputs = WorldEntryVariables.Read(session.State);
        assets = new WorldAssets(gameDirectory, resources, modelOverrides, nativeSourceFieldName);
        try
        {
            if (chocobo)
            {
                storyByte = inputs.StoryByte;
                replacements = WorldTerrainSelection.Replacements(session.State.World?.ReplacementMask ?? WorldTerrainSelection.ReplacementMask(inputs.ReplacementFlags, storyByte));
                InitializeChocobo(arrival, inputs);
                return;
            }
            bool ordinaryFoot = !parkedCarFoot && !scripted && !stationFoot && !car && !garden && !ragnarok && footEntityType is 0 or 6;
            NativeWorldAllocationClause? footClause = ordinaryFoot ? assets.ReadWorldAllocationClause(inputs.StoryWord) : null;
            //544860 establishes vehicle indexes from the selected clause's objects; loader-initialized pose2/3 do not establish vehicle presence.
            bool parkedRagnarok = footClause?.ContainsShape(1) == true;
            bool parkedGarden = footEntityType == 0 && !parkedRagnarok && footClause?.ContainsShape(64) == true && footClause.ContainsShape(65);
            bool singleFootClause = ordinaryFoot && footClause is { Index: 7, MinimumStory: 482, MaximumStory: 740 };
            if (!scripted && !stationFoot && !car && !garden && !ragnarok && !parkedGarden && !parkedRagnarok && !parkedCarFoot && !HasSavedParkedCar(session.State.SavedWorld) && !singleFootClause && (footEntityType == 2 ? inputs.StoryWord is < 2140 or >= 2500 : footEntityType == 1 ? inputs.StoryWord is < 34 or >= 205 : footEntityType == 6 ? inputs.StoryWord is < 392 or >= 482 : inputs.StoryWord is >= 34 and < 205 or >= 392))
            {
                throw new NotSupportedException("World entry story lies outside this entity's proved native object/contact clause.");
            }
            NativeSavedWorldFootReturn? reload = null;
            NativeFootWorldRuntimeState? initialFootRuntime = null;
            NativeCarWorldRuntimeState? initialCarRuntime = null;
            NativeSavedWorldCarReturn? carReload = null;
            NativeSavedWorldState? carSavedDeparture = null;
            if (scripted)
            {
                if (session.State.World is not null && session.State.World.NativeScriptedRuntime is null && session.State.World.NativeTrainRuntime is null)
                {
                    throw new NotSupportedException("Native scripted restoration has no executed scripted runtime authority.");
                }
            }
            else if (car)
            {
                if (unchecked((sbyte)arrival.Extra) != -1)
                {
                    throw new NotSupportedException("Native car scripted-route entry is outside the ordinary car contract.");
                }
                if (session.State.World is null)
                {
                    carSavedDeparture = session.State.SavedWorld;
                    if (entry == 62)
                    {
                        carReload = carSavedDeparture.CarReturn ?? throw new NotSupportedException("Native car entry62 requires its actual saved-position owner.");
                        session.SetSavedWorldState(carSavedDeparture.WithSavedCarEntry(unchecked((byte)arrival.Mode)));
                    }
                    else
                    {
                        session.SetSavedWorldState(carSavedDeparture.WithOrdinaryCarEntry(unchecked((byte)arrival.Mode)));
                    }
                }
                else if (session.State.World.NativeCarRuntime is null)
                {
                    throw new NotSupportedException("Native car restoration has no executed vehicle runtime authority.");
                }
            }
            else if (!garden && !ragnarok && !parkedRagnarok && session.State.World is null)
            {
                RequireUnaliasedFootAuxiliary(session.State);
                if (battleReload is not null)
                {
                    battleReload.RequireCompleteFootReload();
                    if (session.State.SavedWorld.FootReturn != battleReload)
                    {
                        throw new InvalidDataException("World battle reload differs from its actual saved physical foot owner.");
                    }
                    reload = battleReload;
                    initialFootRuntime = NativeFootWorldRuntimeState.CreateBattleReload(battleReload);
                }
                else if (entry == 62)
                {
                    reload = session.State.SavedWorld.FootReturn ?? throw new NotSupportedException("World entry62 requires an executed native foot-save receipt.");
                    if (reload.EntityType105 != footEntityType)
                    {
                        throw new NotSupportedException("Native foot reload changes the packet entity type outside this implemented loader contract.");
                    }
                    initialFootRuntime = NativeFootWorldRuntimeState.CreateSavedReload(reload);
                }
                else
                {
                    initialFootRuntime = NativeFootWorldRuntimeState.CreateFirstNormalLoad(session.State.SavedWorld, footEntityType);
                }
                initialFootRuntime.RequireSupportedNormalFoot();
            }
            else if (!garden && !ragnarok && !parkedRagnarok)
            {
                NativeFootWorldRuntimeState runtime = session.State.World!.NativeFootRuntime ?? throw new NotSupportedException("Native foot restoration requires executed entity-type loader authority.");
                runtime.RequireSupportedNormalFoot();
                if (runtime.EntityType != footEntityType)
                {
                    throw new InvalidDataException("The restored native foot entity type differs from its world packet.");
                }
            }
            storyByte = inputs.StoryByte;
            if (parkedRagnarok)
            {
                replacements = WorldTerrainSelection.Replacements(session.State.World?.ReplacementMask ?? WorldTerrainSelection.ReplacementMask(inputs.ReplacementFlags, storyByte));
                InitializeParkedRagnarokFoot(arrival, inputs, battleReload);
                return;
            }
            if (garden)
            {
                replacements = WorldTerrainSelection.Replacements(session.State.World?.ReplacementMask ?? WorldTerrainSelection.ReplacementMask(inputs.ReplacementFlags, storyByte));
                InitializeGarden(arrival, inputs);
                return;
            }
            if (ragnarok)
            {
                replacements = WorldTerrainSelection.Replacements(session.State.World?.ReplacementMask ?? WorldTerrainSelection.ReplacementMask(inputs.ReplacementFlags, storyByte));
                InitializeRagnarok(arrival, inputs);
                return;
            }
            if (scripted)
            {
                if (session.State.World is null)
                {
                    session.SetWorldState(ridingTrain ? CreateTrainRide(arrival, inputs) : CreateScriptedState(arrival, inputs));
                }
                replacements = WorldTerrainSelection.Replacements(State.ReplacementMask);
                if (ridingTrain)
                {
                    ValidateTrainRide(State.NativeTrainRuntime!);
                }
                else
                {
                    ValidateScriptedState(State);
                }
                return;
            }
            if (session.State.World is null)
            {
                if (reload is null && entry != 62 && (uint)entry >= assets.Spawns.Count)
                {
                    throw new InvalidDataException($"Original world spawn {entry} is absent.");
                }
                WorldSpawn spawn = reload is not null || entry == 62 ? default : assets.Spawns[entry];
                int x = carReload?.Pose.X ?? reload?.Pose0.X ?? spawn.X;
                int z = carReload?.Pose.RawZ ?? reload?.Pose0.RawZ ?? spawn.Z;
                int height = carReload?.Pose.Height ?? reload?.Pose0.Height ?? spawn.NativeHeight;
                ushort mask = WorldTerrainSelection.ReplacementMask(inputs.ReplacementFlags, storyByte);
                replacements = WorldTerrainSelection.Replacements(mask);
                WorldGround? ground;
                if (car)
                {
                    WorldGroundSelection initialGround = assets.LookupNativeGround(x, z, replacements, []) ?? throw new NotSupportedException("Original car spawn has no native ground lookup result.");
                    NativeWorldProcess carProcess = session.State.WorldProcess ?? throw new NotSupportedException("Native car loader requires its executed process camera-follow owner.");
                    carProcess.Validate();
                    NativeSavedWorldPose carPose = new(x, z, checked((short)height), carReload?.Pose.Yaw ?? checked((ushort)((spawn.Unknown >> 8) * 16)));
                    NativeWorldFootCameraState carProjection = InitialCarProjection(x, z, height, carReload?.CameraYaw96 ?? (spawn.Unknown & 255) * 16);
                    initialCarRuntime = CreateCarObjectLoader(arrival, inputs, carSavedDeparture!, CreateFreshGroundCache(initialGround.Identity), carProcess, carPose, carProjection);
                    if (carReload is not null)
                    {
                        initialCarRuntime = initialCarRuntime with { AnimationVariant = carReload.AnimationVariant108 };
                    }
                    ground = initialGround.Ground;
                }
                else
                {
                    WorldGroundSelection initialGround = assets.LookupNativeGround(x, z, replacements, []) ?? throw new NotSupportedException("Original foot spawn has no native53EB80 ground lookup result.");
                    NativeWorldProcess process = session.State.WorldProcess ?? throw new NotSupportedException("Native forest loader requires the executed main-loop/camera process history; migrate this save explicitly.");
                    initialFootRuntime = initialFootRuntime! with { GroundCache = CreateFreshGroundCache(initialGround.Identity), PreviousHorizontalInput = PreviousFootHorizontalInput(process, worldLoad: true), Forest = NativeWorldForestState.Create(process.MainLoopCounter, process.CameraCooldown) with { CameraPitch = initialFootRuntime.AnimationVariant == 0 ? (short)-112 : (short)-512 } };
                    ground = initialGround.Ground;
                }
                WorldState initial = new()
                {
                    X = x,
                    Z = z,
                    NativeHeight = height,
                    CameraYaw = carReload?.CameraYaw96 ?? reload?.CameraYaw96 ?? (spawn.Unknown & 255) * 16,
                    OrbitCamera = battleReload is null ? null : session.State.DepartingWorldState?.OrbitCamera,
                    BodyYaw = carReload?.Pose.Yaw ?? reload?.Pose0.Yaw ?? (spawn.Unknown >> 8) * 16,
                    CameraTargetX = x,
                    CameraTargetZ = z,
                    CameraTargetNativeHeight = height - 256,
                    GroundType = ground?.Triangle.GroundType,
                    ReplacementMask = mask,
                    NativeFootRuntime = initialFootRuntime,
                    NativeCarRuntime = initialCarRuntime,
                    EventUi = NativeWorldEventUi.Create()
                };
                if (!car)
                {
                    initial = parkedGarden ? InitializeParkedGarden(initial, arrival, inputs, unchecked((short)-(int)ground!.Value.Height), battleReload) : InitializeNormalFootObjects(initial, inputs);
                    if (!parkedGarden)
                    {
                        initial = initial with { NativeFootRuntime = initial.NativeFootRuntime! with { PriorTerrainOcclusion = ReadFootTerrainOcclusion(initial, initial) } };
                    }
                }
                EnsureContactCertificate(initial);
                session.SetWorldState(initial);
            }
            else
            {
                WorldState restored = car ? CompleteHistoricalCarLoad(State, arrival, inputs) : State;
                replacements = WorldTerrainSelection.Replacements(restored.ReplacementMask);
                if (car)
                {
                    restored.NativeCarRuntime!.Validate();
                    assets.ValidateNativeGroundCache(restored.NativeCarRuntime.GroundCache!, replacements);
                }
                else if (restored.NativeFootRuntime?.NormalObjects is null)
                {
                    restored.NativeFootRuntime!.RequireNativeGroundState();
                    assets.ValidateNativeGroundCache(restored.NativeFootRuntime.GroundCache!, replacements);
                }
                if (parkedGarden)
                {
                    ValidateParkedGarden(restored, arrival, inputs, battleReload);
                }
                if (!EnsureContactCertificate(restored, validateNormalFootProximity: true) && restored.NativeFootRuntime?.NormalObjects is not null)
                {
                    ValidateNormalFootObjects(restored, validateProximity: true, validateGround: true);
                }
                if (stationFoot)
                {
                    ValidateStationTrainResources(restored.NativeFootRuntime!);
                }
                if (!ReferenceEquals(restored, State))
                {
                    session.SetWorldState(restored);
                }
            }
        }
        catch
        {
            assets.Dispose();
            throw;
        }
    }

    private NativeSavedWorldState RestoreParkedBattleFootInputs(WorldState world, WorldEntryVariables inputs, NativeSavedWorldState saved, NativeSavedWorldFootReturn? resident, ref NativeSavedWorldFootReturn? current)
    {
        if (current is null || resident is null || current == resident)
        {
            return saved;
        }
        if (world.NativeFootRuntime is not { Rule: NativeFootWorldRuntimeState.BattleReloadRule } foot ||
            resident.WorldMode != 3 || resident.SourceWorldFrame != foot.ReloadSourceWorldFrame || resident.EntityType105 != foot.EntityType ||
            (foot.BattleReload is { } executed ? executed != resident : resident.AnimationVariant108 != foot.AnimationVariant))
        {
            throw new InvalidDataException("Parked world battle foot allocation differs from its retained reload.");
        }
        if (current.WorldMode == 0 && foot.BattleReload is null ||
            current.WorldMode == 3 && (session.State.RandomEncounters?.Pending is not { Scene: SceneKind.WorldMap } request ||
                request.FieldId != session.State.FieldId || request.Frame != world.Frame || !NativeWorldAllocationCompatibility.CanReloadFootBattle(request.SourceHash, assets.AllocationProgramSha256) ||
                current != NativeSavedWorldFootReturn.RecordBattleDeparture(world, checked((ushort)request.FieldId), inputs.StoryWord, assets.GetNativeMapLocationId(world.X, world.Z))))
        {
            throw new InvalidDataException("Parked world battle foot allocation has no matching current saved-foot write.");
        }
        // A camera save or the next battle departure can replace the slot after allocation.
        current = resident;
        return saved.WithFootReturn(resident);
    }

    public short PlaceId => assets.GetNativeMapLocationId(State.X, State.Z);
    public WorldState State => session.State.World ?? LastDeparture ?? throw new InvalidOperationException("This world scene no longer has a current state.");
    internal string AllocationProgramSha256 => assets.AllocationProgramSha256;
    internal NativeWorldEncounterDefinition? ReadRandomEncounterDefinition(WorldState state) => assets.ReadRandomEncounterDefinition(state.X, state.Z, state.GroundType ?? throw new NotSupportedException("Encounters require native ground."), session.State.DiscProcess!.SavedDisc204);
    public bool IsPresentationDeferred => WorldPresentationReadiness.IsDeferred(State);

    internal static void RequireUnaliasedFootAuxiliary(GameState state)
    {
        // Event base1CFE9B8 aliases saved-world base1CFEEB8 at +108/+110.
        // Reject every typed cell whose physical span overlaps either saved word.
        if (state.EventMemory.Cells.Any(pair => pair.Key < 1392 && (long)pair.Key + pair.Value.Width > 1388))
        {
            throw new NotSupportedException("Native saved-world foot auxiliary bytes overlap an generic event-memory cell.");
        }
    }

    internal void ValidatePreparedSession(GameState candidate)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (rebound || candidate.Scene != SceneKind.WorldMap || candidate.WorldArrival != session.State.WorldArrival || candidate.World != State || candidate.SavedWorld != session.State.SavedWorld || !System.Text.Json.JsonElement.DeepEquals(System.Text.Json.JsonSerializer.SerializeToElement(candidate.WorldEntryMemory), System.Text.Json.JsonSerializer.SerializeToElement(session.State.WorldEntryMemory)) || !System.Text.Json.JsonElement.DeepEquals(System.Text.Json.JsonSerializer.SerializeToElement(candidate.EventMemory), System.Text.Json.JsonSerializer.SerializeToElement(session.State.EventMemory)))
        {
            throw new InvalidOperationException("The committed world session does not match its unused prepared entry.");
        }
    }

    internal void RebindPreparedSession(GameSession committedSession)
    {
        ArgumentNullException.ThrowIfNull(committedSession);
        ValidatePreparedSession(committedSession.State);
        session = committedSession;
        rebound = true;
    }

    public PlayerActionResult Apply(PlayerAction action)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(action);
        ValidateOrbitInput(action);
        if (action.Frames is < 1 or > 30000)
        {
            throw new ArgumentOutOfRangeException(nameof(action), "World action duration must be between one and 30000 simulation frames.");
        }
        if (action.Kind == PlayerActionKind.ReorderPartySlots)
        {
            NativePartyReorderInput.Validate(action);
            PlayerTrigger reorderTrigger = new(PlayerTriggerKind.WorldMap, session.State.FieldId, State.Frame, null, null);
            if (HasPendingBattle?.Invoke() == true || CurrentDialogue is not null || session.CharacterVitals is not { } party)
            {
                return new PlayerActionResult(false, reorderTrigger, 0, "The current world menu does not permit party reordering.");
            }
            session.SetCharacterVitals(NativePartyReorderInput.Apply(party, action));
            return new PlayerActionResult(true, reorderTrigger, 0);
        }
        if (action.Kind == PlayerActionKind.SwitchPartyMembers)
        {
            NativePartySwitchInput.Validate(action);
            NativeCharacterVitals vitals = session.State.CharacterVitals ?? throw new NotSupportedException("Switch requires the saved character owner.");
            byte entry = NewGamePlusPartyPolicy.EffectiveMenuSelection(session.State);
            int capacity = ReadBattlePartyCapacity?.Invoke() ?? BattlePartySelectionPolicy.ResolveCapacity(session.State, Math.Max(3, session.State.GameplayPreferences.BattleAllyCount));
            if (HasPendingBattle?.Invoke() == true || CurrentDialogue is not null || !NativePartySwitchInput.CanExchange(vitals, action.Value, action.Quantity!.Value, entry, capacity))
            {
                return new PlayerActionResult(false, new PlayerTrigger(PlayerTriggerKind.WorldMap, session.State.FieldId, State.Frame, null, null), 0, "The current world menu does not permit this party-member exchange.");
            }
            Action<NativeCharacterVitals> publish = PublishPartySelection ?? throw new NotSupportedException("World Switch requires its shared field-party owner.");
            publish(NativePartySwitchInput.Apply(vitals, action, entry, capacity));
            return new PlayerActionResult(true, new PlayerTrigger(PlayerTriggerKind.WorldMap, session.State.FieldId, State.Frame, null, null), 0);
        }
        if (NativeMagicMenuInput.IsMenuAction(action.Kind))
        {
            return ApplyMagicMenuAction(action);
        }
        if (NativeJunctionMenuInput.IsMenuAction(action.Kind))
        {
            return ApplyJunctionMenuAction(action);
        }
        if (HasPendingBattle?.Invoke() == true)
        {
            return new PlayerActionResult(false, new PlayerTrigger(PlayerTriggerKind.Battle, session.State.FieldId, State.Frame, null, null), 0, "A random battle owns this world scene.");
        }
        if (!float.IsFinite(action.Horizontal) || !float.IsFinite(action.Vertical) || !float.IsFinite(action.CameraHorizontal) || Math.Abs(action.Horizontal) > 1 || Math.Abs(action.Vertical) > 1 || Math.Abs(action.CameraHorizontal) > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(action), "Movement axes must be finite and between -1 and 1.");
        }
        if (action.CameraHorizontal != 0 && action.Kind is not (PlayerActionKind.Move or PlayerActionKind.Wait or PlayerActionKind.WorldButtons))
        {
            throw new ArgumentException("Manual world camera input requires an ordinary Move or Wait action.", nameof(action));
        }
        DialogueState? sourceDialogue = CurrentDialogue;
        bool drawChoice = action.Kind == PlayerActionKind.Choose && State.DrawPoint is { Phase: NativeWorldDrawPointPhase.Choose };
        if (drawChoice && (action.Value < sourceDialogue!.FirstChoice || action.Value > sourceDialogue.LastChoice))
        {
            throw new ArgumentOutOfRangeException(nameof(action), "World Draw selection is outside the current party choices.");
        }
        bool stationChoice = action.Kind == PlayerActionKind.Choose && sourceDialogue is { FirstChoice: not null } && State.NativeTrainRuntime is not null;
        if (stationChoice && action.Value is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(action), "Native world station choices use visible lines1 and2.");
        }
        bool eventChoice = action.Kind == PlayerActionKind.Choose && State.EventUi?.CanAcceptChoice == true;
        if (eventChoice && action.Value is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(action), "World event choices use visible lines 1 and 2.");
        }
        int choiceButtons = State.EventUi?.HasPendingChoice == true ? 0x50D0 : 0;
        bool worldMessageConfirm = sourceDialogue is { CanConfirm: true, FirstChoice: null } && action.Kind == PlayerActionKind.Confirm;
        bool ragnarokCar = State.NativeFootRuntime is not null && State.NativeRagnarokRuntime?.Allocation.SavedCarIndex >= 0;
        bool gardenCar = State.NativeFootRuntime is not null && State.NativeGardenRuntime?.Allocation.SavedCarIndex >= 0;
        bool stationCar = State.NativeFootRuntime?.StationTrains?.Load.SavedVehicleObjects.IsEmpty == false;
        bool worldConfirm = State.NativeFootRuntime is not null || State.NativeChocoboRuntime is not null;
        bool transportConfirm = (worldConfirm || State.NativeGardenRuntime is not null || State.NativeRagnarokRuntime is not null || State.NativeCarRuntime is not null) && action.Kind == PlayerActionKind.Confirm;
        bool ragnarokButtons = State.NativeRagnarokRuntime is not null && State.NativeFootRuntime is null && action.Kind == PlayerActionKind.WorldButtons;
        bool carButtons = (State.NativeCarRuntime is not null || State.NativeFootRuntime?.ParkedCar is not null || stationCar || gardenCar || ragnarokCar) && action.Kind == PlayerActionKind.WorldButtons;
        bool gardenButtons = State.NativeGardenRuntime is not null && State.NativeFootRuntime is null && action.Kind == PlayerActionKind.WorldButtons;
        bool vehicleButtons = ragnarokButtons || carButtons || gardenButtons;
        if (action.WorldButtons != 0 && (action.Kind is not (PlayerActionKind.Move or PlayerActionKind.Wait or PlayerActionKind.WorldButtons) || (action.WorldButtons & ~(choiceButtons | (worldConfirm ? 0x142 : 0x102))) != 0))
        {
            throw new ArgumentException("Ordinary world button levels support camera and map display controls on Move or Wait actions.", nameof(action));
        }
        if (vehicleButtons && action.Value is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(action), "Native world digital button masks require an unsigned WORD.");
        }
        if (vehicleButtons && (action.Value & 0x800) != 0)
        {
            throw new NotSupportedException("The ordinary world menu button requires its native menu transition and buffered input mutation owner.");
        }
        if (State.NativeRagnarokRuntime is not null && State.NativeFootRuntime is null && action.Kind == PlayerActionKind.Move && (action.Horizontal is not (-1 or 0 or 1) || action.Vertical is not (-1 or 0 or 1)))
        {
            throw new NotSupportedException("Ragnarok Move adapts only digital throttle/steering; submit WorldButtons for exact ordinary vertical controls.");
        }
        bool accepted = action.Kind is PlayerActionKind.Move or PlayerActionKind.Wait || stationChoice || drawChoice || eventChoice || transportConfirm || vehicleButtons || worldMessageConfirm;
        int advanced = 0;
        WorldState candidate = State;
        FullMapMarkers? candidateMapMarkers = fullMapMarkers;
        WorldState previousCallback = candidate;
        NativeWorldSalaryState salary = NativeWorldSalaryState.Begin(session.State);
        List<GlobalSoundRequest> salaryRequests = [];
        List<GlobalSoundRequest> footstepSounds = [];
        List<WorldVehicleSoundFrame> vehicleSounds = [];
        List<PreparedChocoboDismountMusic> dismountMusic = [];
        WorldFieldSelection? fieldEntry = null;
        if (accepted)
        {
            for (int index = 0; index < action.Frames; index++)
            {
                previousCallback = candidate;
                candidate = CaptureRagnarokCactuarDrawPhase(candidate);
                candidate = CaptureGardenCactuarDrawPhase(candidate);
                salary = salary.BeginWorldEventCallback();
                int animationEntityType = candidate.NativeFootRuntime?.EntityType ?? (candidate.NativeChocoboRuntime is not null ? 49 : candidate.NativeRagnarokRuntime is not null ? 50 : 0);
                byte animationScriptMode = candidate.EventUi?.ScriptMode ?? throw new NotSupportedException("World texture animation requires the preceding native script mode.");
                salary = salary.AdvanceTextureAnimation(animationEntityType, animationScriptMode);
                bool advanceUi = candidate.NativeScriptedRuntime?.Path.EndpointRequested != true;
                if (advanceUi && candidate.NativeCarRuntime is NativeCarWorldRuntimeState car)
                {
                    salary = salary.PrepareCarVibration(car.EntityType, assets.VibrationBank);
                }
                int priorGraphics = salary.VibrationProcess?.GraphicsSpeed20409F0 ?? throw new NotSupportedException("Native world movement requires its canonical retained graphics magnitude.");
                bool gardenFootAtCallback = candidate.NativeGardenRuntime is not null && candidate.NativeFootRuntime is not null;
                bool ragnarokFootAtCallback = candidate.NativeRagnarokRuntime is not null && candidate.NativeFootRuntime is not null;
                uint buttons = vehicleButtons ? unchecked((uint)action.Value) : (transportConfirm || worldMessageConfirm || drawChoice || eventChoice) && index == 0 ? 0x40u : 0;
                buttons |= action.WorldButtons;
                if (action.Kind == PlayerActionKind.Move)
                {
                    buttons |= action.Vertical == -1 ? 0x80u : action.Vertical == 1 ? 0x10u : 0;
                    buttons |= action.Horizontal == -1 ? 0x2000u : action.Horizontal == 1 ? 0x8000u : 0;
                }
                bool drawActive = candidate.DrawPoint is not null;
                if (drawActive)
                {
                    buttons &= 0x40;
                }
                byte inputScriptMode = salary.EventUi?.ScriptMode ?? throw new NotSupportedException("World controls require the preceding script mode.");
                salary = salary.WithWorldInputSample(buttons);
                WorldState beforeMapSelection = candidate;
                candidate = PrepareMapDisplay(candidate, salary, out byte mapScriptMode);
                if (!ReferenceEquals(candidate, beforeMapSelection))
                {
                    candidateMapMarkers = MapDisplayMode(candidate) == 3 ? CaptureFullMapMarkers(candidate, salary.WorldEntryMemory?.StoryWord ?? WorldEntryVariables.Read(session.State).StoryWord) : null;
                }
                salary = salary.WithWorldScriptMode(mapScriptMode);
                candidate = candidate with { EventUi = salary.EventUi };
                (float horizontal, float vertical) = carButtons || gardenButtons ? ControllerGameplayInput.ReadVehicleAxes(buttons, action.Horizontal, action.Vertical) : (action.Kind == PlayerActionKind.Move ? action.Horizontal : 0, action.Kind == PlayerActionKind.Move ? action.Vertical : 0);
                if (inputScriptMode != 0)
                {
                    horizontal = 0;
                    vertical = 0;
                }
                candidate = AdvanceParkedChocobo(candidate, priorGraphics, ref salary);
                WorldState callbackStart = candidate;
                // Retain configured preferences while automatic callbacks use the native translation scale.
                int movementSpeedPercent = inputScriptMode == 0 && mapScriptMode == 0 && NativeWorldEntryControl.DelayAfterCallback(candidate.Frame + 1, 0) == 0 ? PlayerMovementSpeedPercent : PlayerMovementSpeed.DefaultPercent;
                candidate = AdvanceOrbit(candidate, action, salary.InputHistory, index, inputScriptMode == 0 && mapScriptMode == 0);
                candidate = Step(candidate, movementSpeedPercent, horizontal, vertical, inputScriptMode != 0 ? 0 : action.CameraHorizontal, priorGraphics, buttons, salary.WorldEntryMemory, ref salary, out bool consumeGardenRequest, out NativeGardenWorldObject? boardingTarget, out fieldEntry, out uint movementUnits, out int graphicsSpeed, mapOnly: mapScriptMode == 12, motorButtons: inputScriptMode == 0 ? buttons : 0);
                if (consumeGardenRequest)
                {
                    salary = salary.ConsumeGardenScriptRequest();
                }
                salary = salary.WithGraphicsSpeed(graphicsSpeed);
                WorldState beforeToggle = candidate;
                if (action.CameraSettings is not { Modern: true })
                {
                    candidate = PrepareFootCameraToggle(candidate, salary.InputHistory);
                }
                if (!ReferenceEquals(beforeToggle, candidate))
                {
                    WorldEntryVariables variables = WorldEntryVariables.Read(session.State);
                    salary = salary.WithFootCameraToggle(candidate, checked((ushort)session.State.FieldId), variables.StoryWord, assets.GetNativeMapLocationId(candidate.X, candidate.Z));
                }
                if (candidate.NativeCarRuntime is { } fuelCar)
                {
                    salary = salary.PrepareCarFuel(fuelCar.EntityType, candidate.GroundType ?? throw new NotSupportedException("Native car fuel requires its actual current terrain type."), graphicsSpeed, PrepareFuelMessage);
                    salary = salary.AdvanceCarCameraCooldown(ReadSignedMovementComponent(-vertical) != 0, ReadSignedMovementComponent(-horizontal) != 0);
                    if (candidate.NativeCarRuntime!.Forest is { } carForest)
                    {
                        candidate = candidate with { NativeCarRuntime = candidate.NativeCarRuntime with { Forest = carForest with { CameraCooldown = salary.CarCameraCooldown!.Value } } };
                    }
                }
                else
                {
                    salary = salary.AdvanceFuelMessage(graphicsSpeed);
                }
                WorldState? carTransfer = !drawActive && mapScriptMode != 12 && ragnarokFootBoardingTarget is null ? PrepareGardenCarReboard(candidate, salary) ?? PrepareRagnarokCarBoarding(candidate, salary) ?? PrepareCarDisembark(candidate, salary) ?? PrepareCarGardenReboard(candidate, salary) ?? PrepareCarRagnarokReboard(candidate, salary) ?? PrepareCarReboard(candidate, salary) ?? PrepareStationCarReboard(candidate, salary) : null;
                if (carTransfer is not null)
                {
                    boardingTarget = null;
                }
                if (drawActive)
                {
                    candidate = AdvanceWorldDrawPoint(candidate, action, ref salary, salaryRequests);
                    salary = salary.WithWorldScriptMode(candidate.DrawPoint is null ? (byte)0 : (byte)10);
                }
                else if (advanceUi && (callbackStart.NativeRagnarokRuntime is null || ragnarokFootAtCallback) && (callbackStart.NativeGardenRuntime is null || callbackStart.NativeFootRuntime is not null))
                {
                    byte scriptMode = candidate.NativeChocoboRuntime is not null && candidate.ChocoboDismount is not null ? (byte)7 : ragnarokFootBoardingTarget is not null ? (byte)6 : callbackStart.NativeScriptedRuntime?.Path.Mode ?? (callbackStart.NativeTrainRuntime is not null ? mapScriptMode : (byte)0);
                    //54A7F0 sets2040A40 before54D7E0 for either admitted boarding action; Garden leaves2036B70 unchanged.
                    bool chocoboDismountAdmitted = callbackStart.ChocoboDismount is null && candidate.ChocoboDismount is not null;
                    bool? activity = CompleteNativeTransportActivity(candidate, salary, mapScriptMode != 12 && ragnarokFootBoardingTarget is null, carTransfer is not null || boardingTarget is not null || ragnarokFootBoardingTarget is not null || chocoboDismountAdmitted);
                    if (activity != true && fieldEntry is null && mapScriptMode == 0)
                    {
                        candidate = BeginWorldDrawPoint(candidate, ref salary, salaryRequests);
                    }
                    if (candidate.DrawPoint is null)
                    {
                        fieldEntry = SelectWorldCallback(ref candidate, callbackStart, scriptMode, ref salary, buttons, activity) ?? fieldEntry;
                    }
                    else
                    {
                        salary = salary.WithWorldScriptMode(10);
                    }
                }
                if (carTransfer is not null && fieldEntry is null)
                {
                    salary = salary.WithCarTransferCooldown(carTransfer, candidate.NativeFootRuntime?.Forest?.CameraCooldown);
                    candidate = carTransfer;
                }
                if (stationChoice && fieldEntry is null)
                {
                    NativeTrainWorldRuntimeState train = candidate.NativeTrainRuntime ?? throw new InvalidDataException("Native station choice lost its held train owner.");
                    int station = TrainStation(train.Primary);
                    candidate = action.Value == 1 ? CreateTrainDismount(candidate, station) : (train with { Primary = train.Primary with { Pause = 0 }, StationDeclines = train.StationDeclines.Add(train.Callback) }).ToWorldState(candidate);
                    salary = salary.WithWorldScriptMode(candidate.NativeTrainRuntime is null ? (byte)0 : mapScriptMode);
                }
                if (mapScriptMode != 12 && candidate.NativeScriptedRuntime is null && candidate.NativeTrainRuntime is null)
                {
                    bool currentOcclusion = candidate.NativeFootRuntime is null ? false : candidate.NativeGardenRuntime?.PriorTerrainOcclusion ?? candidate.NativeRagnarokRuntime?.PriorTerrainOcclusion ?? ReadFootTerrainOcclusion(callbackStart, candidate);
                    if (candidate.NativeFootRuntime is not null)
                    {
                        candidate = candidate with { NativeFootRuntime = candidate.NativeFootRuntime with { PriorTerrainOcclusion = currentOcclusion } };
                    }
                    //54B460 follows station handling and runs558D70 in ordinary mode.
                    if (candidate.NativeFootRuntime?.CameraTransition is { } transition)
                    {
                        candidate = candidate with { NativeFootRuntime = transition.Step(candidate.NativeFootRuntime, currentOcclusion) };
                        NativeFootWorldRuntimeState transitionedFoot = candidate.NativeFootRuntime;
                        if (candidate.NativeGardenRuntime is { } parkedGarden)
                        {
                            candidate = candidate with { NativeGardenRuntime = parkedGarden with { AnimationVariant = transitionedFoot.AnimationVariant, Forest = transitionedFoot.Forest!, CameraPitch = transitionedFoot.Forest!.CameraPitch } };
                        }
                        if (candidate.NativeRagnarokRuntime is { } parkedRagnarok)
                        {
                            candidate = candidate with { NativeRagnarokRuntime = parkedRagnarok with { AnimationVariant = transitionedFoot.AnimationVariant, Forest = transitionedFoot.Forest } };
                        }
                    }
                }
                if (mapScriptMode != 12 && candidate.NativeCarRuntime is { CameraTransition: { } carCameraTransition } transitioningCar)
                {
                    NativeWorldForestState forest = transitioningCar.Forest!;
                    var cameraWords = carCameraTransition.StepWords(false, forest.CameraPitch, -341, -7168, transitioningCar.PriorTerrainOcclusion!.Value, false);
                    candidate = candidate with { NativeCarRuntime = transitioningCar with { CameraTransition = cameraWords.Transition, Forest = forest with { CameraPitch = cameraWords.Pitch } } };
                }
                if (mapScriptMode != 12 && candidate.NativeChocoboRuntime is { CameraTransition: { } chocoboCamera } chocobo)
                {
                    NativeGardenWorldRuntimeState objects = chocobo.Objects;
                    var cameraWords = chocoboCamera.StepWords(objects.AnimationVariant == 1, objects.CameraPitch, -341, -7168, collision: false, collisionRearmsPitch: false);
                    candidate = candidate with { NativeChocoboRuntime = chocobo with { CameraTransition = cameraWords.Transition, Objects = objects with { CameraPitch = cameraWords.Pitch, Forest = objects.Forest with { CameraPitch = cameraWords.Pitch } } } };
                }
                bool samplesMovementProgress = fieldEntry?.ReturnsBeforeMovementProgress != true && (candidate.NativeFootRuntime is not null || candidate.NativeCarRuntime is not null || candidate.NativeChocoboRuntime is not null) && candidate.NativeScriptedRuntime is null && candidate.NativeTrainRuntime is null;
                if (samplesMovementProgress)
                {
                    //6519D0 still consumes the retained accepted magnitude when script12 skips the position query.
                    salary = salary.PrepareDrawPointAging(movementUnits).PrepareMovementProgress(movementUnits);
                }
                NativeSalaryResult? salaryResult = samplesMovementProgress ? GameSession.SampleWorldSalary(session.State, salary.SeeD, salary.Economy, movementUnits, SelectedSalaryTable, ResolveNativeMenuRules?.Invoke().SeeDRankPointCap ?? NativeMenuRules.OriginalSeeDRankPointCap) : null;
                NativeSalaryEffects effects;
                if (salaryResult?.Payment is not null)
                {
                    if (PrepareSalaryEffects is null || PublishSalaryEffects is null)
                    {
                        throw new NotSupportedException("Native world salary requires its original UI and global sound producer before commit.");
                    }
                    effects = PrepareSalaryEffects(salaryResult, salary.Presentation, salary.SoundProcess);
                }
                else
                {
                    NativeSalaryPresentation? presentation = salary.Presentation;
                    if (salaryResult?.CloseDisplay == true)
                    {
                        presentation = presentation?.Close() ?? throw new NotSupportedException("Native world salary closure requires its actual retained UI process.");
                    }
                    effects = new NativeSalaryEffects(presentation, salary.SoundProcess, []);
                }
                if (samplesMovementProgress && salary.LearnedAngelo)
                {
                    NativeGlobalSoundProcess process = effects.SoundProcess ?? throw new NotSupportedException("Native Angelo learning requires its global sound allocator.");
                    PreparedGlobalSoundEmission learned = (PrepareGlobalSound ?? throw new NotSupportedException("Native Angelo learning requires its original global sound producer."))(131, 0, 128, 127, process);
                    if (PublishSalaryEffects is null)
                    {
                        throw new NotSupportedException("Native Angelo learning requires its global sound publication handler.");
                    }
                    effects = effects with { SoundProcess = learned.Process, Requests = [.. effects.Requests, learned.Request] };
                }
                //53FAC0 calls49A970 after ordinary body update; its already-requested departure fade returns before that call.
                int vibrationClockUnits = advanceUi ? NativeWorldTextureAnimationState.CallbackClockUnits(animationEntityType, animationScriptMode) : 0;
                salary = salary.Advance(salaryResult, effects.Presentation?.Advance(advanceUi ? 2 : 0), effects.SoundProcess, movementUnits, advanceUi ? 2 : 0, vibrationClockUnits);
                salary = salary.AdvanceWorldEventChoice(eventChoice && index == 0 ? action.Value : null);
                salaryRequests.AddRange(effects.Requests);
                advanced++;
                if (!drawActive && candidate.DrawPoint is null && mapScriptMode != 12 && fieldEntry is null && salary.RandomEncounters?.Pending is null && ProcessRandomEncounters is not null && candidate.NativeChocoboRuntime is null && (candidate.NativeRagnarokRuntime is null || ragnarokFootAtCallback) && (candidate.NativeGardenRuntime is null || gardenFootAtCallback))
                {
                    var encounterResult = ProcessRandomEncounters(candidate, encounterMovementMagnitude, salary.RandomEncounters);
                    candidate = encounterResult.World;
                    salary = salary with { RandomEncounters = encounterResult.Encounters };
                }
                if (salary.EventUi?.ScriptMode == 0 && fieldEntry is null && salary.RandomEncounters?.Pending is null && candidate.NativeChocoboRuntime is not null)
                {
                    candidate = StepChocoboCactuar(candidate);
                }
                if (mapScriptMode != 12 && fieldEntry is null && salary.RandomEncounters?.Pending is null && gardenFootAtCallback && candidate.NativeGardenRuntime is not null)
                {
                    candidate = StepGardenCactuar(candidate, ref salary);
                }
                if (mapScriptMode != 12 && fieldEntry is null && salary.RandomEncounters?.Pending is null)
                {
                    candidate = StepCarGardenObjects(candidate, ref salary);
                    if (salary.RandomEncounters?.Pending is null)
                    {
                        candidate = StepCarRagnarokObjects(candidate, ref salary);
                    }
                }
                if (mapScriptMode != 12 && fieldEntry is null && salary.RandomEncounters?.Pending is null && candidate.NativeFootRuntime?.EntityType == 2)
                {
                    candidate = StepFootType2Cactuar(candidate, ref salary);
                }
                if (mapScriptMode != 12 && fieldEntry is null && salary.RandomEncounters?.Pending is null && ragnarokFootAtCallback && candidate.NativeRagnarokRuntime is not null)
                {
                    candidate = StepRagnarokCactuar(candidate, ref salary);
                }
                if (boardingTarget is not null)
                {
                    if (fieldEntry is not null || salary.RandomEncounters?.Pending is not null)
                    {
                        throw new NotSupportedException("Simultaneous Garden reboarding and field/battle departure requires the native pre-transfer saved-pose transaction.");
                    }
                    candidate = CompleteGardenReboarding(candidate, boardingTarget);
                }
                if (ragnarokFootBoardingTarget is not null)
                {
                    if (fieldEntry is null && salary.RandomEncounters?.Pending is null)
                    {
                        candidate = CompleteRagnarokFootReboarding(candidate);
                    }
                    else
                    {
                        //54D7E0 can select the original first-boarding cabin
                        //before late54B460; save the real pre-takeoff foot/ship owners.
                        ragnarokFootBoardingTarget = null;
                    }
                }
                if (ragnarokFootAtCallback && fieldEntry is null && salary.RandomEncounters?.Pending is null && candidate.NativeRagnarokRuntime is { Transfer: null, TransferCamera: { } camera } parkedShip && candidate.NativeFootRuntime is not null)
                {
                    // Late 554860 refreshes the live projection tables after the ordinary foot callback.
                    NativeRagnarokTransferCamera tables = assets.ReadRagnarokTransferCameraTargets(NativeRagnarokTransferKind.Landing, parkedShip.CurrentGroundHeight!.Value);
                    candidate = candidate with { NativeRagnarokRuntime = parkedShip with { TransferCamera = camera with { ProjectionWords = tables.ProjectionWords, PerspectiveWords = tables.PerspectiveWords } } };
                }
                if (fieldEntry is null && salary.RandomEncounters?.Pending is null)
                {
                    fieldEntry = SelectVehicleCockpit(candidate, ref salary);
                }
                if (mapScriptMode != 12 && fieldEntry is null && candidate.NativeChocoboRuntime is not null && candidate.ChocoboDismount is not null)
                {
                    candidate = CompleteChocoboDismountCallback(candidate, ref salary);
                }
                candidate = candidate with { EventUi = salary.EventUi };
                if (fieldEntry is null && PrepareChocoboDismountMusic?.Invoke(callbackStart, candidate, salary.SoundProcess, dismountMusic.Count == 0 ? null : dismountMusic[^1].Load, assets.ReadMusicFileResource) is { } music)
                {
                    salary = salary.WithSoundProcess(music.Sound);
                    dismountMusic.Add(music);
                }
                if (fieldEntry is null)
                {
                    salary = PrepareFootstepSounds(candidate, salary, footstepSounds);
                    vehicleSounds.Add(WorldVehicleSoundFrame.FromWorld(candidate, graphicsSpeed));
                }
                if (fieldEntry is not null || salary.RandomEncounters?.Pending is not null || candidate.NativeTrainRuntime?.Primary.Pause == -1 || stationChoice || drawChoice || candidate.DrawPoint is { Phase: not NativeWorldDrawPointPhase.Acquiring } || candidate.EventUi?.Windows.Length > 0)
                {
                    break;
                }
            }
        }
        if (fieldEntry is not null)
        {
            if (candidate.NativeScriptedRuntime is null)
            {
                salary = PrepareSavedTerrainFlag(candidate, salary, fieldDeparture: true);
            }
            if (PrepareFieldEntry is null)
            {
                throw new NotSupportedException($"Original world field entry {fieldEntry.Entry.Index}/field{fieldEntry.Entry.FieldId} has no prepared field backend.");
            }
            Action commit = PrepareFieldEntry(fieldEntry, candidate, assets.GetNativeMapLocationId(candidate.X, candidate.Z), salary);
            commit();
            foreach (PreparedChocoboDismountMusic music in dismountMusic)
            {
                PublishChocoboDismountMusic?.Invoke(music);
            }
            PublishFootstepSounds(footstepSounds);
            PublishSalaryEffects?.Invoke(new NativeSalaryEffects(salary.Presentation, salary.SoundProcess, salaryRequests));
            LastDeparture = candidate;
            PlayerActionResult departed = new(true, new PlayerTrigger(PlayerTriggerKind.FieldTransition, fieldEntry.Entry.FieldId, candidate.Frame, null, null), advanced);
            return departed;
        }
        if (accepted)
        {
            session.CommitWorldAction(candidate, salary);
            fullMapMarkers = candidateMapMarkers;
            foreach (PreparedChocoboDismountMusic music in dismountMusic)
            {
                PublishChocoboDismountMusic?.Invoke(music);
            }
            PublishFootstepSounds(footstepSounds);
            foreach (WorldVehicleSoundFrame sound in vehicleSounds)
            {
                PublishVehicleSound?.Invoke(sound);
            }
            if (advanced > 0)
            {
                presentation.Commit(previousCallback, State, PrepareRenderFrame);
            }
            PublishSalaryEffects?.Invoke(new NativeSalaryEffects(salary.Presentation, salary.SoundProcess, salaryRequests));
        }
        else
        {
            session.SetWorldState(candidate);
        }
        PlayerTrigger trigger = session.State.RandomEncounters?.Pending is not null ? new(PlayerTriggerKind.Battle, session.State.FieldId, State.Frame, null, null) : CurrentDialogue is { } dialogue ? new(PlayerTriggerKind.Dialogue, session.State.FieldId, State.Frame, dialogue.MessageId, dialogue.Text) : new(PlayerTriggerKind.WorldMap, session.State.FieldId, State.Frame, null, null);
        PlayerActionResult result = new(accepted, trigger, advanced, accepted ? null : "This original world action is not implemented.");
        return result;

    }

    public byte[] Render(int width, int height, ITriangleRenderer? triangleRenderer = null, float interpolation = 1, Memoria.FF8.Resources.SceneColorGrade colorGrade = default, SceneDirectionalLighting sun = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (renderer is null || renderer.Width != width || renderer.Height != height)
        {
            renderer = new WorldTerrainRenderer(assets, width, height);
        }
        renderer.TriangleRenderer = triangleRenderer;
        renderer.ColorGrade = colorGrade;
        renderer.SceneSun = sun with { Direction = sun.Direction * new Vector3(1, -1, -1) };
        WorldRenderFrame frame = presentation.Sample(State, interpolation, PrepareRenderFrame);
        uint mainLoopCounter = session.State.WorldProcess?.MainLoopCounter ?? throw new NotSupportedException("World presentation requires the executed native main-loop counter.");
        NativeWorldTextureAnimationState animation = session.State.WorldProcess?.TextureAnimation ?? throw new NotSupportedException("World presentation requires its retained texture animation clocks; migrate this save explicitly.");
        // Resource loading uploads base images before the first world animation callback.
        frame = frame with
        {
            TextureAnimation = State.Frame == 0 ? null : animation,
            TerrainReplacementMask = State.ReplacementMask,
            MapDisplayMode = MapDisplayMode(State),
            MapProcessMode = State.EventUi?.ScriptMode ?? throw new NotSupportedException("World map presentation requires the current native process mode."),
            MapFrame = mainLoopCounter,
            AvatarAppearance = frame.AvatarVisible && frame.AvatarModel is not null && State.NativeFootRuntime is { } foot ? SampleFoot(foot.EntityType, frame.AnimationId, mainLoopCounter, AppearanceProvider) : null,
            NativeMainLoopCounter = mainLoopCounter,
            WorldDiscNumber = session.State.DiscProcess?.SavedDisc204,
            EntryFadeStrength = BattleReturnFadeStrength
        };
        if (frame.MapDisplayMode == 3)
        {
            // Older saves can restore an already-open full map from its current world objects.
            FullMapMarkers markers = fullMapMarkers ??= CaptureFullMapMarkers(State, WorldEntryVariables.Read(session.State).StoryWord);
            frame = frame with { MapLocations = markers.Locations, MapVehicles = markers.Vehicles };
        }
        return renderer.Render(frame, replacements);
    }

    internal static CrossoverActorMesh? SampleFoot(int entity, int animation, long frame, ICrossoverAppearance? provider)
    {
        if (provider is null || !NativeWorldEntityTypes.IsSupportedFoot(entity))
        {
            return null;
        }
        // The script's controlled shape is independent of the order of the battle party.
        int character = entity switch
        {
            0 => (int)CharacterId.Squall,
            1 => (int)CharacterId.Laguna,
            2 => (int)CharacterId.Zell,
            6 => (int)CharacterId.Selphie,
            _ => throw new NotSupportedException($"Unknown world character shape {entity}.")
        };
        return provider.HasCharacter(character) ? provider.Sample(character, animation == 1 ? CrossoverMotion.Running : CrossoverMotion.Standing, frame) : null;
    }

    private WorldRenderFrame PrepareRenderFrame(WorldState state)
    {
        if (WorldPresentationReadiness.IsDeferred(state))
        {
            throw new NativeWorldPresentationDeferredException("World presentation awaits its allocation's first actual callback.");
        }
        WorldRenderFrame frame = ApplyOrbitProjection(state, PrepareLogicalRenderFrame(state));
        return frame with { Shadows = CaptureShadows(state, frame) };
    }

    private WorldRenderFrame PrepareLogicalRenderFrame(WorldState state)
    {
        if (state.NativeFootRuntime is { StationTrains: { } source, StationTrainProcess.ProjectionCamera: null })
        {
            return PrepareTrainFrame(source.ToWorldState(state));
        }
        if (state.NativeTrainRuntime is not null)
        {
            return PrepareTrainFrame(state);
        }
        if (state.NativeScriptedRuntime is not null)
        {
            return PrepareScriptedFrame(state);
        }
        if (state.NativeRagnarokRuntime is not null)
        {
            WorldRenderFrame frame = PrepareRagnarokFrame(state);
            if (state.ChocoboDismount is { ParkedAnimation: { } animation } transfer)
            {
                int mount = state.NativeRagnarokRuntime.Allocation.MountIndex;
                int companion = state.NativeRagnarokRuntime.Allocation.CompanionIndex;
                return AddDismountModels(frame, AsGardenObject(state.NativeRagnarokRuntime.Objects[mount]), mount, companion, animation, transfer);
            }
            return frame;
        }
        if (state.NativeGardenRuntime is not null)
        {
            WorldRenderFrame frame = PrepareGardenFrame(state);
            return state.ChocoboDismount is { ParkedAnimation: { } animation } transfer ? AddDismountModels(frame, state.NativeGardenRuntime, animation, transfer) : frame;
        }
        if (state.NativeChocoboRuntime is not null)
        {
            return PrepareChocoboFrame(state);
        }
        EnsureContactCertificate(state, validateNormalFootProximity: true);
        WorldCamera camera = FootCamera(state);
        NativeWorldFootCameraState? drawnCamera = state.NativeCarRuntime?.ProjectionCamera ?? state.NativeFootRuntime?.StationTrainProcess?.ProjectionCamera ?? state.NativeFootRuntime?.NormalObjects?.Camera;
        if (drawnCamera is not null)
        {
            //558D70 runs after drawing. Retain the actual projection for this
            //presented callback while the live words prepare the next one.
            camera = WorldCamera.Foot(drawnCamera.Yaw, 2048, projectionDistance: drawnCamera.ProjectionDistance) with { TargetPosition = new Vector3(drawnCamera.TargetX, -drawnCamera.TargetNativeHeight, drawnCamera.TargetRawZ), NativePitch = drawnCamera.Pitch, NativeOffsetY = drawnCamera.OffsetY, NativeOffsetZ = drawnCamera.OffsetZ, ParticleProjection = NativeWorldPathProjectionCertificate.CreateFoot(drawnCamera) };
        }
        WorldSky sky = WorldTerrainSelection.SelectSky(assets.Skies, state.X, state.Z, storyByte);
        Vector3 position = new(state.X, -state.NativeHeight, state.Z);
        IReadOnlyList<NativeWorldStaticModelDraw>? models = state.NativeCarRuntime is NativeCarWorldRuntimeState car ? ReadCarModels(state, position, car) : state.NativeFootRuntime?.ParkedCar is not null ? ReadParkedCarModels(state) : state.NativeFootRuntime?.StationTrains is not null ? ReadStationTrainModels(state) : state.NativeFootRuntime?.NormalObjects is not null ? ReadNormalFootObjectModels(state) : null;
        NativeCarWorldRuntimeState? presentationCar = state.NativeCarRuntime ?? state.NativeFootRuntime?.ParkedCar?.Car;
        IReadOnlyList<NativeWorldAnimatedModelDraw>? animated = presentationCar?.RagnarokObjects is not null ? ReadCarRagnarokAnimatedModels(state, presentationCar) : null;
        WorldRenderFrame ordinaryFrame = new(position, state.BodyYaw * MathF.Tau / 4096, state.AnimationId, state.AnimationCounter >> 4, camera, sky, state.NativeCarRuntime is null && state.GroundType is null or > 5, AvatarModel: state.NativeCarRuntime is null ? assets.GetFootModel(state.NativeFootRuntime!.EntityType) : null, StaticModels: models, Forest: state.NativeFootRuntime?.Forest ?? state.NativeCarRuntime?.Forest, AnimatedModels: animated);
        return state.ChocoboDismount is { ParkedAnimation: { } parkedAnimation } escape && presentationCar?.GardenObjects is { } carGarden
            ? AddDismountModels(ordinaryFrame, carGarden, parkedAnimation, escape)
            : ordinaryFrame;
    }

    private static int? PreviousFootHorizontalInput(NativeWorldProcess process, bool worldLoad = false)
    {
        if (process.InputHistory is not { } input)
        {
            return null;
        }
        ushort? buttons = worldLoad ? input.PreviousButtonsAfterWorldLoad : input.CurrentButtons;
        return buttons is null ? null : (buttons & 0x8000) != 0 ? 1 : (buttons & 0x2000) != 0 ? -1 : 0;
    }

    private NativeWorldGroundCacheState CreateFreshGroundCache(NativeWorldGroundIdentity ground)
    {
        NativeWorldGroundSelectionState? selection = session.State.WorldProcess?.GroundSelection;
        if (selection is null && session.State.DepartingWorldState is { } departure)
        {
            NativeWorldGroundCacheState? retained = departure.NativeFootRuntime?.GroundCache ?? departure.NativeCarRuntime?.GroundCache ?? departure.NativeTrainRuntime?.GroundCache ?? departure.NativeScriptedRuntime?.GroundCache ?? departure.NativeGardenRuntime?.GroundCache ?? departure.NativeRagnarokRuntime?.GroundCache ?? departure.NativeChocoboRuntime?.GroundCache;
            selection = retained is null ? null : NativeWorldGroundSelectionState.FromCache(retained);
        }
        return NativeWorldGroundCacheState.CreateFresh(ground, processSelection: selection);
    }

    private WorldState Step(WorldState before, int movementSpeedPercent, float horizontal, float vertical, float cameraHorizontal, int priorGraphicsSpeed, uint buttons, NativeWorldEntryMemory? entryMemory, ref NativeWorldSalaryState salary, out bool consumeGardenRequest, out NativeGardenWorldObject? boardingTarget, out WorldFieldSelection? fieldEntry, out uint salaryMovementUnits, out int graphicsSpeed, bool mapOnly = false, uint? motorButtons = null)
    {
        encounterMovementMagnitude = 0;
        consumeGardenRequest = false;
        boardingTarget = null;
        if (before.NativeTrainRuntime is not null)
        {
            return StepTrainRide(before, horizontal, vertical, priorGraphicsSpeed, out fieldEntry, out salaryMovementUnits, out graphicsSpeed);
        }
        if (before.NativeScriptedRuntime is not null)
        {
            // Native53FAC0 does not call6519D0 for scripted entities16..22/65/66.
            salaryMovementUnits = 0;
            graphicsSpeed = before.NativeScriptedRuntime.Path.EndpointRequested ? priorGraphicsSpeed : 0;
            return StepScripted(before, buttons, out fieldEntry, (node, camera, origin) => NativeWorldPathProjectionCertificate.Create(camera, origin, before.NativeScriptedRuntime.Path.EntityType).ProjectNode(node));
        }
        if (before.NativeFootRuntime is null && (before.NativeCarRuntime is not null || before.NativeGardenRuntime is not null || before.NativeRagnarokRuntime is not null))
        {
            cameraHorizontal = NativeVehicleCamera.ReadManualCameraDirection(motorButtons ?? buttons, cameraHorizontal);
        }
        if (before.NativeCarRuntime is not null)
        {
            // Original5573C0 admits manual vehicle camera offset14 only for variant1.
            return StepCar(before, movementSpeedPercent, horizontal, vertical, cameraHorizontal, priorGraphicsSpeed, ref salary, out fieldEntry, out salaryMovementUnits, out graphicsSpeed, mapOnly);
        }
        if (before.NativeChocoboRuntime is not null)
        {
            fieldEntry = null;
            return StepChocobo(before, movementSpeedPercent, horizontal, vertical, cameraHorizontal, priorGraphicsSpeed, ref salary, out salaryMovementUnits, out graphicsSpeed, mapOnly);
        }
        if (before.NativeRagnarokRuntime is not null && before.NativeFootRuntime is null)
        {
            return StepRagnarok(before, movementSpeedPercent, cameraHorizontal, priorGraphicsSpeed, buttons, entryMemory!, ref salary, out consumeGardenRequest, out fieldEntry, out salaryMovementUnits, out graphicsSpeed, mapOnly, motorButtons ?? buttons);
        }
        if (mapOnly && before.NativeFootRuntime is not null)
        {
            return StepFoot(before, movementSpeedPercent, horizontal, vertical, cameraHorizontal, priorGraphicsSpeed, ref salary, out fieldEntry, out salaryMovementUnits, out graphicsSpeed, mapOnly: true);
        }
        if (before.NativeRagnarokRuntime is not null)
        {
            return StepRagnarokFoot(before, movementSpeedPercent, horizontal, vertical, cameraHorizontal, priorGraphicsSpeed, entryMemory!, ref salary, out consumeGardenRequest, out fieldEntry, out salaryMovementUnits, out graphicsSpeed);
        }
        if (before.NativeGardenRuntime is not null && before.NativeFootRuntime is null)
        {
            return StepGarden(before, movementSpeedPercent, horizontal, vertical, cameraHorizontal, priorGraphicsSpeed, buttons, entryMemory!, ref salary, out consumeGardenRequest, out fieldEntry, out salaryMovementUnits, out graphicsSpeed, mapOnly);
        }
        if (before.NativeGardenRuntime is not null)
        {
            return StepGardenFoot(before, movementSpeedPercent, horizontal, vertical, cameraHorizontal, priorGraphicsSpeed, entryMemory!, ref salary, out consumeGardenRequest, out boardingTarget, out fieldEntry, out salaryMovementUnits, out graphicsSpeed);
        }
        return StepFoot(before, movementSpeedPercent, horizontal, vertical, cameraHorizontal, priorGraphicsSpeed, ref salary, out fieldEntry, out salaryMovementUnits, out graphicsSpeed, mapOnly);
    }

    private WorldState StepFoot(WorldState before, int movementSpeedPercent, float horizontal, float vertical, float cameraHorizontal, int priorGraphicsSpeed, ref NativeWorldSalaryState salary, out WorldFieldSelection? fieldEntry, out uint salaryMovementUnits, out int graphicsSpeed, bool mapOnly = false)
    {
        int inputX = Math.Sign(horizontal);
        //53FAC0 seeds24 on the first normal loader callback and decrements before559140.
        //Frame is the actual callback age: callbacks1..23 retain the native zero-input hold.
        if (NativeWorldEntryControl.DelayAfterCallback(before.Frame + 1, 0) > 0)
        {
            horizontal = 0;
            vertical = 0;
            cameraHorizontal = 0;
        }
        fieldEntry = null;
        NativeFootWorldRuntimeState foot = before.NativeFootRuntime!;
        foot.RequireNativeGroundState();
        NativeWorldForestState forest = foot.Forest!;
        (int componentX, int componentZ) = ReadFootMovementComponents(horizontal, vertical);
        int localX = (16 * componentX) >> 6;
        int localZ = (16 * componentZ) >> 6;
        (int nativeMoveX, int nativeGraphicsMoveZ) = Rotate(localX, localZ, before.CameraYaw);
        // Native speed latches drive fuel, vibration and presentation; scale only the ground-query translation.
        int nativeGraphicsSpeed = NativeWorldVectorMagnitude.Truncate(nativeMoveX, 0, nativeGraphicsMoveZ);
        int moveX = ScalePlayerMovement(nativeMoveX, movementSpeedPercent);
        int graphicsMoveZ = ScalePlayerMovement(nativeGraphicsMoveZ, movementSpeedPercent);
        bool moving = moveX != 0 || graphicsMoveZ != 0;
        int bodyYaw = before.BodyYaw;
        bool dampCamera = !moving;
        if (moving)
        {
            int desired = WrapYaw(NativeRound(Math.Atan2(-graphicsMoveZ, moveX) * NativeAtanScale) + 1024 + (foot.GroundYaw!.Value >> 1));
            int delta = YawDelta(desired, bodyYaw);
            if (Math.Abs(delta) <= 256)
            {
                bodyYaw = desired;
            }
            else
            {
                bodyYaw = WrapYaw(bodyYaw + (delta > 0 ? 512 : -512));
                dampCamera = true;
            }
        }
        // Native557A90 offset14 takes precedence over automatic follow/damping.
        int velocity = FootCameraVelocity(before, bodyYaw, dampCamera, cameraHorizontal);
        int cameraYaw = WrapYaw(before.CameraYaw + (velocity >> 3));
        int targetX = (before.X + NearWrapped(before.CameraTargetX, before.X, 262144)) >> 1;
        int targetZ = (before.Z + NearWrapped(before.CameraTargetZ, before.Z, 196608)) >> 1;
        int targetHeight = (3 * before.CameraTargetNativeHeight + before.NativeHeight - 256) >> 2;
        byte currentGroundType = before.GroundType ?? throw new NotSupportedException("Native forest camera/emission requires the current selected polygon type.");
        NativeWorldProcess process = session.State.WorldProcess ?? throw new NotSupportedException("Native forest camera has no executed process history.");
        bool priorTerrainOcclusion = before.NativeRagnarokRuntime is { } parkedRagnarok ? parkedRagnarok.PriorTerrainOcclusion ?? throw new NotSupportedException("Parked Ragnarok foot camera lost its previous native terrain-render occlusion owner.") : before.NativeGardenRuntime is { } parkedGarden ? parkedGarden.PriorTerrainOcclusion ?? throw new NotSupportedException("Parked Garden foot camera lost its previous native terrain-render occlusion owner.") : foot.PriorTerrainOcclusion ?? throw new NotSupportedException("Native foot camera requires its previous terrain-render occlusion owner; migrate this save explicitly.");
        NativeForestCameraResult cameraStep = foot.AnimationVariant == 0 ? (process with { CameraCooldown = forest.CameraCooldown }).StepNormalFootCamera(forest.CameraPitch, currentGroundType, priorTerrainOcclusion, held8: moving) : new NativeForestCameraResult(forest.CameraPitch, process with { CameraCooldown = forest.CameraCooldown });
        graphicsSpeed = nativeGraphicsSpeed;
        if (mapOnly)
        {
            salaryMovementUnits = (uint)(foot.MovementMagnitude20409F4 ?? throw new NotSupportedException("Full map requires the preceding accepted movement magnitude; run a normal callback before using this historical save.")) / 8;
            foot = foot with { Forest = forest with { CameraPitch = cameraStep.Pitch, CameraCooldown = cameraStep.Process.CameraCooldown } };
            if (foot.NormalObjects is not null)
            {
                //53FAC0 still runs545480 and54E650 in full-map mode12.
                foot = StepNormalFootObjects(before with { CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot });
                foot = CompleteNormalFootObjectCallback(foot, before.X, before.Z, before.NativeHeight);
            }
            if (foot.ParkedCar is { } mapParked)
            {
                NativeCarWorldRuntimeState mapCar = StepCarObjects(before with { CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot }, mapParked.Car, foot.EntityType);
                foot = foot with { ParkedCar = mapParked with { Car = CompleteCarObjectCallback(mapCar, before.X, before.Z, before.NativeHeight) } };
            }
            WorldState mapFoot = before with { Frame = before.Frame + 1, BodyYaw = bodyYaw, CameraYaw = cameraYaw, CameraVelocity = velocity, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot };
            mapFoot = CompleteFootBackgroundRails(StepFootBackgroundRails(mapFoot));
            return CompleteMapFootMotor(mapFoot, salary.InputHistory!.CurrentButtons);
        }
        foot = foot with { Forest = forest with { CameraPitch = cameraStep.Pitch, CameraCooldown = cameraStep.Process.CameraCooldown } };
        NativeWorldFootAnimationResult animationStep = StepFootAnimationDraw(before, foot, bodyYaw, cameraYaw, targetX, targetZ, targetHeight, moving, salary.ForcedAnimationC76628);
        forest = animationStep.Forest;
        int animation = animationStep.Animation;
        int animationCounter = animationStep.Counter;
        short particlePitch = before.NativeRagnarokRuntime?.Objects[0].Pitch ?? 0;
        short particleRoll = before.NativeRagnarokRuntime?.Objects[0].Roll ?? 0;
        NativeWorldWaterStepResult waterStep = forest.EmitFootWaterStep(currentGroundType, animation, animationCounter, salary.WaterStepEdges2045C7C, new(before.X, before.NativeHeight, -before.Z), particlePitch, checked((short)bodyYaw), particleRoll, assets.ForestTables.Effects);
        forest = waterStep.Forest;
        salary = salary.WithWaterStepEdges(waterStep.Edges);
        forest = forest.EmitWaterSplash(currentGroundType, animation, animationCounter, 8, new(before.X, before.NativeHeight, -before.Z), assets.ForestTables.Random, assets.ForestTables.AllEffects);
        NativeWorldContactSpark? contactSpark = CaptureFootContactSpark(before, ref salary);
        forest = forest.Advance(currentGroundType, before.X, before.NativeHeight, before.Z, bodyYaw, priorGraphicsSpeed, assets.ForestTables.Random, assets.ForestTables.AllEffects, contactSpark) with { CameraPitch = cameraStep.Pitch, CameraCooldown = cameraStep.Process.CameraCooldown };
        foot = foot with { Forest = forest };
        if (foot.EntityType == 2 && NativeWorldEntryControl.DelayAfterCallback(before.Frame + 1, 0) == 0)
        {
            //53FAC0 calls54A7F0 after5472C0/550070 and before the ground query.
            foot = foot with { NormalObjects = foot.NormalObjects! with { ForcedAnimationC76628 = -1 } };
        }
        if (NativeWorldEntryControl.DelayAfterCallback(before.Frame + 1, 0) == 0)
        {
            salary = salary.WithForcedAnimation(-1);
        }
        WorldState? gardenCameraState = null;
        WorldState? ragnarokCameraState = null;
        if (before.NativeGardenRuntime is not null)
        {
            NativeWorldInputHistory input = salary.InputHistory ?? throw new InvalidDataException("Parked Garden movement requires the current world input sample.");
            gardenCameraState = PrepareGardenFootCallback(StepFootBackgroundRails(before with { BodyYaw = bodyYaw, CameraYaw = cameraYaw, CameraVelocity = velocity, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot }), input);
            before = before with { NativeGardenRuntime = gardenCameraState.NativeGardenRuntime };
            foot = gardenCameraState.NativeFootRuntime!;
        }
        if (before.NativeRagnarokRuntime is not null)
        {
            NativeWorldInputHistory input = salary.InputHistory ?? throw new InvalidDataException("Parked Ragnarok movement requires the current world input sample.");
            ragnarokCameraState = PrepareRagnarokFootCallback(StepFootBackgroundRails(before with { BodyYaw = bodyYaw, CameraYaw = cameraYaw, CameraVelocity = velocity, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot }), input);
            before = before with { NativeRagnarokRuntime = ragnarokCameraState.NativeRagnarokRuntime };
            foot = ragnarokCameraState.NativeFootRuntime!;
        }
        if (foot.StationTrains is not null)
        {
            foot = StepStationTrains(before with { CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot });
        }
        else if (foot.NormalObjects is not null)
        {
            foot = StepNormalFootObjects(before with { CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot });
        }
        if (moving && TryAccelerateAutoPlayFootMove(before, foot, nativeMoveX, nativeGraphicsMoveZ, moveX, graphicsMoveZ, out int fastX, out int fastZ))
        {
            moveX = fastX;
            graphicsMoveZ = fastZ;
        }
        int x = WrapCoordinate(before.X + moveX, 262144);
        int z = WrapCoordinate(before.Z - graphicsMoveZ, 196608);
        // The normal-foot check uses the rail state and its projection camera. The ground query validates the input cache.
        bool validatedNormalFootObjects = EnsureContactCertificate(before with { X = x, Z = z, CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot }, validateNormalFootGround: false);
        int previousGroundHeight = -unchecked((short)(before.NativeHeight - (before.GroundType is <= 5 ? 320 : 0)));
        if (foot.ParkedCar is { } movingParked)
        {
            NativeCarWorldRuntimeState movingCar = StepCarObjects(before with { CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot }, movingParked.Car, foot.EntityType);
            movingCar = StepCarAllocationAnimation(movingCar, before);
            foot = foot with { ParkedCar = movingParked with { Car = movingCar } };
        }
        int? previousInput = foot.PreviousHorizontalInput ?? (session.State.WorldProcess is { } inputProcess ? PreviousFootHorizontalInput(inputProcess) : null);
        int? selectedGroup = inputX != 0 && previousInput != inputX ? inputX > 0 ? 0 : 1 : null;
        Func<IReadOnlyList<WorldNativeGardenProbe>, int, int>? contact = null;
        if (foot.ParkedCar is { } parkedCar)
        {
            WorldState cameraState = before with { CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot };
            contact = (probes, padding) => CarTransferContact(cameraState, parkedCar.Car, probes, foot.EntityType, padding, parkedCar);
        }
        else if (ragnarokCameraState is not null)
        {
            contact = (probes, padding) => RagnarokFootContact(ragnarokCameraState, probes, foot.EntityType, padding);
        }
        else if (gardenCameraState is not null)
        {
            contact = (probes, padding) => GardenFootContact(gardenCameraState, probes, foot.EntityType, padding);
        }
        else if (foot.NormalObjects is not null || foot.StationTrains is not null)
        {
            foot = foot with { HasCactuarContactSlot = (session.State.CharacterVitals?.GuardianForces[13].Flags & 1) == 0 };
            contact = PrepareFootObjectContact(foot);
        }
        WorldNativeGroundResult ground = assets.ResolveNativeGround(before.X, before.Z, moveX, graphicsMoveZ, previousGroundHeight, selectedGroup, foot.GroundCache!, replacements, foot.EntityType, previousInput is null, footprintContact: contact, commitSuppressed: gardenFootCallback?.BoardingTarget is not null || ragnarokFootCallback?.BoardingTarget is not null || gardenFootCallback?.RagnarokBoardingTarget is not null);
        drawPointContact = ground.BroadContact is int broadContact ? new DrawPointContact(before.Frame + 1, broadContact) : null;
        if (foot.ParkedCar is not null || foot.NormalObjects is not null || foot.StationTrains is not null)
        {
            foot = foot with { PrimaryContact = ground.PrimaryContact ?? throw new InvalidDataException("Foot callback omitted its native primary contact publication."), BroadContact = ground.BroadContact ?? throw new InvalidDataException("Foot callback omitted its native broad contact publication.") };
        }
        x = ground.X;
        z = ground.Z;
        if (!validatedNormalFootObjects)
        {
            EnsureContactCertificate(before with { X = x, Z = z, CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeFootRuntime = foot });
        }
        WorldGround? center = ground.Center?.Ground;
        int nativeHeight = before.NativeHeight;
        byte? groundType = before.GroundType;
        if (center is WorldGround accepted)
        {
            nativeHeight = NativeWorldTerrain.ResolveHeight(foot.EntityType, -(int)accepted.Height, accepted.Triangle.GroundType, before.NativeHeight).Height;
            groundType = accepted.Triangle.GroundType;
        }
        if (foot.NormalObjects is not null)
        {
            foot = CompleteNormalFootObjectCallback(foot, x, z, nativeHeight);
        }
        if (foot.ParkedCar is { } completedParked)
        {
            NativeCarWorldRuntimeState completedCar = CompleteCarObjectCallback(completedParked.Car, x, z, nativeHeight);
            if (completedCar.GardenObjects is { } carGarden)
            {
                completedCar = completedCar with { GardenObjects = carGarden with { PrimaryContact = ground.PrimaryContact ?? throw new InvalidDataException("Parked-car foot callback omitted its native primary contact publication."), BroadContact = ground.BroadContact ?? throw new InvalidDataException("Parked-car foot callback omitted its native broad contact publication.") } };
            }
            if (completedCar.RagnarokObjects is { } carRagnarok)
            {
                completedCar = completedCar with { RagnarokObjects = carRagnarok with { PrimaryContact = ground.PrimaryContact ?? throw new InvalidDataException("Parked-car foot callback omitted its native primary contact publication."), BroadContact = ground.BroadContact ?? throw new InvalidDataException("Parked-car foot callback omitted its native broad contact publication.") } };
            }
            foot = foot with { ParkedCar = completedParked with { Car = completedCar } };
        }
        salaryMovementUnits = NativeWorldSalaryMovement.AcceptedVectorUnits(ground.PositionCommitted ? moveX : 0, 0, ground.PositionCommitted ? graphicsMoveZ : 0);
        encounterMovementMagnitude = ground.PositionCommitted ? NativeWorldVectorMagnitude.Truncate(moveX, 0, graphicsMoveZ) : 0;
        WorldState after = before with
        {
            Frame = before.Frame + 1,
            X = x,
            Z = z,
            NativeHeight = nativeHeight,
            BodyYaw = bodyYaw,
            CameraYaw = cameraYaw,
            CameraVelocity = velocity,
            CameraTargetX = targetX,
            CameraTargetZ = targetZ,
            CameraTargetNativeHeight = targetHeight,
            AnimationId = animation,
            AnimationCounter = animationCounter,
            GroundType = groundType,
            NativeFootRuntime = foot with { GroundCache = ground.Cache, GroundYaw = ground.GroundYaw, PreviousHorizontalInput = inputX, MovementMagnitude20409F4 = ground.PositionCommitted ? graphicsSpeed : 0 }
        };
        after = CompleteFootBackgroundRails(after);
        return ragnarokCameraState is not null ? CompleteRagnarokFootCallback(after, ground) : gardenCameraState is not null ? CompleteGardenFootCallback(after, ground, graphicsSpeed) : after;
    }

    /// <returns>Whether the normal-foot object certificate was selected.</returns>
    private bool EnsureContactCertificate(WorldState state, bool validateNormalFootProximity = false, bool validateNormalFootGround = true)
    {
        if (state.NativeTrainRuntime is not null)
        {
            ValidateTrainRide(state.NativeTrainRuntime);
            return false;
        }
        if (state.NativeScriptedRuntime is not null)
        {
            ValidateScriptedState(state);
            return false;
        }
        if (state.NativeCarRuntime is not null)
        {
            EnsureCarContactCertificate(state);
            return false;
        }
        if (state.NativeRagnarokRuntime is not null)
        {
            state.NativeRagnarokRuntime.RequireSceneState();
            assets.ValidateNativeGroundCache(state.NativeRagnarokRuntime.GroundCache!, replacements);
            return false;
        }
        if (state.NativeGardenRuntime is not null)
        {
            state.NativeGardenRuntime.Validate();
            assets.ValidateNativeGroundCache(state.NativeGardenRuntime.GroundCache, replacements);
            return false;
        }
        if (state.NativeFootRuntime?.ParkedCar is { } parkedCar)
        {
            parkedCar.Validate();
            EnsureCarContactCertificate(state with { NativeCarRuntime = parkedCar.Car, NativeFootRuntime = null });
            assets.ValidateNativeGroundCache(state.NativeFootRuntime.GroundCache!, replacements);
            return false;
        }
        if (state.NativeFootRuntime?.StationTrains is not null)
        {
            ValidateStationTrainProcess(state.NativeFootRuntime);
            return false;
        }
        if (state.NativeFootRuntime?.NormalObjects is not null)
        {
            ValidateNormalFootObjects(state, validateNormalFootProximity, validateNormalFootGround);
            return true;
        }
        WorldCamera camera = FootCamera(state);
        double eyeX = camera.FootFrame(new Vector3(state.X, -state.NativeHeight, state.Z)).Eye.X;
        WorldEntryVariables inputs = WorldEntryVariables.Read(session.State);
        byte entityType = state.NativeFootRuntime?.EntityType ?? throw new NotSupportedException("Native foot contacts require executed entity-type loader authority.");
        assets.ReadFootAllocation(entityType, inputs.StoryWord);
        WorldFootContactCertificateResult result = WorldFootContactCertificate.Evaluate(session.State.SavedWorld, (byte)inputs.StoryWord, (byte)(inputs.StoryWord >> 8), inputs.ReplacementFlags, state.X, state.Z, eyeX, allowTravel: true, entityType: entityType);
        if (!result.Certified)
        {
            throw new NotSupportedException($"Unsupported native world contact state: {result.Reason}");
        }
        return false;
    }

    private static WorldCamera FootCamera(WorldState state)
    {
        return WorldCamera.Foot(state.CameraYaw, 2048, projectionDistance: state.NativeFootRuntime?.CameraTransition?.ProjectionDistance ?? 1024) with { TargetPosition = new Vector3(state.CameraTargetX, -state.CameraTargetNativeHeight, state.CameraTargetZ), NativePitch = state.NativeFootRuntime?.Forest?.CameraPitch, NativeOffsetY = state.NativeFootRuntime?.CameraOffsetY, NativeOffsetZ = state.NativeFootRuntime?.CameraOffsetZ, ParticleProjection = NativeWorldPathProjectionCertificate.CreateFoot(state.NativeCarRuntime?.ProjectionCamera ?? NativeWorldFootCameraState.Create(state)) };
    }

    private static int FootCameraVelocity(WorldState before, int bodyYaw, bool damping, float horizontal)
    {
        if (before.OrbitCamera is { Active: true })
        {
            return 0;
        }
        return horizontal == 0 ? FollowCamera(before.CameraVelocity, YawDelta(bodyYaw, before.CameraYaw), damping) : Math.Clamp(before.CameraVelocity + Math.Sign(horizontal) * 8, -128, 128);
    }

    private static int FollowCamera(int velocity, int delta, bool damping)
    {
        int next;
        if (damping)
        {
            next = Math.Abs(velocity) < 8 ? 0 : (3 * velocity) >> 2;
        }
        else if (Math.Abs(delta) < 128)
        {
            next = (3 * velocity) >> 2;
        }
        else if (Math.Abs(2048 - Math.Abs(delta)) < 128)
        {
            next = velocity >> 1;
        }
        else
        {
            next = velocity + (delta < 128 ? -8 : 8);
        }
        return Math.Clamp(next, -128, 128);
    }

    private static (int X, int Z) ReadFootMovementComponents(float horizontal, float vertical)
    {
        if (horizontal is -1 or 0 or 1 && vertical is -1 or 0 or 1)
        {
            // Original5573C0 gives digital diagonals90 and cardinals127.
            int magnitude = horizontal != 0 && vertical != 0 ? 90 : 127;
            return ((int)horizontal * magnitude, -(int)vertical * magnitude);
        }
        Vector2 axes = new(horizontal, vertical);
        if (axes.LengthSquared() > 1)
        {
            axes = Vector2.Normalize(axes);
        }
        // The same5573C0 motor accepts signed analogue WORD components;
        // 557A90 applies its existing integer scale, rotation and ground query.
        return (ReadSignedMovementComponent(axes.X), ReadSignedMovementComponent(-axes.Y));
    }

    private static int ReadSignedMovementComponent(float axis) => (int)(axis * 127);

    private static (int X, int Z) Rotate(int x, int z, int yaw)
    {
        int cosine = NativeRound(Math.Cos(yaw * NativeAngleUnit) * 4096);
        int sine = NativeRound(Math.Sin(yaw * NativeAngleUnit) * 4096);
        return (NativeRound((cosine * x + sine * z) / 4096d), NativeRound((-sine * x + cosine * z) / 4096d));
    }

    private static int NativeRound(double value) => checked((int)Math.Round(value, MidpointRounding.ToEven));

    private static int YawDelta(int first, int second)
    {
        int difference = first - second;
        if (difference > 2048)
        {
            difference -= 4096;
        }
        if (difference <= -2048)
        {
            difference += 4096;
        }
        return difference;
    }

    private static int WrapYaw(int yaw) => (yaw % 4096 + 4096) % 4096;

    internal static int NearWrapped(int value, int reference, int period)
    {
        if (value - reference > period / 2)
        {
            value -= period;
        }
        if (value - reference < -period / 2)
        {
            value += period;
        }
        return value;
    }

    private static int WrapCoordinate(int value, int period) => (value + period / 2 + period) % period - period / 2;

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        assets.Dispose();
        disposed = true;
    }
}
