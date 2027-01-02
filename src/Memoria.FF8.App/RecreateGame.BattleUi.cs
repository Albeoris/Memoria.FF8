using System.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed record BattleControlCommand(BattleInput? Input = null, BattleDefinition? Definition = null, BattleAtbMode? Mode = null, MenuInput? MenuInput = null, string? Policy = null, bool? RandomEncounters = null, BattleNativeControlInput? Native = null);

internal sealed partial class RecreateGame
{
    private BattleAssets? presentationBattleAssets;
    private GameAssets? practiceBattleGameAssets;
    private BattleDebugCatalog? presentationBattleCatalog;
    private BattleSession? debugBattle;
    private bool ownsBattleGcMode;
    private BattleHudController? battleHud;
    private readonly TargetScanDismissal targetScanDismissal = new();
    private readonly Ff8TargetScan.Projection targetScanProjection = new();
    private GpuTriangleRenderer? targetScanRenderer;
    private NativeBattlePreparedScanActor? renderedTargetScanActor;
    private Ff7TargetScanModel? targetScanModel;
    private object? authoringScanOwner;
    private long authoringScanLifetime;
    private readonly Dictionary<int, (uint Source, string Key, int Model)> authoringScanWindows = [];
    private readonly Dictionary<int, int> battleGuardianForceLearning = [];
    private BattleDebugController? battleDebug;
    private BattleScenePresentation? battleScene;
    private Texture2D? battleTexture;
    private bool previousBattleMouse;
    private bool slotsInputReleasePending;
    private bool SlotsModalBlocksGameplay => ActiveBattle is { } active && (active.PendingSlotsDeal is not null || ReferenceEquals(active, presentedBattle) && (battleHud?.CardSlotsOwnsInput == true || slotsInputReleasePending));
    private bool DuelOwnsInput => ActiveBattle is { } active && active.Combatants.Any(actor => active.GetNativeDuel(actor.Id) is { WidgetClosed: false });
    private bool KnownScanReviewOwnsInput => ActiveBattle is { Outcome: BattleOutcome.Active } active && ReferenceEquals(active, presentedBattle) && battleHud?.KnownScanTarget is not null;
    private bool BattleModalBlocksGameplay => SlotsModalBlocksGameplay || DuelOwnsInput || KnownScanReviewOwnsInput || Ff8TargetScan.VisibleActor(ActiveBattle?.PreparedPresentation?.Scan) is not null;
    private BattleSession? presentedBattle;
    private (ControlsProfile Profile, ControlDevice Device, ControllerPresentation Presentation)? battleHudBindingSource;
    private BattleDebugPresets? battleDebugPresets;
    private BattleSession? ActiveBattle => debugBattle ?? world?.Battle;
    private BattleAssets PresentationBattleResources => presentationBattleAssets ??= new BattleAssets(options.GameDirectory, resourceHost?.Resources, modelOverrides: resourceHost);

    private bool UpdateBattleDebugUi(InputFrame input)
    {
        if (keyboard.BattleDebugRequested)
        {
            if (battleDebug is null)
            {
                OpenBattleDebug();
            }
            else
            {
                CloseBattleDebug();
            }
        }
        if (battleDebug is null)
        {
            return false;
        }
        if (keyboard.UiTabRequested)
        {
            battleDebug.Navigate(MenuInput.Tab);
        }
        NavigateBattleView(battleDebug.Navigate, input);
        if (battleDebug is not null)
        {
            PointerBattleView(battleDebug.BuildView());
        }
        return true;
    }

    private bool UpdateBattle(TimeSpan elapsed, InputFrame input, TimeSpan presentationElapsed)
    {
        try
        {
            long started = world?.Battle is { NativeEntryReady: false } ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            bool handled = UpdateBattleCore(elapsed, input, presentationElapsed);
            if (started != 0 || battleHudOpening is not null)
            {
                AdvanceBattleHudOpening(started);
            }
            return handled;
        }
        catch (Exception exception) when (IsBattleUpdateFailure(exception))
        {
            ReportBattleUpdateFailure(exception);
            return true;
        }
    }

    private static bool IsBattleUpdateFailure(Exception exception) => exception is Memoria.FF8.Events.EventScriptException or NotSupportedException or IOException or InvalidDataException or InvalidOperationException or ArgumentException;

    private void ReportBattleUpdateFailure(Exception exception)
    {
        RestoreBattleGcMode();
        CancelBattleHudOpening();
        fieldFaulted = true;
        CaptureErrorIncident(exception, "battle update");
        if (diagnosticDriver is not null)
        {
            diagnosticBattleFault = exception;
        }
        error = exception.Message;
        Console.Error.WriteLine(exception);
    }

    private bool UpdateBattleCore(TimeSpan elapsed, InputFrame input, TimeSpan presentationElapsed)
    {
        using IDisposable visibleArea = BeginBattleUpdateVisibleArea();
        if (fieldFaulted && debugBattle is null)
        {
            return false;
        }
        if (world?.HasPendingBattle == true && world.Battle is null)
        {
            BeginBattleEntry();
            return true;
        }
        BattleSession? active = ActiveBattle;
        AdvanceBattleEntryTexturePreload(active);
        if (active is null)
        {
            return false;
        }
        using DiagnosticHostPhaseTiming.Scope sceneUpdate = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.SceneUpdate);
        EnsureBattleHud(active);
        if (!PollDirectBattleTexturePreparation(active))
        {
            battlePresentationUpdated = true;
            return true;
        }
        if (effectPreview is not null)
        {
            if (effectPreviewSubmitted)
            {
                AdvanceMeasuredBattlePresentation(active, elapsed, presentationElapsed);
                if (effectComponentSource is not null)
                {
                    world!.SynchronizeBattlePresentation();
                }
                presentationTiming.ObservePresentationSource(active, active.PreparedPresentation, presentationElapsed.Ticks > 0 ? elapsed.Ticks / (double)presentationElapsed.Ticks : 1);
                SynchronizeBattleAudio();
            }
            battlePresentationUpdated = true;
            return true;
        }
        if (DiagnosticPresentationHeld)
        {
            battlePresentationUpdated = true;
            return true;
        }
        bool duelOwned = DuelOwnsInput;
        bool slotsOwned = SlotsModalBlocksGameplay;
        bool confirmHeld = (keyboard.HeldFieldButtons & 0x40) != 0;
        bool mouseHeld = physicalInput.ReadMouse().LeftButton == ButtonState.Pressed;
        battleHud!.AdvanceSlotsPresentation(elapsed, confirmHeld, mouseHeld);
        if (slotsOwned && !battleHud.CardSlotsOwnsInput)
        {
            slotsInputReleasePending = confirmHeld || mouseHeld;
        }
        else if (!confirmHeld && !mouseHeld)
        {
            slotsInputReleasePending = false;
        }
        slotsOwned |= SlotsModalBlocksGameplay;
        bool scanOwnsInput = !slotsOwned && !duelOwned && Ff8TargetScan.VisibleActor(active.PreparedPresentation?.Scan) is not null;
        if (!slotsOwned && !duelOwned && !scanOwnsInput && KnownScanReviewOwnsInput)
        {
            active.PublishNativeEscapeButtons(0);
            bool clicked = !options.IsDiagnosticGraphicalHost && physicalInput.CanRead && mouseHeld && !previousBattleMouse;
            if (clicked || input.Cancel || keyboard.UiCancelRequested || keyboard.MenuHorizontalPressed > 0 || input.Confirm || keyboard.UiConfirmRequested)
            {
                battleHud!.Navigate(MenuInput.Cancel);
            }
            previousBattleMouse = mouseHeld;
            battlePresentationUpdated = true;
            SynchronizeBattleAudio();
            return true;
        }
        bool skipInput = !slotsOwned && !duelOwned && !scanOwnsInput && keyboard.GuardianFormSkipRequested && active.CanSkipGuardianFormFinisher;
        bool boostInput = !slotsOwned && !duelOwned && !scanOwnsInput && keyboard.GuardianBoostRequested && active.NativeGuardianBoost is not null && battleHud.PresentationUi.GuardianBoostOwnsInput;
        if (boostInput)
        {
            ApplyBattleCommand(new BattleInput(BattleInputKind.GuardianBoost));
        }
        if (skipInput)
        {
            ApplyBattleCommand(new BattleInput(BattleInputKind.GuardianFormSkip));
        }
        if (!options.ControlExclusive || options.IsDiagnosticGraphicalHost)
        {
            bool scanPointerPressed = !options.IsDiagnosticGraphicalHost && physicalInput.CanRead && mouseHeld && !previousBattleMouse;
            bool scanExiting = active.Presentation?.Memory?.Scan?.Presentation.Exit269CE2C is > 0;
            ushort scanButtons = targetScanDismissal.Sample(keyboard.HeldFieldButtons, scanOwnsInput, scanExiting, input, scanPointerPressed);
            active.PublishNativeEscapeButtons(slotsOwned || duelOwned || scanOwnsInput ? (ushort)0 : keyboard.HeldControlButtons);
            active.PublishNativeScanMappedButtons(slotsOwned || duelOwned ? (ushort)0 : ReadDiagnosticScanMappedButtons(active, scanButtons));
            active.PublishNativeGuardianBoostMappedButtons(slotsOwned || duelOwned || scanOwnsInput ? (ushort)0 : keyboard.HeldFieldButtons);
        }
        bool gunbladeInput = !slotsOwned && !duelOwned && !scanOwnsInput && keyboard.GunbladeTriggerRequested && active.CanTriggerGunblade;
        if (gunbladeInput)
        {
            // The input edge belongs to the widget the player saw before this callback advances it.
            ApplyBattleCommand(new BattleInput(BattleInputKind.GunbladeTrigger));
        }
        BattleNativeContinuation continuation = new(active, elapsed, input, presentationElapsed, duelOwned, slotsOwned, mouseHeld, scanOwnsInput, skipInput, boostInput, gunbladeInput);
        if (TryAdvanceRecordedBattle(continuation))
        {
            return true;
        }
        bool stagePublished = active.EntryStageId is int stage && active.PreparedPresentation?.StageResourceId == stage;
        bool measure = (active.NativeEntryReady || stagePublished) && active.WillAdvanceNativeGraphicsPresentation(elapsed);
        long started = measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        AdvanceMeasuredBattlePresentation(active, elapsed, presentationElapsed);
        if (started != 0)
        {
            ObserveSynchronousBattleNative(active, started);
        }
        CompleteBattleUpdate(continuation);
        PublishRecordedBattle(active);
        return true;
    }

    private void CompleteBattleUpdate(BattleNativeContinuation continuation)
    {
        (BattleSession active, TimeSpan elapsed, InputFrame input, TimeSpan presentationElapsed, bool duelOwned, bool slotsOwned, bool mouseHeld,
            bool scanOwnsInput, bool skipInput, bool boostInput, bool gunbladeInput) = continuation;
        battlePresentationUpdated = true;
        presentationTiming.ObservePresentationSource(active, active.PreparedPresentation, presentationElapsed.Ticks > 0 ? elapsed.Ticks / (double)presentationElapsed.Ticks : 1);
        if (ReferenceEquals(active, world?.Battle))
        {
            world.SynchronizeBattlePresentation();
            if (world.Battle is null)
            {
                SynchronizeBattleAudio(active);
                SynchronizeBattleAudio();
                return;
            }
        }
        battleHud!.AdvancePresentation(elapsed, presentationElapsed);
        ObserveScanAuthoringDialogues(active);
        if (ActiveBattle is null || battleHud is null)
        {
            return;
        }
        if (scanOwnsInput || !slotsOwned && !duelOwned && Ff8TargetScan.VisibleActor(active.PreparedPresentation?.Scan) is not null)
        {
            previousBattleMouse = mouseHeld;
            SynchronizeBattleAudio();
            return;
        }
        if (!options.ControlExclusive || options.IsDiagnosticGraphicalHost)
        {
            battleHud.SetNativeCommandButtons(duelOwned ? (ushort)0 : keyboard.HeldBattleCommandButtons);
            active.SubmitNativeDuelInput(ReadDiagnosticDuelButtons(active, slotsOwned ? (ushort)0 : keyboard.HeldDuelButtons));
        }
        ObserveDiagnosticDuelUi(active);
        SynchronizeBattleAudio();
        BattleCombatant? shotActor = active.Combatants.FirstOrDefault(actor => active.GetNativeShot(actor.Id) is not null);
        bool shotInput = !slotsOwned && !duelOwned && !gunbladeInput && keyboard.GunbladeTriggerRequested && shotActor is not null;
        if (shotInput)
        {
            ApplyBattleCommand(new BattleInput(BattleInputKind.ShotTrigger, ActorId: shotActor!.Id));
        }
        if (!slotsOwned && !duelOwned && (keyboard.BattleInstantVictoryRequested || keyboard.BattleInstantDefeatRequested) && CanCompleteInstantOutcome)
        {
            CompleteInstantOutcome(keyboard.BattleInstantVictoryRequested);
        }
        else if (!slotsOwned && !duelOwned && keyboard.BattleAdvanceTurnRequested && active.Mode == BattleAtbMode.TurnBased && active.Outcome == BattleOutcome.Active)
        {
            battleHud!.AdvanceTurn();
        }
        else
        {
            if (!slotsOwned && !duelOwned && keyboard.GameMenuRequested)
            {
                battleHud!.CycleCommandActor();
            }
            if (!duelOwned && !slotsInputReleasePending && (!slotsOwned || battleHud!.CardSlotsOwnsInput))
            {
                NavigateBattleView(battleHud!.Navigate, input, slotsOwned || gunbladeInput || shotInput || boostInput || skipInput);
            }
            if (ActiveBattle is null || battleHud is null)
            {
                return;
            }
        }
        if (!duelOwned && !slotsInputReleasePending && (!slotsOwned || battleHud!.CardSlotsOwnsInput))
        {
            PointerBattleView(battleHud!.BuildView());
        }
        if (duelOwned)
        {
            previousBattleMouse = mouseHeld;
        }
        if (ActiveBattle is null)
        {
            return;
        }
        battleHud!.PublishWaitInteraction();
        if (battleHud!.CardSlotsOwnsInput)
        {
            active.PublishNativeEscapeButtons(0);
            active.PublishNativeScanMappedButtons(0);
        }
    }

    private void NavigateBattleView(Action<MenuInput> navigate, InputFrame input, bool skipCharacterPage = false)
    {
        if (input.MenuVertical != 0)
        {
            navigate(input.MenuVertical < 0 ? MenuInput.Up : MenuInput.Down);
        }
        if (input.MenuHorizontal != 0)
        {
            navigate(input.MenuHorizontal < 0 ? MenuInput.Left : MenuInput.Right);
        }
        if (input.MenuPage != 0)
        {
            navigate(input.MenuPage < 0 ? MenuInput.PageUp : MenuInput.PageDown);
        }
        if (!skipCharacterPage && keyboard.UiCharacterPage != 0)
        {
            navigate(keyboard.UiCharacterPage < 0 ? MenuInput.PageLeft : MenuInput.PageRight);
        }
        if (keyboard.UiDetailRequested)
        {
            navigate(MenuInput.Alternate);
        }
        if (input.Confirm || keyboard.UiConfirmRequested)
        {
            navigate(MenuInput.Confirm);
        }
        if (input.Cancel || keyboard.UiCancelRequested)
        {
            navigate(MenuInput.Cancel);
        }
    }

    private void PointerBattleView(UiView view)
    {
        if (options.IsDiagnosticGraphicalHost)
        {
            return;
        }
        MouseState mouse = physicalInput.ReadMouse();
        bool pressed = physicalInput.CanRead && mouse.LeftButton == ButtonState.Pressed;
        view.Resize(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        view.Pointer(mouse.X, mouse.Y, pressed && !previousBattleMouse, moved: keyboard.PointerMoved);
        previousBattleMouse = pressed;
    }

    private void EnsureBattleHud(BattleSession active, BattleScenePresentation? preparedScene = null)
    {
        if (presentedBattle != active)
        {
            CancelBattleHudOpening();
            battleHudOpeningAttempted = false;
            battleHud?.StopExperienceCountSound();
            DisposeBattleTextures();
            presentedBattle = active;
            BeginDiagnosticBattleSoundPreparation(active);
            battleHudBindingSource = null;
            battleScene = preparedScene ?? new BattleScenePresentation(world is { } currentWorld && ReferenceEquals(currentWorld.Battle, active) ? currentWorld.BattleResources : PresentationBattleResources, active.ReadDefinition());
            battleScene.AppearanceProvider = crossWorldAppearance;
            if (preparedScene is null && recordedBattle is null)
            {
                BeginDirectBattleTexturePreparation(active, battleScene, world is { } textureWorld && ReferenceEquals(textureWorld.Battle, active) ? textureWorld.BattleResources : PresentationBattleResources);
            }
            if (preparedScene is null && battleGpu is not null && InstalledBattlePresentation.HasEligibleGuardianTextureActions(active))
            {
                battleScene.RetainBattleContent(resourceHost?.CaptureBattleEffectTexturePreparation());
            }
            battleGuardianForceLearning.Clear();
            if (debugBattle is null)
            {
                EnsureLiveMenuCatalog();
            }
            battleHud = new BattleHudController(active, (actor, target) => ApplyBattleCommand(new BattleInput(BattleInputKind.Attack, ActorId: actor, TargetId: target)), OpenBattleDebug, () => ApplyBattleCommand(new BattleInput(BattleInputKind.AdvanceTurn)), CompleteBattleResult, input => ApplyBattleCommand(input), () => debugBattle is null && world?.IsDiagnosticBattle != true && world?.IsEffectComponentPreview != true ? world!.PreviewBattleRewards() : null, ReadBattleRewardGuardianForceName, id => liveMenuCatalog?.ItemName(id) ?? $"Item {id}", id => liveMenuCatalog?.CardName(id) ?? $"Card {id}", world?.Events.Scene.Names);
            battleHud.GuardianPortrait = id => session.State.CharacterVitals.GuardianPortraitId(id);
            battleHud.ConfigureResults(PresentationBattleResources.ReadNativeGlobalBattleMessages(), id => liveMenuCatalog?.ItemDescription(id) ?? "", id => liveMenuCatalog?.AbilityName(id) ?? $"Ability {id}", id => liveMenuCatalog?.MagicName(id) ?? $"Magic {id}", EffectiveUiLanguage);
            if (resourceHost is not null)
            {
                battleHud.ConfigureLocalization(new LocalizationBattlePresentation(resourceHost.Resources, id => liveMenuCatalog?.CharacterName(id), EffectiveUiLanguage));
                string occurrenceScope = Guid.NewGuid().ToString("N");
                battleHud.DialoguePresented += (binding, channel, id, rendered) => ObserveBoundAuthoringDialogue(binding, channel, occurrenceScope + ":" + id, rendered);
            }
            battleHud.ConfigureGuardianForceLearning(CreateBattleGuardianForceLearningMenu);
            battleHud.SoundRequested += cue => fieldAudio?.PlayUiSound(cue);
            battleHud.ExperienceCountSoundRequested += playing => fieldAudio?.SetBattleExperienceCountSound(playing);
            battleHud.SlotsSoundRequested += cue => fieldAudio?.PlayTripleTriadSound(cue);
            battleHud.NativeButtonBindingHint = keyboard.NativeButtonBindingPrompt;
            battleHud.DuelButtonBindingHint = keyboard.DuelButtonBindingPrompt;
            slotsInputReleasePending = false;
            targetScanDismissal.Reset();

            // Keep background collections available during combat. Leave explicit host
            // policies (including disabled background GC) and no-GC regions alone.
            if (GCSettings.LatencyMode == GCLatencyMode.Interactive)
            {
                GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
                ownsBattleGcMode = true;
            }
        }
        battleHud!.OriginalCompatibleLayout = OriginalTextLayout;
        battleHud.ShowActorDialogue = !ReferenceEquals(diagnosticIdleBattle?.Battle, active);
        battleHud!.TextScale = uiPreferences.TextScale / 100f * uiPreferences.UiFontSize / 24f;
        battleHud.PopupFontSize = NativeGameFonts ? NativeDialogueLineHeight : uiPreferences.DialogueFontSize;
        battleHud.PopupFontFamily = uiPreferences.DialogueFontFamily;
        battleHud.CursorMemory = uiPreferences.CursorMemory;
        battleHud.ScanHintMode = uiPreferences.BattleScanHints;
        battleHud.TurnOrderMode = uiPreferences.BattleTurnOrder;
        battleHud.TurnOrderPosition = uiPreferences.BattleTurnOrderPosition;
        battleHud.TurnOrderPreset = uiPreferences.BattleTurnOrderPreset;
        battleHud.TurnOrderX = uiPreferences.BattleTurnOrderX;
        battleHud.TurnOrderY = uiPreferences.BattleTurnOrderY;
        battleHud.AtbGaugeMode = uiPreferences.BattleAtbGauges;
        battleHud.EnemyPortraitAvailable ??= modelId => FindEnemyPortrait(modelId) is not null;
        battleHud.ShowEnemySpellNames = uiPreferences.ShowEnemySpellNames;
        battleHud.ConfigureHpGauges(uiPreferences.MenuPresentation == MenuPresentation.Vector && uiPreferences.ShowBattleHpGauges, uiPreferences.HighlightBattleHpChanges);
        var bindings = (keyboard.Profile, keyboard.LastInputDevice, keyboard.ControllerPresentation);
        if (battleHudBindingSource != bindings)
        {
            battleHudBindingSource = bindings;
            battleHud.SlotsNavigationHint = string.Join(" / ", keyboard.BindingPrompt(ControlAction.MoveUp), keyboard.BindingPrompt(ControlAction.MoveDown), keyboard.BindingPrompt(ControlAction.MoveLeft), keyboard.BindingPrompt(ControlAction.MoveRight));
            battleHud.SlotsConfirmHint = keyboard.BindingPrompt(ControlAction.Confirm);
            battleHud.GunbladeBindingHint = keyboard.BindingPrompt(ControlAction.RotateRight);
            battleHud.PhysicalOverrideBindingHint = keyboard.BindingPrompt(ControlAction.CameraLeft);
            battleHud.MagicConfirmBindingHint = keyboard.BindingPrompt(ControlAction.Card);
        }
    }

    private string ReadBattleRewardGuardianForceName(int id)
    {
        GameState state = session.State;
        if (debugBattle is null && state.CharacterVitals is { } vitals && (uint)id < vitals.GuardianForces.Length && (vitals.GuardianForces[id].Flags & 1) != 0)
        {
            return LiveMenuData.GuardianForceName(state, id, events?.Scene.Names, liveMenuCatalog);
        }
        return liveMenuCatalog?.GuardianForceName(id) ?? $"GF {id}";
    }

    private void ObserveScanAuthoringDialogues(BattleSession active)
    {
        object? owner = active.Presentation?.Graphics.OriginalEffect?.Pools.FirstOrDefault();
        if (!ReferenceEquals(authoringScanOwner, owner))
        {
            authoringScanOwner = owner;
            authoringScanLifetime++;
            authoringScanWindows.Clear();
        }
        if (resourceHost is null || active.PreparedPresentation?.Scan is not { Actor: { } actor } scan || SlotsModalBlocksGameplay)
        {
            authoringScanWindows.Clear();
            return;
        }
        var resources = resourceHost.Resources;
        IReadOnlyList<NativeScanWindowText> windows = NativeScanWindowTextProjection.ProjectForViewport(scan.Text, scan.CreateExpansionServices(), new(0, 0, 320, 224), resources.Source.Language);
        windows = new LocalizationBattlePresentation(resources).Scan(scan, windows);
        HashSet<int> visible = [];
        foreach (NativeScanWindowText window in windows)
        {
            if (window.Binding is not { } binding || window.Lines.Count == 0 || window.Document.Text.Length == 0)
            {
                continue;
            }
            visible.Add(window.Index);
            var identity = (scan.Text.Windows.Row(window.Index).ReadDword(8), binding.Key, actor.ModelId);
            if (authoringScanWindows.TryGetValue(window.Index, out var previous) && previous == identity)
            {
                continue;
            }
            authoringScanWindows[window.Index] = identity;
            string occurrence = authoringScanLifetime.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + window.Index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Guid.NewGuid().ToString("N");
            ObserveBoundAuthoringDialogue(binding, "Battle/Scan/" + window.Index.ToString(System.Globalization.CultureInfo.InvariantCulture), occurrence, window.Document.Text);
        }
        foreach (int index in authoringScanWindows.Keys.Where(index => !visible.Contains(index)).ToArray())
        {
            authoringScanWindows.Remove(index);
        }
    }

    private MenuController CreateBattleGuardianForceLearningMenu(BattleRewardSummary rewards)
    {
        NativeCharacterVitals projected = world!.PreviewBattleResultOwners().CharacterVitals;
        Dictionary<string, string> learned = rewards.GuardianForceGrowth.Where(growth => growth.LearnedAbilityIds.Length > 0).ToDictionary(growth => $"gf-{growth.Id}", growth => growth.LearnedAbilityIds[0].ToString(System.Globalization.CultureInfo.InvariantCulture));
        MenuData ReadLearningData()
        {
            MenuData data = LiveMenuData.Build(session.State with { CharacterVitals = projected }, world.Events.Scene.Names, liveMenuCatalog, menuRules: resourceHost?.GameplayPolicy.MenuRules);
            data.GuardianForces.RemoveAll(force => !learned.ContainsKey(force.Id));
            data.Settings["Text scale"] = $"{uiPreferences.TextScale}%";
            return data;
        }
        void SelectLearning(MenuAction action)
        {
            if (action.Kind != "gf-learn" || !learned.ContainsKey(action.TargetId))
            {
                throw new InvalidOperationException("Victory learning accepts only a participating GF's next ability.");
            }
            int id = int.Parse(action.TargetId.AsSpan(3), System.Globalization.CultureInfo.InvariantCulture);
            int ability = int.Parse(action.SubjectId, System.Globalization.CultureInfo.InvariantCulture);
            projected = projected.SelectGuardianForceLearning(id, ability);
            battleGuardianForceLearning[id] = ability;
        }
        MenuController menu = new(ReadLearningData, SelectLearning) { Presentation = uiPreferences.MenuPresentation };
        menu.ConnectPreferences(ReadCurrentUiPreferences, ApplyLiveMenuAction);
        menu.SoundRequested += cue => fieldAudio?.PlayUiSound(cue);
        menu.OpenBattleLearning(learned);
        return menu;
    }

    private void CompleteBattleResult()
    {
        if (debugBattle is not null)
        {
            ClearBattlePresentation();
            return;
        }
        if (ActiveBattle?.CanReturnToField == true)
        {
            world!.ApplyBattleInput(new BattleInput(BattleInputKind.Return), battleGuardianForceLearning);
            SynchronizeBattleAudio();
            ClearBattlePresentation();
            fieldSeconds = 0;
            return;
        }
        OpenPlayerSaveMenu(PlayerSaveMenuMode.Load);
    }

    private int ApplyBattleCommand(BattleInput input)
    {
        lastReportBattleInput = input;
        if (SlotsModalBlocksGameplay && input.Kind != BattleInputKind.Tick)
        {
            throw new InvalidOperationException("The pending Slots card choice owns battle input.");
        }
        if (debugBattle is null)
        {
            BattleSession? active = ActiveBattle;
            int dispatched = world!.ApplyBattleInput(input);
            if (active is not null && !ReferenceEquals(active, ActiveBattle))
            {
                SynchronizeBattleAudio(active);
            }
            SynchronizeBattleAudio();
            return dispatched;
        }
        input.Validate();
        long before = debugBattle.Frame;
        switch (input.Kind)
        {
            case BattleInputKind.Tick:
                for (int frame = 0; frame < input.Frames; frame++)
                {
                    debugBattle.Tick();
                }
                break;
            case BattleInputKind.Attack:
                GameWorld.ExecuteBattleCommand(debugBattle, input);
                break;
            case BattleInputKind.Action:
                debugBattle.QueueAction(input);
                break;
            case BattleInputKind.AdvanceTurn:
                debugBattle.AdvanceTurn();
                break;
            case BattleInputKind.SetMode:
                debugBattle.SetMode(input.Mode);
                break;
            case BattleInputKind.SetGunbladeMode:
                debugBattle.SetGunbladeMode(input.GunbladeMode);
                break;
            case BattleInputKind.GunbladeTrigger:
                debugBattle.TriggerGunblade();
                break;
            case BattleInputKind.GuardianFormActivate:
                debugBattle.RequestGuardianForm(input.ActorId!, input.ActionId);
                break;
            case BattleInputKind.GuardianFormAction:
                debugBattle.QueueGuardianFormAction(input.ActorId!, input.TargetId!, input.ActionId);
                break;
            case BattleInputKind.GuardianFormSkip:
                debugBattle.SkipGuardianFormFinisher();
                break;
            case BattleInputKind.GuardianBoost:
                debugBattle.PressNativeGuardianBoost();
                break;
            case BattleInputKind.ShotTrigger:
                debugBattle.TriggerNativeShot(input.ActorId ?? throw new InvalidDataException("Shot trigger requires its process owner."));
                break;
            case BattleInputKind.ScanInput:
                debugBattle.QueueNativeScanInput(input.ScanButton ?? throw new InvalidDataException("Scan input requires ScanButton."));
                break;
            case BattleInputKind.InstantVictory:
                debugBattle.InstantVictory();
                break;
            case BattleInputKind.InstantDefeat:
                debugBattle.InstantDefeat();
                break;
            default:
                throw new InvalidOperationException("This command requires a game-owned encounter.");
        }
        SynchronizeBattleAudio();
        return checked((int)(debugBattle.Frame - before));
    }

    private BattleDebugCatalog ReadBattleDebugCatalog()
    {
        if (presentationBattleCatalog is not null)
        {
            return presentationBattleCatalog with { Players = presentationBattleCatalog.Players.Select(actor => actor with { Name = LiveMenuData.CharacterName(session.State, checked((byte)actor.ModelId), events?.Scene.Names, liveMenuCatalog) }).ToArray() };
        }
        _ = ReadLiveMenuData();
        BattleAssets resources = PresentationBattleResources;
        using GameAssets game = new(options.GameDirectory, resources: resourceHost?.Resources, modelOverrides: resourceHost);
        NativeCharacterVitals defaults = game.ReadNewGameCharacterVitals().WithGuestBattleRecords();
        return presentationBattleCatalog = new BattleDebugCatalog
        {
            Players = resources.PlayerCharacterIds.Select(id => InstalledBattlePractice.PreparePlayer(new BattleCombatantDefinition { Id = $"player-{id}", Name = LiveMenuData.CharacterName(session.State, checked((byte)id), events?.Scene.Names, liveMenuCatalog), IsPlayer = true, ModelId = id }, defaults, resources, initializeDefaults: true)).ToArray(),
            Enemies = resources.EnemyModelIds.Select(id => new BattleCombatantDefinition { Id = $"enemy-{id}", Name = resources.ReadEnemyName(id), ModelId = id, MaximumHp = 500, CurrentHp = 500, Speed = 80, Attack = 50, Defense = 10 }).ToArray(),
            Weapons = resources.WeaponDefinitions.Select(weapon => new BattleDebugEquipment(weapon.Id, weapon.Name, weapon.CharacterId)).ToArray(),
            LimitFamilies = Enum.GetValues<BattleLimitFamily>().Select(resources.ReadNativeLimitFamily).ToArray(),
            ResolveWeapon = (actor, weaponId) => InstalledBattlePractice.PreparePlayer(actor with { WeaponId = weaponId }, defaults, resources),
            Equipment = Enumerable.Range(0, 16).Select(id => new BattleDebugEquipment(id, liveMenuCatalog!.GuardianForceName(id) ?? $"GF {id}")).ToArray(),
            StageIds = resources.StageIds.ToArray(),
            PlayerCostumes = resources.PlayerCharacterIds.ToDictionary(id => id, id => Enumerable.Range(0, resources.PlayerModelNames(id).Count).ToArray())
        };
    }

    private MenuNavigationState? battleDebugReturnNavigation;
    private bool battleDebugReturnDemo;
    private bool battleDebugReturnFixture;

    private void CloseBattleDebug()
    {
        battleDebug = null;
        if (battleDebugReturnNavigation is { } saved && gameMenus is not null)
        {
            gameMenus.RestoreNavigation(saved);
            gameMenus.RestoreEditingContext(battleDebugReturnDemo, battleDebugReturnFixture);
        }
        battleDebugReturnNavigation = null;
    }

    private void OpenBattleDebug()
    {
        battleDebugReturnNavigation = gameMenus?.IsOpen == true ? gameMenus.CaptureNavigation() : null;
        battleDebugReturnDemo = gameMenus?.IsDemo == true;
        battleDebugReturnFixture = gameMenus?.IsFixtureContext == true;
        BattleDebugCatalog catalog = ReadBattleDebugCatalog();
        BattleDefinition? activeEncounter = world?.Battle?.ReadDefinition();
        BattleCombatantDefinition? lastEnemy = activeEncounter?.Combatants.FirstOrDefault(actor => !actor.IsPlayer && actor.InitialActive && !actor.InitialHidden && !actor.InitialUntargetable && !actor.InitialSuspended);
        int stageId = activeEncounter?.StageId ?? catalog.StageIds.First();
        if (lastEnemy is null && events?.Scene.NativeBattleCompletions?.LastOrDefault(completion => !completion.Suppressed) is { } completion)
        {
            BattleEncounter encounter = PresentationBattleResources.LoadEncounter(completion.Encounter);
            BattleEnemyPlacement enemy = encounter.Enemies.First(placement => !placement.Hidden && !placement.Untargetable);
            lastEnemy = catalog.Enemies.Single(actor => actor.ModelId == enemy.ModelId);
            stageId = encounter.StageId;
        }
        BattleCombatantDefinition[] currentParty;
        NativeCharacterVitals currentVitals;
        NativeEconomy currentEconomy;
        if (session.State.Scene == SceneKind.Title)
        {
            using GameAssets assets = new(options.GameDirectory);
            currentParty = BattlePartyProjection.CreateNewGame(assets, liveMenuCatalog!, PresentationBattleResources);
            currentVitals = assets.ReadNewGameCharacterVitals();
            currentEconomy = assets.ReadNewGameEconomy();
        }
        else
        {
            currentParty = world?.CreateBattleParty() ?? throw new NotSupportedException("Battle laboratory requires the current game-owned party.");
            currentVitals = session.State.CharacterVitals ?? throw new NotSupportedException("Battle laboratory requires the current native GF owner.");
            currentEconomy = session.State.Economy ?? throw new NotSupportedException("Battle laboratory requires the current native item owner.");
        }
        BattleActionDefinition[] actions = BattlePartyProjection.CreateActions(currentVitals, PresentationBattleResources.ActionDefinitions, nativeActions: PresentationBattleResources.NativeActions, pocket: session.State.PocketStation);
        BattleStock[] items = currentEconomy.Items.Where(stock => stock.ItemId > 0 && stock.Count > 0).Select(stock => new BattleStock(stock.ItemId, stock.Count)).ToArray();
        BattleDefinition initial = BattleDebugDefaults.Create(currentParty, lastEnemy ?? catalog.Enemies.First(), stageId, world?.Battle, actions, items) with { LimitProgress = session.State.LimitProgress, NativeShotAvailability = session.State.ShotAvailability, NativeSavedBattleFlags = session.State.SavedBattleFlags?.Value, NativeSavedBattleFlagsKnownMask = session.State.SavedBattleFlags?.EffectiveKnownMask ?? 0 };
        battleDebugPresets ??= new BattleDebugPresets(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.SavePath))!, "battle-presets.json"));
        battleDebug = new BattleDebugController(initial, catalog, ReadCurrentUiPreferences().AtbMode, StartDebugBattle, CloseBattleDebug, battleDebugPresets);
        battleDebug.LocalizeText = LocalizeUiResource;
        battleDebug.InterfaceLanguage = EffectiveUiLanguage;
        battleDebug.SoundRequested += sound => fieldAudio?.PlayUiSound(sound);
        gameMenus?.Close();
        SynchronizeUiMoviePause();
    }

    private void ApplyBattleDebugSettings(BattleAtbMode mode, string policy, bool? randomEncounters)
    {
        UiPreferences nextPreferences = ReadCurrentUiPreferences().WithSetting("Battle policy", policy) with { AtbMode = mode };
        ApplyCurrentBattleSettings(nextPreferences, "Battle policy");
        if (randomEncounters is bool enabled)
        {
            nextPreferences = nextPreferences with { RandomEncounters = enabled };
            ApplyCurrentBattleSettings(nextPreferences, "Random encounters");
        }
        ApplyCurrentBattleSettings(nextPreferences, "Battle ATB mode");
        if (session.State.Scene == SceneKind.Title)
        {
            nextPreferences.Save(UiPreferencesPath);
            uiPreferences = nextPreferences;
        }
    }

    private void StartDebugBattle(BattleDefinition definition, BattleAtbMode mode)
    {
        UiPreferences preferences = ReadCurrentUiPreferences();
        practiceBattleGameAssets ??= new GameAssets(options.GameDirectory, resources: resourceHost?.Resources, modelOverrides: resourceHost);
        definition = definition with
        {
            LimitOncePerTurn = preferences.LimitOncePerTurn,
            InvincibilityOncePerBattle = preferences.InvincibilityOncePerBattle,
            GuardianForceOncePerBattle = resourceHost?.GuardianRules.OncePerBattle ?? definition.GuardianForceOncePerBattle,
            SelphieCardSlots = preferences.SelphieCardSlots,
            DrawOncePerSpell = preferences.DrawOncePerSpell,
            Tuning = world?.ReadGameplayTuning() ?? (resourceHost?.GameplayPolicy ?? GameplayTuningPolicy.Empty).Apply(session.State.GameplayPreferences.Tuning),
            GuardianFormsEnabled = preferences.GuardianFormsEnabled,
            GuardianFormResources = preferences.GuardianFormsEnabled ? InstalledGuardianForms.Read(practiceBattleGameAssets, resourceHost).Resources : []
        };
        BattleSession next = InstalledBattlePractice.Create(definition, mode, practiceBattleGameAssets, PresentationBattleResources);
        next.SetDifficulty(preferences.Difficulty);
        next.SetGunbladeMode(preferences.GunbladeMode);
        debugBattle = next;
        battleDebug = null;
        gameMenus?.Close();
        EnsureBattleHud(next);
        SynchronizeBattleAudio();
    }

    private void AdvanceMeasuredBattlePresentation(BattleSession active, TimeSpan elapsed, TimeSpan presentationElapsed)
    {
        if (options.ControlStep)
        {
            return;
        }
        if (battleHud is { } hud && ReferenceEquals(hud.Session, active))
        {
            hud.CaptureVitalsBeforeCallback(elapsed, presentationElapsed);
        }
        using DiagnosticHostPhaseTiming.Scope presentationTimingScope = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.BattlePresentationUpdate);
        using NativeBattlePhaseTiming.ObservationScope nativeTimingScope = NativeBattlePhaseTiming.Observe(diagnosticHostPhaseTiming.Enabled ? diagnosticHostPhaseTiming : null);
        active.AdvanceNativeGraphicsPresentation(elapsed);
    }

    private IDisposable BeginBattleUpdateVisibleArea()
    {
        PixelBounds sceneSize = ViewportLayout.WorldRenderTarget(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height, options.WorldRenderLimit, false);
        PixelBounds projection = ViewportLayout.Fit(320, 240, sceneSize.Width, sceneSize.Height);
        return BattleSceneVisibleArea.Begin(BattleSceneVisibleArea.FromViewport(sceneSize.Width, sceneSize.Height, projection.X, projection.Y, projection.Width, projection.Height));
    }

    private void PrepareBattleTexture(Rectangle bounds)
    {
        using DiagnosticHostPhaseTiming.Scope sceneTiming = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.BattleSceneRender);
        BattleRenderTraceTiming? trace = performanceTrace.IsRecording ? performanceTrace.BattleRender : null;
        BattleSession active = ActiveBattle!;
        EnsureBattleHud(active);
        if (!PollDirectBattleTexturePreparation(active))
        {
            InvalidateTexturePresentation();
            return;
        }
        if (active.Outcome is BattleOutcome.Victory or BattleOutcome.Escaped)
        {
            InvalidateTexturePresentation();
            return;
        }
        PixelBounds size = ViewportLayout.WorldRenderTarget(bounds.Width, bounds.Height, options.WorldRenderLimit, false);
        if (battleGpu is null && (battleTexture?.Width != size.Width || battleTexture.Height != size.Height))
        {
            battleTexture?.Dispose();
            battleTexture = new Texture2D(GraphicsDevice, size.Width, size.Height);
        }
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        GpuTriangleRenderer? tracedGpu = trace is not null ? battleGpu : null;
        bool observeBatches = tracedGpu?.ObserveTriangleBatches ?? false;
        GpuTriangleBatchMetrics initialBatches = tracedGpu?.TriangleBatchMetrics ?? default;
        if (tracedGpu is not null)
        {
            tracedGpu.ObserveTriangleBatches = true;
            tracedGpu.BattleTrace = trace;
        }
        byte[] pixels;
        try
        {
            float renderPhase;
            using (trace?.Measure(BattleRenderTracePhase.Preparation) ?? default)
            {
                renderPhase = ReadBattleRenderPhase(active, battleScene!);
                battleScene!.PilotDiagnosticsEnabled = diagnosticTelemetry?.VisualChangesEnabled == true;
                battleScene.TextureFiltering = uiPreferences.Graphics.TextureFiltering;
                string gradePlace = active.EntryStageId is int stage ? FormattableString.Invariant($"battle/a0stg{stage:000}") : "battle";
                SceneLightingState? lighting = world?.ReadSceneLighting();
                battleScene.ColorGrade = (resourceHost?.SceneColorGrades ?? Memoria.FF8.Mods.SceneColorGradeMods.Empty).Resolve(gradePlace, lighting) with { LinearTint = lighting?.Look is null ? null : lighting.Tint };
                battleScene.SceneSun = SceneDirectionalLighting.Resolve(lighting);
                battleScene.FighterSunShare = lighting?.Look?.FighterSun ?? 0;
            }
            uint thread = 0;
            ulong cycles = 0;
            bool readThreadCycles = trace is not null && DiagnosticThreadCycleCounter.TryRead(out thread, out cycles);
            if (recordedBattle?.FallbackSample is { } sample && battleGpu is { } gpu)
            {
                battleScene.RenderRecordingFallback(sample.Current.Source, sample.Previous.Source, size.Width, size.Height, gpu, sample.Phase, trace);
                pixels = [];
            }
            else
            {
                pixels = battleScene.Render(active, size.Width, size.Height, battleGpu, renderPhase, trace);
            }
            if (recordedBattle is { } current && battleScene.PresentedNativeFrame is { } native)
            {
                current.CanonicalDrawPhase = new(native.Callback, native.Version, battleScene.PresentedNextNativeCallback, null, battleScene.PresentedInterpolationAlpha);
            }
            if (readThreadCycles && DiagnosticThreadCycleCounter.TryRead(out uint endThread, out ulong endCycles) && endThread == thread && endCycles >= cycles)
            {
                trace!.Frame.RenderThreadCycles = endCycles - cycles;
            }
            if (trace is not null)
            {
                trace.Frame.Width = size.Width;
                trace.Frame.Height = size.Height;
                trace.Frame.Samples = tracedGpu?.Target.MultiSampleCount ?? 0;
                trace.Frame.SampleRequest = tracedGpu?.TargetSampleRequest ?? 0;
                trace.Frame.TextureCacheBytes = tracedGpu?.CachedTextureBytes ?? 0;
                trace.Frame.TextureCacheBudget = tracedGpu?.TextureCacheBudget ?? 0;
            }
            InvalidateTexturePresentation();
            texturePresentedBattle = active;
            if (diagnosticTelemetry?.VisualChangesEnabled == true && battleGpu is not null)
            {
                long frameOrdinal = diagnosticPresentedFrames + 1;
                diagnosticTelemetry.ObserveBattleImageRendered(frameOrdinal, battleScene.PilotSubmission);
                ObserveDiagnosticBattleImage(battleGpu.Target, frameOrdinal);
            }
        }
        catch
        {
            texturePresentedBattle = null;
            battleGpu?.Abort();
            throw;
        }
        finally
        {
            if (tracedGpu is not null)
            {
                tracedGpu.BattleTrace = null;
                tracedGpu.ObserveTriangleBatches = observeBatches;
                trace!.Frame.Batches = tracedGpu.TriangleBatchMetrics.Since(initialBatches);
            }
        }
        double renderMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (ReferenceEquals(measuredBattle, active))
        {
            measuredSceneMilliseconds += (renderMilliseconds - measuredSceneMilliseconds) / 4;
        }
        started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (battleGpu is null)
        {
            using BattleRenderTraceTiming.Scope uploadTiming = trace?.Measure(BattleRenderTracePhase.TextureUpload) ?? default;
            battleTexture!.SetData(pixels);
            if (trace is not null)
            {
                trace.Frame.TextureUploadCount++;
                trace.Frame.TextureUploadBytes += pixels.Length;
            }
        }
        PrepareTargetScanModel(active);
        metrics.Render(renderMilliseconds, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private float ReadBattleRenderPhase(BattleSession active, BattleScenePresentation scene)
    {
        scene.SmoothCompatibleMotion = uiPreferences.BattleFps >= 60 && !options.ControlStep;
        NativeBattlePreparedPresentation? source = active.PreparedPresentation;
        float phase = presentationTiming.SamplePresentationPhase(active, source, CanAdvanceBattleRenderPhase, scene.SmoothCompatibleMotion);
        if (recordedBattle?.LastDisplayPhase is { } floor && source is not null)
        {
            (long callback, float alpha) = floor.Position;
            if (source.Callback == callback)
            {
                return 1;
            }
            if (source.Callback == callback + 1)
            {
                return Math.Max(phase, alpha);
            }
        }
        return phase;
    }

    private static object? ReadBattlePreparedFrameIdentity(NativeBattlePreparedPresentation? frame)
    {
        return frame is null ? null : new { frame.Version, frame.Callback, frame.Frame, Actors = frame.Actors.Select(actor => new { actor.Id, actor.WeaponId, HasLinkedTextures = actor.LinkedTextures is not null }).ToArray() };
    }

    private void DrawBattle(Rectangle bounds)
    {
        BattleSession active = ActiveBattle!;
        if (directBattleTexturePreparation is not null)
        {
            batch.Draw(pixel, bounds, Color.Black);
            return;
        }
        UiRect viewport = new(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        if (active.Outcome is BattleOutcome.Victory or BattleOutcome.Escaped)
        {
            DrawBattleHud(bounds);
            return;
        }
        batch.Draw(battleGpu?.Target ?? battleTexture!, bounds, Color.White);
        NativeBattlePreparedPresentation? presentation = battleScene!.PresentedNativeFrame;
        bool slotsOwned = SlotsModalBlocksGameplay;
        if (!slotsOwned && presentation?.Scan is { } targetScan && Ff8TargetScan.VisibleActor(targetScan) is { TargetData: { } target } actor)
        {
            DrawTargetScan(targetScan.Resources, actor, target);
            return;
        }
        if (!slotsOwned && battleHud!.KnownScanTarget is { } knownTarget && !DuelOwnsInput && active.ReadKnownEnemyScan(knownTarget) is { TargetData: { } knownData } knownActor)
        {
            NativeBattleScanTextResources scanResources = world?.ReadNativeScanTextResources() ??
                (practiceBattleGameAssets ??= new GameAssets(options.GameDirectory, resources: resourceHost?.Resources, modelOverrides: resourceHost)).ReadNativeScanTextResources();
            DrawTargetScan(scanResources, knownActor, knownData, maskVitals: true);
            return;
        }

        battleScene.DrawEffects(active, uiCanvas!, viewport);
        battleHud!.TargetModelBounds = actorId => battleScene.GetActorBounds(actorId, viewport);
        DrawBattleHud(bounds);
        if (!slotsOwned && presentation is { Scan: { } scan })
        {
            var resources = (resourceHost ?? throw new InvalidOperationException("Native scan text requires its resource source.")).Resources;
            LocalizationBattlePresentation localization = new(resources);
            IReadOnlyList<NativeScanWindowText> windows = NativeScanWindowTextProjection.ProjectForViewport(scan.Text, scan.CreateExpansionServices(), Ff8TargetScan.NativeTextArea, resources.Source.Language);
            float textScale = uiPreferences.TextScale / 100f * uiPreferences.UiFontSize / 24f;
            PixelBounds fit = ViewportLayout.Fit(320, 240, bounds.Width, bounds.Height);
            UiRect nativeViewport = new(bounds.X + fit.X, bounds.Y + fit.Y, fit.Width, fit.Height);
            NativeScanWindowDrawing.Draw(uiCanvas!, uiTheme, localization.Scan(scan, windows), nativeViewport, BattlePresentationTiming.ElapsedForCallbacks(presentation.Callback).TotalSeconds, textScale);
        }
        if (!slotsOwned && active.NativeExamTimer is { DisplayEnabled: true } timer)
        {
            DrawTimerUi(bounds, timer);
        }

        void DrawTargetScan(NativeBattleScanTextResources? scanResources, NativeBattlePreparedScanActor actor, NativeBattleScanTargetData target, bool maskVitals = false)
        {
            uiCanvas!.Fill(viewport, new UiColor(0, 0, 0));
            var resources = (resourceHost ?? throw new InvalidOperationException("Scan text requires its resource source.")).Resources;
            LocalizationBattlePresentation localization = new(resources, id => liveMenuCatalog?.CharacterName(id));
            var (name, description) = localization.TargetScanText(scanResources, actor, target.DescriptionIndex, battleHud!.TextNames());
            TargetScanData data = targetScanProjection.Read(scanResources, target, name, description, resources, EffectiveUiLanguage(), maskVitals);
            if (actor.Drops is { } drops)
            {
                data = data with { Drops = targetScanProjection.ReadDrops(drops, data.Level) };
            }
            float textScale = uiPreferences.TextScale / 100f * uiPreferences.UiFontSize / 24f;
            TargetScanScreen.Draw(uiCanvas!, uiTheme, new(viewport), textScale, data, LocalizeUiText, modelBounds =>
            {
                if (targetScanRenderer is not null && renderedTargetScanActor?.ActorId == actor.ActorId && ReferenceEquals(renderedTargetScanActor?.Model, actor.Model))
                {
                    batch.Draw(targetScanRenderer.Target, new Rectangle((int)modelBounds.X, (int)modelBounds.Y, (int)modelBounds.Width, (int)modelBounds.Height), Color.White);
                }
            });
        }
    }

    private void PrepareTargetScanModel(BattleSession active)
    {
        NativeBattlePreparedScanActor? actor = Ff8TargetScan.VisibleActor(battleScene!.PresentedNativeFrame?.Scan);
        if (actor is null && battleHud?.KnownScanTarget is { } known && !DuelOwnsInput && !SlotsModalBlocksGameplay)
        {
            actor = active.ReadKnownEnemyScan(known);
        }
        if (actor?.Model is null)
        {
            renderedTargetScanActor = null;
            targetScanModel = null;
            targetScanRenderer?.Dispose();
            targetScanRenderer = null;
            return;
        }
        if (renderedTargetScanActor?.ActorId != actor.ActorId || !ReferenceEquals(renderedTargetScanActor?.Model, actor.Model))
        {
            var geometry = battleScene.CaptureScanGeometry(actor);
            if (targetScanModel is null || renderedTargetScanActor?.ActorId != actor.ActorId)
            {
                targetScanModel = new(geometry);
            }
            else
            {
                targetScanModel.UpdateGeometry(geometry, actor.UseDefaultPreviewFraming);
            }
            targetScanModel.Render(targetScanRenderer ??= new(GraphicsDevice), 0, 0);
            renderedTargetScanActor = actor;
        }
    }

    private void DrawBattleHud(Rectangle bounds)
    {
        BattleHudController hud = battleHud!;
        hud.UpdateVitalsPresentationPhase(presentationTiming.PendingPresentationElapsed);
        UiView view = hud.BuildView();
        view.Resize(bounds.Width, bounds.Height);
        view.Draw(uiCanvas!, uiTheme);
    }

    private void DrawBattleDebugUi(Rectangle bounds)
    {
        if (battleDebug is not null)
        {
            batch.Draw(pixel, bounds, new Color(0, 0, 0, 225));
            UiPreferences preferences = ReadCurrentUiPreferences();
            battleDebug.TextScale = preferences.TextScale / 100f * preferences.UiFontSize / 24f;
            UiView view = battleDebug.BuildView();
            view.Resize(bounds.Width, bounds.Height);
            view.Draw(uiCanvas!, uiTheme);
        }
    }

    private object? BattleStatus()
    {
        BattleSession? active = ActiveBattle;
        return active is null ? null : new { IsDebug = debugBattle is not null, active.Mode, active.Frame, active.Outcome, active.Name, active.Combatants, active.ActiveAction, active.QueuedActions, active.CanQueueNativeScanInput, active.CanAdmitDebugOutcome, active.CanReturnToField, active.NativeEntryAdvantage, active.NativeRenzokukenTriggerWindowOpen, NativeControllers = active.Combatants.Where(actor => actor.IsPlayer).Select(actor => new { actor.Id, Shot = active.GetNativeShot(actor.Id)?.Phase.ToString(), Duel = active.GetNativeDuel(actor.Id)?.Phase.ToString(), Renzokuken = active.GetNativeRenzokuken(actor.Id) is null ? null : "Active" }).ToArray(), NativePresentation = active.Presentation is { } presentation ? new { presentation.EntryReady, presentation.HasActiveAction, NativeCallback = presentation.Graphics.Callback, Prepared = ReadBattlePreparedFrameIdentity(active.PreparedPresentation), Presented = ReadBattlePreparedFrameIdentity(battleScene?.PresentedNativeFrame), PresentedNextCallback = battleScene?.PresentedNextNativeCallback, PresentedInterpolationAlpha = battleScene?.PresentedInterpolationAlpha, Outcome = presentation.Graphics.NativeOutcome, Party = presentation.Graphics.ActorModels.Party.Entries.Select(entry => new { entry.State.ModelId4, entry.State.Phase6, entry.State.Sequence, entry.State.SequenceFrame, entry.State.ActiveAnimationBank, entry.State.EquipmentPresentationRole, DefaultSequence = entry.State.SequenceState?.Default2, Pose = entry.State.SequenceState?.Pose, PoseFrame = entry.State.SequenceState?.PoseFrame114, PoseLimit = entry.State.SequenceState?.PoseLimit115 }).ToArray(), DescriptorTasks = presentation.Graphics.Descriptors.Tasks.Where(task => task.Flags != 0).Select(task => new { task.Kind, task.Phase }).ToArray() } : null, RecentEvents = active.Events.TakeLast(12).ToArray(), BattlePolicy = ReadCurrentUiPreferences().BattlePolicy, DebugMenuOpen = battleDebug is not null, DiagnosticOwners = world?.IsDiagnosticBattle == true ? active.ObserveDiagnosticOwners() : null };
    }

    private object DispatchBattleControl(ControlRequest request)
    {
        if (SlotsModalBlocksGameplay && request.Command.ToLowerInvariant() is not ("battle-status" or "battle-input" or "battle-native-input"))
        {
            throw new InvalidOperationException("The pending Slots card choice owns battle input.");
        }
        BattleControlCommand command = request.Battle ?? new();
        UiPreferences currentPreferences = ReadCurrentUiPreferences();
        switch (request.Command.ToLowerInvariant())
        {
            case "battle-native-input":
                return DispatchNativeBattleControl(command.Native ?? throw new ArgumentException("Native controller input is required."));
            case "battle-start":
                StartDebugBattle(command.Definition ?? throw new ArgumentException("Battle Definition is required."), command.Mode ?? ReadCurrentUiPreferences().AtbMode);
                break;
            case "battle-input":
                if (world?.IsDiagnosticBattle == true && command.Input?.Kind is BattleInputKind.Tick or BattleInputKind.AdvanceTurn)
                {
                    throw new NotSupportedException("Diagnostic graphical commands must use normal real-time simulation and presentation pacing.");
                }
                ApplyBattleCommand(command.Input ?? throw new ArgumentException("Battle Input is required."));
                break;
            case "battle-settings":
                ApplyBattleDebugSettings(command.Mode ?? currentPreferences.AtbMode, command.Policy ?? currentPreferences.BattlePolicy, command.RandomEncounters);
                break;
            case "battle-debug-open":
                OpenBattleDebug();
                break;
            case "battle-debug-close":
                CloseBattleDebug();
                break;
            case "battle-debug-input":
                (battleDebug ?? throw new InvalidOperationException("Open Battle Debug first.")).Navigate(command.MenuInput ?? throw new ArgumentException("MenuInput is required."));
                break;
            case "battle-close":
                if (world?.IsDiagnosticBattle == true)
                {
                    world.EndDiagnosticBattle();
                    ClearBattlePresentation();
                    break;
                }
                if (debugBattle is null)
                {
                    throw new InvalidOperationException("Only an isolated debug scenario can be closed without its game-owned outcome.");
                }
                ClearBattlePresentation();
                break;
            case "battle-status":
                break;
            default:
                throw new ArgumentException("Battle commands: battle-start, battle-input, battle-status, battle-debug-open/close/input, battle-close.");
        }
        return new { DiagnosticInitialization = world?.DiagnosticReceipt, Battle = BattleStatus(), DebugMenuOpen = battleDebug is not null, Definition = battleDebug?.Definition };
    }

    private void DisposeBattleTextures()
    {
        CancelDirectBattleTexturePreparation();
        targetScanRenderer?.Dispose();
        targetScanRenderer = null;
        targetScanModel = null;
        renderedTargetScanActor = null;
        battleTexture?.Dispose();
        battleTexture = null;
        battleScene?.ClearNativeRawTextureCache();
        battleScene?.ReleaseBattleContent();
        battleGpu?.ReleaseBattleContent();
        battleScene = null;
    }

    private void RestoreBattleGcMode()
    {
        if (ownsBattleGcMode && GCSettings.LatencyMode == GCLatencyMode.SustainedLowLatency)
        {
            GCSettings.LatencyMode = GCLatencyMode.Interactive;
        }
        ownsBattleGcMode = false;
    }

    private void ClearBattlePresentation(bool synchronizeAudio = true)
    {
        RestoreBattleGcMode();
        RetireRecordedBattle();
        measuredBattle = null;
        measuredNativeCost = TimeSpan.Zero;
        measuredSceneMilliseconds = 0;
        unrecordableBattle = null;
        CancelBattleEntryTexturePreload();
        CancelBattleHudOpening();
        world?.ValidationAssets.CancelSpeculativeBattleEffectBindings();
        battleHud?.StopExperienceCountSound();
        debugBattle = null;
        if (synchronizeAudio)
        {
            SynchronizeBattleAudio();
        }
        battleDebug = null;
        battleHud = null;
        presentedBattle = null;
        slotsInputReleasePending = false;
        DisposeBattleTextures();
    }

    private void DisposeBattlePresentation()
    {
        ClearBattlePresentation(synchronizeAudio: false);
        battleAudio = null;
        practiceBattleGameAssets?.Dispose();
        presentationBattleAssets?.Dispose();
    }
}
