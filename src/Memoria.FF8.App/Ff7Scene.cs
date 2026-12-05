using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Media;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.TitleScene;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Vector2N = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed record Ff7MovieSource(string Path, MovieInformation Information, int NativeFrameCount, double LogicalFramesPerSecond, Func<int, PcMovieCamera?>? CameraAtFrame = null, Action<int, long>? PublishCameraFrame = null)
{
    public int CameraRecordCount { get; init; }
    public Func<int, long, PcMovieCamera?>? SnapshotCameraFrame { get; init; }
}

internal sealed partial class Ff7Scene : IDisposable
{
    private readonly GraphicsDevice device;
    private readonly bool audioEnabled;
    private readonly PcmAudioOutput audioOutput;
    private readonly bool ownsAudioOutput;
    private readonly Ff7Installation installation;
    private readonly string mediaToolsDirectory;
    private readonly Ff7ProjectionDepth projection;
    private readonly Func<int, Ff7MovieSource>? resolveMovie;
    private IFf7ActorAppearance? appearance;
    private readonly Ff7FontRenderer font;
    private readonly Texture2D pixel;
    private TitleSceneRenderer? titleBackground;
    private TitleArtworkRenderer? titleArtwork;
    private double titleSeconds;
    private readonly GpuTriangleRenderer triangles;
    private CombinedSessionSave envelope;
    private CrossoverSuspendedGuestState suspendedGuests;
    private Ff7FieldRenderer? renderer;
    private long renderedGeneration = -1;
    private double tickRemainder;
    private static readonly string[] TitleChoices = ["New Game", "Continue", "Config"];
    private static readonly string[] TitleChoicesWithReturn = ["New Game", "Continue", "Config", "Return to FFVIII"];
    private int titleSelection;
    private bool debugMenu;
    private int debugSelection;
    private readonly NoticeWindow noticeWindow = new();
    private string? error;
    private bool focusPaused;

    public Ff7Scene(GraphicsDevice device, Ff7Installation installation, string mediaToolsDirectory, Ff7ProjectionDepth projection, Func<int, Ff7MovieSource>? resolveMovie, CombinedSessionSave? envelope = null, IFf7ActorAppearance? appearance = null, bool audioEnabled = true, PcmAudioOutput? audioOutput = null, string? isolatedSettingsDirectory = null)
    {
        guestEffectCacheDirectory = Path.Combine(isolatedSettingsDirectory ?? Memoria.FF8.Platform.ApplicationPaths.Current.Cache, "ff8-battle-effects");
        guestEffectResources = new(guestEffectCacheDirectory);
        this.device = device;
        this.audioEnabled = audioEnabled;
        this.audioOutput = audioOutput ?? new PcmAudioOutput();
        ownsAudioOutput = audioOutput is null;
        this.installation = installation;
        this.mediaToolsDirectory = mediaToolsDirectory;
        this.projection = projection;
        this.resolveMovie = resolveMovie;
        this.appearance = appearance;
        this.envelope = envelope ?? new CombinedSessionSave { ActiveGame = SessionGame.Ff7 };
        suspendedGuests = new(this.envelope);
        var fontResources = Ff7FontResources.Load(installation);
        font = GraphicsHostReadiness.Initialize(() => new Ff7FontRenderer(device, fontResources));
        pixel = GraphicsHostReadiness.Initialize(() => new Texture2D(device, 1, 1));
        pixel.SetData(new[] { Color.White });
        triangles = GraphicsHostReadiness.Initialize(() => new GpuTriangleRenderer(device));
    }

    public Ff7Session? Session { get; private set; }
    public bool CanSave => error is null && Session?.CanSave == true;
    internal bool CanSaveMemoria => error is null && Session?.CanSaveMemoria == true;
    public bool IsTitle => Session is null;
    public bool UseHostDebugMenu { get; set; }
    public int RenderLimit { get; set; } = 2048;
    public bool IsDebugMenuOpen => debugMenu;
    internal void InvalidateGraphicsPresentation()
    {
        triangles.InvalidatePresentation();
    }

    public string? Error => error;
    public event Action<CombinedSessionSave>? SaveRequested;
    public event Action<InputFrame>? PlayerSaveRequested;
    public event Action<CombinedSessionSave>? WorldSwitchRequested;
    public event Action? ContinueRequested;
    public event Action? DebugMenuRequested;

    public void SuppressInitialPresses()
    {
        sharedInput.Read(default, default, false);
        sharedInput.SuppressHeldUiInput();
        pendingPressedKeys = 0;
        battlePointerRows.Clear();
    }

    public void ShowNotice(string message, double durationSeconds = NoticeWindow.DefaultDurationSeconds)
    {
        ShowNotice(() => message, durationSeconds);
    }

    public void ShowNotice(Func<string> message, double durationSeconds)
    {
        noticeWindow.Show(message, durationSeconds);
    }

    public void SetFocusPaused(bool paused)
    {
        focusPaused = paused;
        SetAudioPaused(paused || userPaused || debugMenu || error is not null);
        if (paused || userPaused || debugMenu || error is not null)
        {
            movie?.Suspend();
        }
        else
        {
            movie?.Resume();
        }
    }

    public void StartNewGame()
    {
        RunGuarded(() =>
        {
            bool retainDormant = IsTitle && suspendedGuests.HasPayload;
            Ff7Session fresh = Ff7Session.NewGame(installation);
            if (retainDormant)
            {
                CombinedSessionSave saved = CrossoverSaveAdapter.WithNewFf7Campaign(envelope, fresh.Capture());
                Attach(fresh, saved, suspendedGuests, retainedBattleAtbMode, originGameplayProfile);
            }
            else
            {
                bool discardMappedAppearance = envelope.Mappings.Length != 0;
                CombinedSessionSave saved = new() { ActiveGame = SessionGame.Ff7 };
                Attach(fresh, saved, new(saved), retainedMode: null, profile: null);
                if (discardMappedAppearance)
                {
                    appearance = null;
                }
            }
        });
    }

    public void Continue(CombinedSessionSave saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        saved = saved.RestoreLegacyFieldBattleResults();
        CrossoverSuspendedGuestState guestState = ReferenceEquals(saved, envelope) ? suspendedGuests : new(saved);
        Ff7SessionSave ff7 = saved.Ff7 ?? throw new InvalidDataException("This save contains no FFVII continuation.");
        GameplaySaveComponentDocument? origin = guestState.TryRead();
        BattleAtbMode? retainedMode = origin?.Progression?.Rules.Preferences.AtbMode;
        Ff7Session? restored = CrossoverSaveAdapter.HasSettledFf7GameOver(saved) ? null : Ff7Session.Restore(installation, ff7);
        OriginGameplayProfile? profile = null;
        try
        {
            profile = PrepareOriginGameplayProfile(saved, origin);
            Attach(restored, saved, guestState, retainedMode, profile, restoring: true);
        }
        catch
        {
            if (!ReferenceEquals(profile, originGameplayProfile))
            {
                profile?.Dispose();
            }
            if (!ReferenceEquals(restored, Session))
            {
                restored?.Dispose();
            }
            throw;
        }
    }

    internal CombinedSessionSave CapturePlayerSave(int slot)
    {
        bool original = slot > PlayerSaveStore.MemoriaSlotCount;
        if (original ? !CanSave : !CanSaveMemoria)
        {
            throw new InvalidOperationException(original ? "Original FFVII slots require the game to allow saving." : "Saving is unavailable at the current FFVII boundary.");
        }
        return Capture();
    }

    public CombinedSessionSave Capture()
    {
        CombinedSessionSave saved = CaptureMixedCombat(CaptureNativeSession());
        saved.Validate();
        return saved;
    }

    internal CombinedSessionSave CaptureTransferState()
    {
        return IsTitle && CrossoverSaveAdapter.HasSettledFf7GameOver(envelope) ? suspendedGuests.Capture(envelope) : Capture();
    }

    private CombinedSessionSave CaptureNativeSession()
    {
        Ff7Session session = Session ?? throw new InvalidOperationException("The FFVII title has no gameplay continuation to save.");
        return suspendedGuests.Capture(envelope with { ActiveGame = SessionGame.Ff7, Ff7 = session.Capture() with { AudioPresentation = CaptureAudioPresentation() } });
    }

    private long sliderInputFrame;

    public void Update(GameTime gameTime, KeyboardState keys, GamePadState pad = default, MouseState mouse = default, bool inputActive = true)
    {
        sliderInputFrame++;
        try
        {
            ownedDialogueText?.BeginFrame();
            ownedDialogueCanvas?.BeginFrame(gameTime.TotalGameTime);
            bool previousAcceptsInput = acceptsInput;
            acceptsInput = inputActive && !focusPaused;
            menuWheelDelta = previousAcceptsInput && acceptsInput ? mouse.ScrollWheelValue - pointerState.ScrollWheelValue : 0;
            pointerState = mouse;
            SampleSharedInput(keys, pad);
            if (focusPaused || userPaused)
            {
                movieSkipGesture.Reset();
                return;
            }
            if (IsTitle)
            {
                titleSeconds += gameTime.ElapsedGameTime.TotalSeconds;
            }
            noticeWindow.Advance(gameTime.ElapsedGameTime);
            PumpEnemyIntegration();
            if (ActivePlayerMenu?.IsCapturingControls != true && PlayerSaveRequested is not null && (semanticInput.Save || semanticInput.QuickLoad || semanticInput.SaveMenu || semanticInput.LoadMenu))
            {
                PlayerSaveRequested.Invoke(semanticInput);
                return;
            }
            if (sharedInput.DebugRoomRequested && ActivePlayerMenu?.IsCapturingControls != true)
            {
                if (IsPlayerMenuOpen)
                {
                    ClosePlayerMenu();
                }
                pendingPressedKeys = 0;
                sharedInput.SuppressHeldUiInput();
                if (UseHostDebugMenu)
                {
                    DebugMenuRequested?.Invoke();
                    return;
                }
                debugMenu = !debugMenu;
                guardianForceResetMenu = null;
                debugView = null;
                debugNavigationOpen = false;
                debugInspectorOpen = false;
                SelectDebugFamily(0);
                debugPointerPressed = true;
                SetAudioPaused(debugMenu);
                noticeWindow.Clear();
                if (debugMenu)
                {
                    movie?.Suspend();
                }
                else
                {
                    movie?.Resume();
                }
                return;
            }
            if (error is not null)
            {
                UpdateErrorPresentation();
                return;
            }
            if (debugMenu)
            {
                UpdateDebugMenu(keys, pad);
                return;
            }
            if (Session is null)
            {
                UpdateTitleAudio();
                if (!UpdateTitleConfig(keys, pad))
                {
                    UpdateTitle();
                }
                return;
            }
            if (UpdateEndingPresentation(gameTime.ElapsedGameTime))
            {
                return;
            }
            UpdateAutoSave(gameTime.ElapsedGameTime, Session);
            ObserveBattleEntry();
            if (UpdateBattleEntry(gameTime.ElapsedGameTime))
            {
                return;
            }
            if (Session.Battle is { } battle)
            {
                UpdateBattle(gameTime, battle);
                return;
            }
            if (Session.Highway is not null)
            {
                UpdateHighway(gameTime);
                return;
            }
            if (Session.ChocoboRace is not null)
            {
                UpdateChocobo(gameTime);
                return;
            }
            if (Session.Snowboard is not null)
            {
                UpdateSnowboard(gameTime);
                return;
            }
            if (Session.Condor is not null)
            {
                UpdateCondor(gameTime);
                return;
            }
            if (Session.Submarine is not null)
            {
                UpdateSubmarine(gameTime);
                return;
            }
            if (TryAdvanceAutoPlayPartyMenu())
            {
                return;
            }
            if (UpdateShop(gameTime, keys, pad) || UpdatePlayerMenu(gameTime, keys, pad))
            {
                return;
            }
            if (Session.HasPendingTick)
            {
                AdvanceFieldTick();
                RememberReportCheckpoint();
                UpdateAudio();
                PublishCurrentMovieCameraFrame();
                return;
            }
            ObserveLocationMovement(gameTime.ElapsedGameTime);
            AdvanceFieldClock(gameTime.ElapsedGameTime);
            UpdateAudio();
            if (autoPlay?.Running != true || autoPlay.Paused)
            {
                if (Session.World is null && UpdateNamingMenu())
                {
                    return;
                }
                UpdateSessionInput();
            }
            UpdateMovie();
            UpdateMovieSkip(gameTime.ElapsedGameTime);
            Ff7FieldTiming.Advance(sharedClock, TimeSpan.FromSeconds(Math.Min(gameTime.ElapsedGameTime.TotalSeconds, 0.25)), TimingScene, RequiresRealTimeFieldInput, AdvanceCallback, ref tickRemainder);
            PublishCurrentMovieCameraFrame();

            bool AdvanceCallback()
            {
                if (autoPlay?.Running == true && !autoPlay.Paused)
                {
                    AdvanceAutoPlay();
                    if (error is not null || autoPlay.Paused)
                    {
                        return false;
                    }
                }
                else
                {
                    ApplyLogicalInput();
                    AdvanceFieldTick();
                }
                RememberReportCheckpoint();
                UpdateAudio();
                if (IsShopMenuPresentation || IsStoryPlayerMenuPending || Session.Battle is not null || Session.Highway is not null || Session.ChocoboRace is not null || Session.Snowboard is not null || Session.Condor is not null || Session.Submarine is not null)
                {
                    tickRemainder = 0;
                    return false;
                }
                return true;
            }
        }
        catch (Exception exception) when (exception is FieldExecutionException or InvalidDataException or NotSupportedException or InvalidOperationException or IOException or TimeoutException)
        {
            SetError(exception);
        }
    }

    public void Draw(SpriteBatch batch, Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }
        ObserveBattleEntry();
        if (battleEntry is { } entry && error is null && !debugMenu)
        {
            RunGuarded(() => entry.Draw(device, batch, bounds, captureBounds => DrawScene(batch, captureBounds, battleEntrySource: true)));
            return;
        }
        DrawScene(batch, bounds);
    }

    private void DrawScene(SpriteBatch batch, Rectangle bounds, bool battleEntrySource = false)
    {
        if (IsEndingPresentationActive)
        {
            RunGuarded(() => DrawEndingPresentation(batch, bounds));
            return;
        }
        Rectangle windowBounds = bounds;
        if (IsTitle)
        {
            titleBackground ??= GraphicsHostReadiness.Initialize(() => new TitleSceneRenderer(device, TitleSceneStyle.FinalFantasyVII));
            titleArtwork ??= GraphicsHostReadiness.Initialize(() => new TitleArtworkRenderer(device, TitleSceneStyle.FinalFantasyVII));
            titleBackground.Draw(windowBounds, titleSeconds);
            titleArtwork.Draw(windowBounds, titleSeconds, GraphicsDeviceSettings.SceneMsaaSamples(device));
        }
        Memoria.FF8.Runtime.PixelBounds fit = Memoria.FF8.Runtime.ViewportLayout.Fit(320, 240, bounds.Width, bounds.Height);
        bounds = new Rectangle(bounds.X + fit.X, bounds.Y + fit.Y, fit.Width, fit.Height);
        Rectangle sceneBounds = bounds;
        Ff7BattleSession? displayedBattle = battleEntrySource ? null : Session?.Battle;
        bool bufferingMovie = IsMovieBuffering;
        // The player menu clears the entire viewport. Keep initial field setup and active story presentations on their normal draw path.
        bool fieldCoveredByMenu = IsPlayerMenuOpen && renderer is not null && Session is { World: null, Battle: null, Highway: null, ChocoboRace: null, Snowboard: null, Condor: null, Submarine: null } fieldSession && renderedGeneration == fieldSession.FieldGeneration && Ff7Session.CanOpenFieldPlayerMenu(fieldSession.Host.Process);
        if (Session is not null && error is null && !bufferingMovie && !fieldCoveredByMenu)
        {
            PixelBounds target = ViewportLayout.FieldRenderTarget(windowBounds.Width, windowBounds.Height, RenderLimit);
            Rectangle renderBounds = new(0, 0, target.Width, target.Height);
            RunGuarded(() =>
            {
                if (displayedBattle is { } battle)
                {
                    RenderBattle(battle, renderBounds);
                }
                else if (Session.Highway is { } highway)
                {
                    RenderHighway(highway, renderBounds);
                }
                else if (Session.ChocoboRace is { } race)
                {
                    RenderChocobo(race, renderBounds);
                }
                else if (Session.Snowboard is { } snowboard)
                {
                    RenderSnowboard(snowboard, renderBounds);
                }
                else if (Session.Condor is not null)
                {
                    RenderCondor(renderBounds);
                }
                else if (Session.Submarine is not null)
                {
                    RenderSubmarine(renderBounds);
                }
                else
                {
                    RenderField(renderBounds);
                }
            });
        }
        var fieldContent = DrawFieldSideBars(batch, windowBounds, fieldCoveredByMenu || bufferingMovie);
        batch.Begin(samplerState: SamplerState.PointClamp, blendState: BlendState.AlphaBlend);
        try
        {
            if (Session is null)
            {
                DrawTitle(batch, windowBounds);
            }
            else if (!fieldCoveredByMenu)
            {
                if (bufferingMovie)
                {
                    batch.Draw(pixel, windowBounds, Color.Black);
                }
                Rectangle? movieBounds = null;
                if (Session.World is null && displayedBattle is null && Session.Highway is null && Session.ChocoboRace is null && Session.Snowboard is null && Session.Condor is null && Session.Submarine is null)
                {
                    movieBounds = movie?.Draw(batch, bounds);
                }
                if (!StandaloneSenseScan && !bufferingMovie && (renderer is not null || Session.World is not null || Session.Battle is not null || Session.Highway is not null || Session.ChocoboRace is not null || Session.Snowboard is not null || Session.Condor is not null || Session.Submarine is not null) && error is null)
                {
                    PixelBounds fieldFit = ViewportLayout.Fit(triangles.Target.Width, triangles.Target.Height, windowBounds.Width, windowBounds.Height);
                    sceneBounds = new(windowBounds.X + fieldFit.X, windowBounds.Y + fieldFit.Y, fieldFit.Width, fieldFit.Height);
                    if (movieBounds is { } movieDestination)
                    {
                        // The movie and field surface have independent fits. Clip at composition so resampling cannot spill into the bars.
                        movieOverlayRasterizer ??= new() { CullMode = CullMode.None, ScissorTestEnable = true };
                        try
                        {
                            batch.End();
                            DrawMovieOverlay(batch, triangles.Target, sceneBounds, movieDestination, movieOverlayRasterizer);
                        }
                        finally
                        {
                            batch.Begin(samplerState: SamplerState.PointClamp, blendState: BlendState.AlphaBlend);
                        }
                    }
                    else if (fieldContent is { } field)
                    {
                        batch.Draw(triangles.Target, field.Destination, field.Source, Color.White);
                    }
                    else
                    {
                        batch.Draw(triangles.Target, sceneBounds, Color.White);
                    }
                }
                if (error is null)
                {
                    if (displayedBattle is { } battle)
                    {
                        DrawBattle(batch, windowBounds, sceneBounds, battle);
                        int battleFade = battle.ResultReady ? BattleResultsExitAlpha : battle.ExitFadeAlpha;
                        if (battleFade > 0)
                        {
                            batch.Draw(pixel, windowBounds, Color.Black * (battleFade / 255f));
                        }
                    }
                    else if (Session.Highway is { } highway)
                    {
                        DrawHighwayHud(batch, sceneBounds, highway);
                    }
                    else if (Session.Condor is { } condor)
                    {
                        DrawCondor(batch, sceneBounds, condor.Frame);
                    }
                    else if (Session.Submarine is { } submarine)
                    {
                        DrawSubmarine(batch, sceneBounds, submarine.Frame);
                    }
                    else if (Session.ChocoboRace is null && Session.Snowboard is null)
                    {
                        DrawDialogues(batch, bounds);
                    }
                    Ff7WorldRuntime? world = displayedBattle is null ? Session.World : null;
                    int worldFade = world?.PresentationFadeAlpha ?? 0;
                    if (worldFade > 0)
                    {
                        Color fadeColor = world?.PresentationWhiteFade == true ? new(worldFade, worldFade, worldFade) : Color.Black * (worldFade / 255f);
                        batch.Draw(pixel, windowBounds, fadeColor);
                    }
                }
            }
            if (error is null)
            {
                DrawPlayerMenu(batch, windowBounds);
                DrawNamingMenu(windowBounds);
                DrawShop(batch, windowBounds);
            }
            DrawMovieSkipHint(windowBounds);
            if (debugMenu)
            {
                DrawDebugMenu(batch, windowBounds);
            }
            if (!battleEntrySource && !debugMenu && dialogueCanvas is not null && noticeWindow.Text is { } notice)
            {
                noticeWindow.Draw(dialogueCanvas, SharedTheme(), windowBounds.Width, windowBounds.Height, notice);
            }
            if (error is not null)
            {
                DrawErrorPresentation(windowBounds);
            }
        }
        catch (Exception exception) when (exception is FieldExecutionException or InvalidDataException or NotSupportedException or InvalidOperationException or IOException)
        {
            SetError(exception);
        }
        finally
        {
            batch.End();
        }
    }

    private void Attach(Ff7Session? session, CombinedSessionSave saved, CrossoverSuspendedGuestState guestState, BattleAtbMode? retainedMode, OriginGameplayProfile? profile, bool restoring = false)
    {
        highwayOwner = null;
        ReleaseHighwayVisuals();
        chocoboOwner = null;
        ReleaseChocoboVisuals();
        ReleaseSnowboardPresentation();
        ResetAutoPlay();
        DisposeNamingPresentation();
        DisposePlayerMenu();
        DisposeShopMenu();
        StopAudio();
        ResetMixedCombat();
        DisposeBattleArchives();
        if (Session is { } previous)
        {
            previous.PartyChanged -= RefreshMappedFieldCombat;
            previous.BeginGuestFieldEntry = null;
            previous.ReadGuestRosterLevel = null;
            previous.Dispose();
        }
        StopMovie();
        ResetEndingPresentation();
        preparedMovieSource = null;
        preparedMovieIdentity = null;
        Session = session;
        ResetBattleEntry();
        battleEntryObserved = session?.Battle is not null;
        envelope = saved;
        suspendedGuests = guestState;
        retainedBattleAtbMode = retainedMode;
        ReplaceOriginGameplayProfile(profile);
        autoSave.Reset(restoring && session is not null ? ReadAutoSaveLocation(session) : null);
        nativeOnlyBattle = session?.Battle is { GuestVitalsBindings.Count: 0 } nativeBattle ? nativeBattle : null;
        renderedGeneration = -1;
        renderer = null;
        ResetBattlePresentation();
        if (session is not null)
        {
            AttachEnemyIntegration();
            session.PartyChanged += RefreshMappedFieldCombat;
            AttachCharacterIdentity(session);
            if (!restoring && MixedCombatEnabled)
            {
                session.SetFullCombatEnabled(true);
            }
            session.Host.NativeBlinkCamera = BlinkCamera;
            session.DialogueMessageSpeed = native => Ff7DialoguePresentationPolicy.MessageSpeed(native, dialoguePreferences?.Invoke().FieldMessageSpeed ?? 3);
            RestoreAudioPresentation(saved.Ff7?.AudioPresentation, restoring);
            session.PresentationCommand = PresentationCommand;
            if (restoring)
            {
                battleInputOwner = session.Battle?.ReadyPlayer;
            }
        }
        else
        {
            titleSelection = 1;
        }
        ResetWorldPresentation();
        ResetInterpolationPresentation();
        dialogueTokens.Clear();
        commonDialoguePages.Clear();
        reportCheckpoint = null;
        error = null;
        noticeWindow.Clear();
        debugMenu = false;
        guardianForceResetMenu = null;
        tickRemainder = 0;
        RememberReportCheckpoint();
    }

    private FieldSideBarBlur? ff7FieldSideBarBlur;

    private (Rectangle Source, Rectangle Destination)? DrawFieldSideBars(SpriteBatch batch, Rectangle window, bool fieldCovered)
    {
        if (fieldCovered || error is not null || !PresentationPreferences.BlurFieldSideBars || renderer is null ||
            Session is not { Battle: null, World: null, Highway: null, ChocoboRace: null, Snowboard: null, Condor: null, Submarine: null } session ||
            session.Host.Process.Movie is { Playing: true })
        {
            return null;
        }
        Texture2D surface = triangles.Target;
        PixelBounds content = renderer.GetContentBounds(surface.Height);
        if (content.Width == 0 || content.Width == surface.Width)
        {
            return null;
        }
        PixelBounds fit = ViewportLayout.Fit(surface.Width, surface.Height, window.Width, window.Height);
        Rectangle bounds = new(window.X + fit.X, window.Y + fit.Y, fit.Width, fit.Height);
        (Rectangle left, Rectangle right) = FieldSideBarBlur.GetDestinations(content, surface.Width, surface.Height, bounds);
        ff7FieldSideBarBlur ??= new(device);
        ff7FieldSideBarBlur.Prepare(batch, surface, content, left.Width > 0, right.Width > 0);
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);
        try
        {
            ff7FieldSideBarBlur.Draw(batch, left, right);
        }
        finally
        {
            batch.End();
        }
        return (new(content.X, content.Y, content.Width, content.Height), new(left.Right, bounds.Y, right.Left - left.Right, bounds.Height));
    }

    private void RenderField(Rectangle bounds)
    {
        Ff7Session session = Session!;
        if (session.World is { } world)
        {
            RenderWorld(world, bounds);
            return;
        }
        if (renderer is null || renderedGeneration != session.FieldGeneration)
        {
            customLightingEffects.Clear();
            renderer = new Ff7FieldRenderer(session.Field, session.Models.Select((model, index) => (model, index)).ToDictionary(pair => pair.index, pair => pair.model), new(session.FieldNearPlane, projection.FarPlane), appearance);
            renderedGeneration = session.FieldGeneration;
        }
        Ff7FieldProcess state = session.Host.Process;
        PcFieldCamera? camera = CurrentMovieCamera();
        PcFieldCamera effectCamera = camera ?? session.Field.Cameras[0];
        var (sampledActors, cameraOffset, cameraShake, presentation, springFraction) = SampleFieldPresentation(session, state, camera);
        PcFieldCamera? eligibilityCamera = state.Movie is { Playing: true } ? BlinkCamera() : effectCamera;
        Ff7ActorVisual[] actors = sampledActors.Where(actor => IsDrawableActor(actor, eligibilityCamera, cameraOffset, state.CameraFollowPlayer == false)).Select(actor => CreateFieldActorVisual(actor, state, springFraction) with
        {
            ModelEffects = presentation.WaterEffects.TryGetValue(actor.Slot, out Ff7ModelRenderOverrides? waterEffect) ? waterEffect : ModelEffects(actor, effectCamera)
        }).ToArray();
        Ff7FieldRenderFrame frame = new(0, cameraOffset, actors, state.BackgroundStates, state.Movie is { Playing: true }, camera, state.MovieBackgroundEnabled, state.PaletteRows, state.PaletteVersion)
        {
            Layer2Depth = state.BackgroundLayer2Depth,
            Layer3Depth = state.BackgroundLayer3Depth,
            Layer2ScrollX16 = state.BackgroundLayer2Scroll?.OffsetX16 ?? 0,
            Layer2ScrollY16 = state.BackgroundLayer2Scroll?.OffsetY16 ?? 0,
            Layer3ScrollX16 = state.BackgroundLayer3Scroll?.OffsetX16 ?? 0,
            Layer3ScrollY16 = state.BackgroundLayer3Scroll?.OffsetY16 ?? 0,
            BackgroundCameraShakePixels = cameraShake,
            WaterSplashes = presentation.WaterSplashes,
            FieldHidden = state.FadeState?.HidesField == true,
            FieldColorArgb = state.FadeState?.FieldColorArgb,
            QuadColorArgb = state.FadeState?.QuadColorArgb,
            QuadBlend = FadeQuadBlend(state.FadeState),
            PlayerPointer = PlayerPointer(sampledActors, effectCamera, cameraOffset)
        };
        renderer.Render(triangles, Math.Max(1, bounds.Width), Math.Max(1, bounds.Height), frame);
    }

    internal static Ff7ActorVisual CreateFieldActorVisual(Ff7Actor actor, Ff7FieldProcess state, float fraction)
    {
        return new Ff7ActorVisual(actor.Entity, actor.Model, checked(actor.X4096 + actor.OffsetX * 4096), checked(actor.Y4096 + actor.OffsetY * 4096), checked(actor.Z4096 + actor.OffsetZ * 4096), checked((byte)actor.Direction), actor.Animation, actor.AnimationFrame16, actor.Visible)
        {
            PartyCharacter = actor.PartyCharacter,
            PhysicalSlot = actor.Slot,
            NativeTransparencyMode = actor.NativeTransparency?.Mode ?? 0,
            AutomaticBlinkDisabled = actor.AutomaticBlinkDisabled,
            NativeEyeLeft = actor.NativeEyeLeft,
            NativeEyeRight = actor.NativeEyeRight,
            FirstAnimationFrame = actor.FirstAnimationFrame,
            LastAnimationFrame = actor.LastAnimationFrame,
            AnimationLoop = actor.AnimationLoop && !actor.HoldAnimation && !actor.AnimationStopped,
            FieldGait = Ff7ActorPresentation.ReadGait(actor, state),
            FieldLoopClock = Ff7ActorPresentation.ReadLoopClock(actor, state),
            SpringSample = new(state.Tick, actor.PlacementEpoch, actor.AppearanceEpoch, fraction)
        };
    }

    internal static bool IsDrawableActor(Ff7Actor presented, PcFieldCamera? camera, Vector2N cameraOffset, bool screenMarginOverride)
    {
        if (!presented.Visible)
        {
            return false;
        }
        System.Numerics.Vector3 point = new(presented.X4096 / 4096f + presented.OffsetX, presented.Y4096 / 4096f + presented.OffsetY, presented.Z4096 / 4096f + presented.OffsetZ);
        return Ff7NativeBlink.EligiblePoint(point, camera, cameraOffset, screenMarginOverride);
    }

    internal static TriangleBlend FadeQuadBlend(Ff7FadeProcess? fade)
    {
        return fade?.QuadBlend switch
        {
            null or Ff7FadeQuadBlend.Alpha => TriangleBlend.Alpha,
            Ff7FadeQuadBlend.Additive => TriangleBlend.Add,
            _ => throw new NotSupportedException("The FFVII fade process requires an admitted native quad blend.")
        };
    }

    internal static Vector2N FieldCameraOffset(Ff7FieldProcess state, PcFieldCamera? movieCamera = null)
    {
        return Ff7NativeCamera.PresentationOffset(state, movieCamera);
    }

    private void PresentationCommand(FieldCommand command)
    {
        throw new NotSupportedException($"FFVII presentation does not implement {command.GetType().Name}.");
    }

    private void UpdateTitle()
    {
        int count = CanResumeMixedOrigin ? 4 : 3;
        titleSelection = Math.Min(titleSelection, count - 1);
        if (semanticInput.MenuVertical != 0)
        {
            titleSelection = (titleSelection + Math.Sign(semanticInput.MenuVertical) + count) % count;
        }
        if (semanticInput.Confirm)
        {
            if (titleSelection == 0)
            {
                StartNewGame();
            }
            else if (titleSelection == 1)
            {
                ContinueRequested?.Invoke();
            }
            else if (titleSelection == 2)
            {
                OpenTitleConfig();
            }
            else
            {
                ResumeMixedOrigin();
            }
        }
    }

    private void UpdateDebugMenu(KeyboardState keys, GamePadState pad)
    {
        if (guardianForceResetMenu is { IsOpen: true } menu)
        {
            UpdateSharedMenuInput(menu, keys, pad, ref debugPointerPressed);
            if (!menu.IsOpen)
            {
                guardianForceResetMenu = null;
                sharedInput.SuppressHeldUiInput();
            }
            return;
        }
        if (semanticInput.Cancel)
        {
            if (debugNavigationOpen || debugInspectorOpen)
            {
                debugNavigationOpen = false;
                debugInspectorOpen = false;
                return;
            }
            debugMenu = false;
            movie?.Resume();
            SetAudioPaused(false);
            return;
        }
        if (semanticInput.MenuHorizontal != 0)
        {
            SelectDebugFamily(debugFamily + Math.Sign(semanticInput.MenuHorizontal));
            debugNavigationOpen = false;
            debugInspectorOpen = false;
        }
        if (debugInspectorOpen && (semanticInput.MenuVertical != 0 || semanticInput.MenuPage != 0))
        {
            float scroll = semanticInput.MenuPage != 0 ? semanticInput.MenuPage * 250 : semanticInput.MenuVertical * 46;
            debugInspectorScroll?.ScrollBy(scroll);
        }
        else if (semanticInput.MenuVertical != 0)
        {
            int[] visible = DebugCommands.ToArray();
            int direction = Math.Sign(semanticInput.MenuVertical);
            int current = Array.IndexOf(visible, debugSelection);
            int next = current < 0 ? direction > 0 ? 0 : visible.Length - 1 : (current + direction + visible.Length) % visible.Length;
            debugSelection = visible[next];
            debugInspectorOffset = 0;
        }
        if (semanticInput.Confirm && !debugNavigationOpen && !debugInspectorOpen)
        {
            ActivateDebugSelection();
        }
        if (debugMenu)
        {
            UpdateDebugPointer();
        }
    }

    private void ActivateDebugSelection()
    {
        if (!DebugCommandEnabled(debugSelection))
        {
            return;
        }
        if (debugSelection == GuardianForceResetDebugCommand)
        {
            OpenGuestGuardianForceReset();
            return;
        }
        if (debugSelection == PerformanceTraceDebugCommand && PerformanceTraceRequested is not null)
        {
            debugMenu = false;
            SetAudioPaused(false);
            movie?.Resume();
            sharedInput.SuppressHeldUiInput();
            PerformanceTraceRequested.Invoke();
            return;
        }
        if (debugSelection == BattlePolicyDebugCommand)
        {
            if (Session is { } session)
            {
                session.SetFullCombatEnabled(!session.Progress.FullCombatEnabled);
                ShowNotice(session.Progress.FullCombatEnabled ? DebugText("debug.ff7.battle.full.notice", "Full combat is enabled for the next battle.") : DebugText("debug.ff7.battle.automatic.notice", "Instant victory is enabled for the next battle."));
            }
            return;
        }
        if (debugSelection == RandomEncountersDebugCommand)
        {
            if (Session is { } session)
            {
                session.SetRandomEncountersEnabled(!session.Progress.RandomEncountersEnabled);
                ShowNotice(session.Progress.RandomEncountersEnabled ? DebugText("debug.ff7.battle.encounters.enabled", "Native random encounters are enabled.") : DebugText("debug.ff7.battle.encounters.disabled", "Random encounters are disabled. Scripted battles remain enabled."));
            }
            return;
        }
        if (debugSelection == 3)
        {
            ApplyAutoPlayCommand(autoPlay?.Running == true && !autoPlay.Paused ? "pause" : "start");
            debugMenu = false;
            SetAudioPaused(false);
            movie?.Resume();
            return;
        }
        if (debugSelection == 2)
        {
            ToggleDialoguePresentation();
            return;
        }
        if (debugSelection == 0)
        {
            SaveRequested?.Invoke(Capture());
        }
        else
        {
            WorldSwitchRequested?.Invoke(Capture());
        }
    }

    private void DrawTitle(SpriteBatch batch, Rectangle windowBounds)
    {
        SystemTextRenderer text = dialogueText ?? throw new InvalidOperationException("FFVII title requires shared text presentation.");
        string[] choices = CanResumeMixedOrigin ? TitleChoicesWithReturn : TitleChoices;
        float size = Math.Min(windowBounds.Height * 0.044f, windowBounds.Width * 0.06f);
        float rowHeight = windowBounds.Height * (CanResumeMixedOrigin ? 0.058f : 0.074f);
        // The FFVII wordmark underline ends at y = 568 in the artwork's 900-unit design height.
        float blackAreaTop = windowBounds.Y + windowBounds.Height * (568f / 900f);
        float groupHeight = rowHeight * (choices.Length - 1) + text.MeasureWrapped(choices[^1], size, float.PositiveInfinity, "Times New Roman").Y;
        float top = (blackAreaTop + windowBounds.Bottom - groupHeight) / 2;
        for (int index = 0; index < choices.Length; index++)
        {
            Vector2 measured = text.MeasureWrapped(choices[index], size, float.PositiveInfinity, "Times New Roman");
            float y = top + rowHeight * index;
            text.DrawCentered(batch, choices[index], size, new Vector2(windowBounds.Center.X, y), Color.White, "Times New Roman");
            if (index == titleSelection)
            {
                float pointerHeight = size * 0.85f;
                dialogueCanvas?.MenuPointer(new UiRect(windowBounds.Center.X - measured.X / 2 - pointerHeight * 1.8f, y + (measured.Y - pointerHeight) / 2, pointerHeight * 1.5f, pointerHeight));
            }
        }
    }

    private void DrawDebugMenu(SpriteBatch batch, Rectangle bounds)
    {
        DrawSharedDebugMenu(bounds);
    }

    private void DrawPlain(SpriteBatch batch, string value, int x, int y, Rectangle bounds, int color = 7)
    {
        Vector2 scale = new(bounds.Width / 320f, bounds.Height / 240f);
        if (!UseNativeDialogue && dialogueText is not null && dialoguePreferences is not null)
        {
            UiPreferences preferences = dialoguePreferences();
            Color tint = color switch
            {
                0 => Color.Gray,
                6 => Color.Yellow,
                _ => Color.White
            };
            dialogueText.DrawLine(batch, value, 12 * scale.X, new Vector2(bounds.X + x * scale.X, bounds.Y + y * scale.Y), tint, preferences.UiFontFamily);
            return;
        }
        font.DrawPlain(batch, value, new Vector2(bounds.X + x * scale.X, bounds.Y + y * scale.Y), scale, color);
    }

    private void DrawWindow(SpriteBatch batch, Rectangle window, Rectangle bounds)
    {
        Rectangle area = Logical(window, bounds);
        DrawWindow(batch, new UiRect(area.X, area.Y, area.Width, area.Height), Math.Max(1, bounds.Width / 320));
    }

    private void DrawWindow(SpriteBatch batch, UiRect area, int line)
    {
        if (!UseNativeDialogue && dialogueCanvas is not null && dialoguePreferences is not null)
        {
            UiPreferences preferences = dialoguePreferences();
            UiTheme theme = dialogueTheme?.Invoke() ?? standaloneMenuTheme.Resolve(preferences);
            theme.Panel(dialogueCanvas, area);
            return;
        }
        Fill(area.X, area.Y, area.Width, area.Height, new Color(0, 0, 80, 240));
        Fill(area.X, area.Y, area.Width, line, Color.White);
        Fill(area.X, area.Y + area.Height - line, area.Width, line, Color.White);
        Fill(area.X, area.Y, line, area.Height, Color.White);
        Fill(area.X + area.Width - line, area.Y, line, area.Height, Color.White);

        void Fill(float x, float y, float width, float height, Color color)
        {
            batch.Draw(pixel, new Vector2(x, y), null, color, 0, Vector2.Zero, new Vector2(width, height), SpriteEffects.None, 0);
        }
    }

    private static Rectangle Logical(Rectangle value, Rectangle bounds)
    {
        return new Rectangle(bounds.X + value.X * bounds.Width / 320, bounds.Y + value.Y * bounds.Height / 240, Math.Max(1, value.Width * bounds.Width / 320), Math.Max(1, value.Height * bounds.Height / 240));
    }

    private Texture2D CreateTexture(PcTexture source)
    {
        var decoded = Ff7FieldRenderer.DecodeTexture(source);
        Color[] colors = decoded.Pixels.Select(pixel => Color.FromNonPremultiplied(pixel.R, pixel.G, pixel.B, pixel.A)).ToArray();
        return UploadTexture(decoded.Width, decoded.Height, colors);
    }

    private Texture2D UploadTexture(int width, int height, Color[] colors)
    {
        Texture2D texture = new(device, width, height);
        texture.SetData(colors);
        return texture;
    }

    private static string Wrap(string value, int columns)
    {
        List<string> lines = new();
        foreach (string source in value.Replace('\r', ' ').Split('\n'))
        {
            string remaining = source;
            while (remaining.Length > columns)
            {
                int split = remaining.LastIndexOf(' ', columns);
                if (split < 1)
                {
                    split = columns;
                }
                lines.Add(remaining[..split]);
                remaining = remaining[split..].TrimStart();
            }
            lines.Add(remaining);
        }
        return string.Join('\n', lines.Take(11));
    }

    private void RunGuarded(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is FieldExecutionException or InvalidDataException or NotSupportedException or InvalidOperationException or IOException)
        {
            SetError(exception);
        }
    }

    private void SetError(Exception exception)
    {
        if (error is not null)
        {
            return;
        }
        error = exception.Message;
        movie?.Suspend();
        SetAudioPaused(true);
        CaptureFf7Error(exception);
        Console.Error.WriteLine($"FFVII stopped: {exception}");
    }

    public void Dispose()
    {
        ResetBattleEntry();
        ReleaseChocoboVisuals();
        ReleaseSnowboardPresentation();
        ResetAutoPlay();
        ResetMixedCombat();
        DisposeGuestCapabilityPreparation();
        StopMovie();
        ResetEndingPresentation();
        DisposeNamingPresentation();
        DisposePlayerMenu();
        DisposeShopMenu();
        StopAudio();
        if (Session is { } session)
        {
            session.BeginGuestFieldEntry = null;
            session.ReadGuestRosterLevel = null;
            session.Dispose();
        }
        ReplaceOriginGameplayProfile(null);
        guestEffectResources.Dispose();
        mappedAppearanceAssets?.Dispose();
        enemyIntegrationMods?.Dispose();
        DisposeDialoguePresentation();
        errorReporter?.Dispose();
        reportClipboard.Dispose();
        DisposeBattleArchives();
        arenaSurfaceCapture?.Dispose();
        ReleaseHighwayVisuals();
        if (ownsAudioOutput)
        {
            audioOutput.Dispose();
        }
        triangles.Dispose();
        ff7FieldSideBarBlur?.Dispose();
        movieOverlayRasterizer?.Dispose();
        enemyScanRenderer?.Dispose();
        titleBackground?.Dispose();
        titleArtwork?.Dispose();
        numberWindowAtlas?.Dispose();
        pixel.Dispose();
        font.Dispose();
    }

    private void DisposeBattleArchives()
    {
        battleRenderer = null;
        battleArenaResources = null;
        battleArchive?.Dispose();
        battleArchive = null;
        battleMagicArchive?.Dispose();
        battleMagicArchive = null;
    }
}
