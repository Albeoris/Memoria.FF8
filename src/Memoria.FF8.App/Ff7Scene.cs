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
    public string? ExternalAudioPath { get; init; }
    public MovieAudioOverlay? Voice { get; init; }
    public Func<int, long, PcMovieCamera?>? SnapshotCameraFrame { get; init; }

    // FFNx starts the independent _va layer at three times the movie master gain.
    public static MovieAudioOverlay? VoiceLayer(Ff7MovieResources resource) => resource.ExternalVoicePath is { } path ? new(path, 3) : null;

    public MovieInformation NativeInformation => new(Information.Width, Information.Height, LogicalFramesPerSecond, NativeFrameCount / LogicalFramesPerSecond, NativeFrameCount);

    internal static (int Count, double Rate) ReadTimeline(MovieInformation information, bool replacement, int cameraCount)
    {
        if (!replacement || information.FramesPerSecond is 15 or 30)
        {
            return (ReadNativeFrameCount(information), 15);
        }
        int images = information.FrameCount;
        double fps = information.FramesPerSecond;
        if (images < 1 || !double.IsFinite(fps) || fps <= 0)
        {
            throw new NotSupportedException("A replacement movie requires a positive frame rate and an exact image count.");
        }
        // A retimed clip may preserve one or two encoded images for each logical camera sample.
        // Keep those indices, including a final partial pair, when seeking or restoring a movie.
        if (cameraCount == images)
        {
            return (cameraCount, fps);
        }
        if (cameraCount == (images - 1) / 2 + 1)
        {
            return (cameraCount, fps / 2);
        }
        return (checked((int)Math.Ceiling(images * 15d / fps)), 15);
    }

    internal static int ReadNativeFrameCount(MovieInformation information)
    {
        if (information.FrameCount < 1 || information.FramesPerSecond is not (15 or 30))
        {
            throw new NotSupportedException("FFVII movie presentation requires an exact decoded frame count and a 15 or 30 fps original-resource timeline.");
        }
        // Scripts and cameras use 15 Hz even when the encoded video contains two
        // images per logical frame. Include a final partial logical interval.
        int imagesPerFrame = (int)(information.FramesPerSecond / 15);
        return (information.FrameCount - 1) / imagesPerFrame + 1;
    }
}

internal sealed partial class Ff7Scene : IDisposable
{
    private readonly GraphicsDevice device;
    private readonly bool audioEnabled;
    private readonly PcmAudioOutput audioOutput;
    private readonly bool ownsAudioOutput;
    private Ff7Installation installation;
    private readonly string mediaToolsDirectory;
    private readonly Ff7ProjectionDepth projection;
    private readonly Func<int, Ff7MovieSource>? resolveMovie;
    private IFf7ActorAppearance? appearance;
    private readonly LaunchOptions? appearanceOptions;
    private CrossoverAppearance? crossoverAppearance;

    private IFf7ActorAppearance? FieldAppearance => crossoverAppearance?.ForFf7Field(appearance) ?? appearance;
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
    private IReadOnlyList<Ff7FieldModelResources>? renderedModels;
    private double tickRemainder;
    private int titleSelection;
    private bool debugMenu => debugRoom?.IsOpen == true;
    private readonly NoticeWindow noticeWindow = new();
    private string? error;
    private bool focusPaused;

    public Ff7Scene(GraphicsDevice device, Ff7Installation installation, string mediaToolsDirectory, Ff7ProjectionDepth projection, Func<int, Ff7MovieSource>? resolveMovie, CombinedSessionSave? envelope = null, IFf7ActorAppearance? appearance = null, bool audioEnabled = true, PcmAudioOutput? audioOutput = null, string? isolatedSettingsDirectory = null, LaunchOptions? appearanceOptions = null)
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
        this.appearanceOptions = appearanceOptions;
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

    public void SuppressInitialPresses()
    {
        sharedInput.Read(default, default, false);
        sharedInput.SuppressHeldUiInput();
        pendingPressedKeys = 0;
        battlePointerRows.Clear();
        titleMenuBounds = default;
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
            try
            {
                if (retainDormant)
                {
                    CombinedSessionSave saved = CrossoverSaveAdapter.WithNewFf7Campaign(envelope, fresh.Capture());
                    Attach(fresh, saved, suspendedGuests, retainedBattleAtbMode, originGameplayProfile);
                }
                else
                {
                    bool discardMappedAppearance = envelope.Ff8GuestsInFf7.Length != 0;
                    CombinedSessionSave saved = new() { ActiveGame = SessionGame.Ff7 };
                    Attach(fresh, saved, new(saved), retainedMode: null, profile: null);
                    if (discardMappedAppearance)
                    {
                        appearance = null;
                    }
                }
            }
            finally
            {
                if (!ReferenceEquals(fresh, Session))
                {
                    fresh.Dispose();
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
        Ff7Session? restored = CrossoverSaveAdapter.HasSettledFf7GameOver(saved) ? null : RestoreWithVisitors(saved, ff7);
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

    internal CombinedSessionSave CaptureWorldState()
    {
        return suspendedGuests.Capture(envelope);
    }

    internal CombinedSessionSave CaptureTransferState()
    {
        return IsTitle && CrossoverSaveAdapter.HasSettledFf7GameOver(envelope) ? CaptureWorldState() : Capture();
    }

    private CombinedSessionSave CaptureNativeSession()
    {
        Ff7Session session = Session ?? throw new InvalidOperationException("The FFVII title has no gameplay continuation to save.");
        return CaptureWorldState() with { ActiveGame = SessionGame.Ff7, Ff7 = session.Capture() with { AudioPresentation = CaptureAudioPresentation() } };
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
            MouseState previousPointer = pointerState;
            pointerState = mouse;
            SampleSharedInput(keys, pad);
            if (focusPaused || userPaused)
            {
                movieSkipGesture.Reset();
                return;
            }
            if (opening is not null && error is null)
            {
                UpdateOpeningCredits(gameTime.ElapsedGameTime);
                return;
            }
            if (IsTitle)
            {
                titleSeconds += gameTime.ElapsedGameTime.TotalSeconds;
            }
            noticeWindow.Advance(gameTime.ElapsedGameTime);
            PumpEnemyIntegration();
            if (deferredSwitch is { Pending: true } && deferredSwitch.TakeWhenReady(Session, CanSwitchWorld && !IsPlayerMenuOpen && debugRoom?.IsOpen != true))
            {
                RequestWorldSwitch();
                return;
            }
            if (ActivePlayerMenu?.IsCapturingControls != true && PlayerSaveRequested is not null && (semanticInput.Save || semanticInput.QuickLoad || semanticInput.SaveMenu || semanticInput.LoadMenu))
            {
                PlayerSaveRequested.Invoke(semanticInput);
                return;
            }
            if (MenuController.DebugRoomShortcut(sharedInput, debugRoom) && ActivePlayerMenu?.IsCapturingControls != true)
            {
                if (debugRoom is { IsOpen: true } room)
                {
                    room.Navigate(MenuInput.Cancel);
                    if (!room.IsOpen)
                    {
                        EndDebugRoomPresentation();
                    }
                }
                else
                {
                    if (IsPlayerMenuOpen)
                    {
                        ClosePlayerMenu();
                    }
                    pendingPressedKeys = 0;
                    sharedInput.SuppressHeldUiInput();
                    OpenDebugRoom();
                }
                return;
            }
            if (debugMenu)
            {
                UpdateDebugMenu(keys, pad);
                return;
            }
            if (error is not null)
            {
                UpdateErrorPresentation();
                return;
            }
            if (Session is null)
            {
                UpdateTitleAudio();
                if (!UpdateTitleConfig(keys, pad))
                {
                    UpdateTitle(previousPointer, previousAcceptsInput && acceptsInput);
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
                PixelBounds target = ViewportLayout.FieldRenderTarget(device.Viewport.Width, device.Viewport.Height, RenderLimit);
                using IDisposable visibleArea = BattleSceneVisibleArea.Begin(CrossoverNativeSpriteRenderer.VisibleArea(target.Width, target.Height), CrossoverNativeSpriteRenderer.VisibleArea(target.Width, target.Height, nativeDrawArea: true));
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
                if (Session.World is null && UpdateNamingMenu(pad.IsConnected))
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
        ReleaseDepartedPresentation(Session?.World);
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
        if (opening is not null && error is null)
        {
            RunGuarded(() => DrawOpeningCredits(batch, bounds));
            return;
        }
        if (IsEndingPresentationActive)
        {
            RunGuarded(() => DrawEndingPresentation(batch, bounds));
            return;
        }
        Rectangle windowBounds = bounds;
        if (IsTitle && !DrawReplacementTitle(batch, windowBounds))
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
                DrawSharedDebugMenu(windowBounds);
            }
            if (!battleEntrySource && !debugMenu && error is null && dialogueCanvas is not null)
            {
                string? notice = userPaused ? DebugText("game.paused", "Paused") : noticeWindow.Text;
                if (notice is not null)
                {
                    noticeWindow.Draw(dialogueCanvas, Ff7MenuTheme(), windowBounds.Width, windowBounds.Height, notice);
                }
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

    private void ReplaceCrossoverAppearance(CombinedSessionSave saved)
    {
        CrossoverAppearance? nextAppearance = appearanceOptions is null ? null : CrossoverAppearance.Create(saved, appearanceOptions);
        ReleaseNativeMenuPortraits();
        crossoverAppearance?.Dispose();
        crossoverAppearance = nextAppearance;
        if (battleRenderer is not null)
        {
            battleRenderer.AppearanceProvider = nextAppearance;
        }
    }

    private void Attach(Ff7Session? session, CombinedSessionSave saved, CrossoverSuspendedGuestState guestState, BattleAtbMode? retainedMode, OriginGameplayProfile? profile, bool restoring = false)
    {
        ReplaceCrossoverAppearance(saved);
        highwayOwner = null;
        ReleaseHighwayVisuals();
        chocoboOwner = null;
        ReleaseChocoboVisuals();
        ReleaseSnowboardPresentation();
        ReleaseCondorPresentation();
        ResetAutoPlay();
        DisposeNamingPresentation();
        DisposeReplacementArtwork();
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
        ReleaseOpeningCredits();
        ResetEndingPresentation();
        preparedMovieSource = null;
        preparedMovieIdentity = null;
        Session = session;
        if (session is not null)
        {
            session.ReadBattleVisitors = ReadBattleVisitors;
        }
        guestStatProjection = session is null ? null : new(session, () => guestBalance ?? throw new InvalidDataException("FFVIII guests require FFVII bracelet rules."), () => envelope.GuestBattleSettlements);
        ResetBattleEntry();
        battleEntryObserved = session?.Battle is not null;
        envelope = saved;
        suspendedGuests = guestState;
        BindFieldCostumes();
        dialogueCanvas?.InvalidateCrossoverCardImages();
        retainedBattleAtbMode = retainedMode;
        ReplaceOriginGameplayProfile(profile);
        autoSave.Reset(restoring && session is not null ? ReadAutoSaveLocation(session) : null);
        nativeOnlyBattle = session?.Battle is { GuestVitalsBindings.Count: 0 } nativeBattle ? nativeBattle : null;
        ResetFieldRenderer();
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
            InitializeTitleLanguages();
            titleSelection = 1;
        }
        ResetWorldPresentation();
        ResetInterpolationPresentation();
        commonDialoguePages.Clear();
        reportCheckpoint = null;
        error = null;
        noticeWindow.Clear();
        debugRoom?.Close();
        debugRoom = null;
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
        PixelBounds fit = ViewportLayout.Fit(surface.Width, surface.Height, window.Width, window.Height);
        Rectangle bounds = new(window.X + fit.X, window.Y + fit.Y, fit.Width, fit.Height);
        if (FieldSideBarBlur.PrepareForField(ref ff7FieldSideBarBlur, batch, surface, content, bounds, linearSampling: false) is not { } bars)
        {
            return null;
        }
        var (left, right) = bars;
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);
        try
        {
            ff7FieldSideBarBlur!.Draw(batch, left, right);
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
        IReadOnlyList<Ff7FieldModelResources> currentModels = session.Models;
        if (renderer is null || renderedGeneration != session.FieldGeneration || !ReferenceEquals(renderedModels, currentModels))
        {
            customLightingEffects.Clear();
            renderer = new Ff7FieldRenderer(session.Field, currentModels.Select((model, index) => (model, index)).ToDictionary(pair => pair.index, pair => pair.model), new(session.FieldNearPlane, projection.FarPlane), FieldAppearance);
            renderedModels = currentModels;
            renderedGeneration = session.FieldGeneration;
        }
        Ff7FieldProcess state = session.Host.Process;
        PcFieldCamera? camera = CurrentMovieCamera();
        PcFieldCamera effectCamera = camera ?? session.Field.Cameras[0];
        var (sampledActors, cameraMotion, cameraShake, presentation, springFraction) = SampleFieldPresentation(session, state, camera);
        Vector2N cameraOffset = cameraMotion.Sample;
        PcFieldCamera? eligibilityCamera = state.Movie is { Playing: true } ? BlinkCamera() : effectCamera;
        Ff7ActorVisual[] actors = sampledActors.Where(actor => IsDrawableActor(actor, eligibilityCamera, cameraOffset, state.CameraFollowPlayer == false)).Select(actor => CreateFieldActorVisual(actor, state, springFraction) with
        {
            ModelEffects = presentation.WaterEffects.TryGetValue(actor.Slot, out Ff7ModelRenderOverrides? waterEffect) ? waterEffect : ModelEffects(actor, effectCamera)
        }).ToArray();
        Ff7FieldRenderFrame frame = new(0, cameraOffset, actors, state.BackgroundStates, state.Movie is { Playing: true }, camera, state.MovieBackgroundEnabled, state.PaletteRows, state.PaletteVersion)
        {
            CameraMotion = cameraMotion,
            Layer2Depth = state.BackgroundLayer2Depth,
            Layer3Depth = state.BackgroundLayer3Depth,
            Layer2ScrollX16 = state.BackgroundLayer2Scroll?.OffsetX16 ?? 0,
            Layer2ScrollY16 = state.BackgroundLayer2Scroll?.OffsetY16 ?? 0,
            Layer3ScrollX16 = state.BackgroundLayer3Scroll?.OffsetX16 ?? 0,
            Layer3ScrollY16 = state.BackgroundLayer3Scroll?.OffsetY16 ?? 0,
            BackgroundCameraShakePixels = cameraShake,
            WaterSplashes = presentation.WaterSplashes,
            FieldHidden = IsFieldHiddenForPresentation(state),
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
            Expression = actor.Expression,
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

    internal sealed record TitleCommand(string TextId, string DefaultLabel, Action<Ff7Scene> Confirm)
    {
        internal string Label(Ff7Scene scene) => scene.DebugText(TextId, DefaultLabel);
    }

    private static readonly TitleCommand[] standardTitleCommands =
    [
        new("title.new-game", "New Game", scene => scene.StartNewGame()),
        new("title.continue", "Continue", scene => scene.ContinueRequested?.Invoke()),
        new("title.config", "Config", scene => scene.OpenTitleConfig("config")),
        new("title.language", "Language", scene => scene.OpenTitleConfig("language"))
    ];
    private static readonly TitleCommand crossWorldCommand = new("crossworld.menu", "Cross-world", scene => scene.WorldSwitchRequested?.Invoke(new CombinedSessionSave { ActiveGame = SessionGame.Ff7 }));
    private static readonly TitleCommand returnCommand = new("ff7.title.return-ff8", "Return to FFVIII", scene => scene.ResumeMixedOrigin());
    private static readonly TitleCommand[] crossWorldTitleCommands = [.. standardTitleCommands, crossWorldCommand];
    private static readonly TitleCommand[] resumeTitleCommands = [.. standardTitleCommands, returnCommand];
    private static readonly TitleCommand[] mixedTitleCommands = [.. crossWorldTitleCommands, returnCommand];

    internal static ReadOnlySpan<TitleCommand> TitleCommands(bool canSwitchWorld, bool canResume) => (canSwitchWorld, canResume) switch
    {
        (true, true) => mixedTitleCommands,
        (true, false) => crossWorldTitleCommands,
        (false, true) => resumeTitleCommands,
        _ => standardTitleCommands
    };

    private ReadOnlySpan<TitleCommand> CurrentTitleCommands => TitleCommands(WorldSwitchRequested is not null, CanResumeMixedOrigin);

    private UiRect titleMenuBounds;

    private void UpdateTitle(MouseState previous, bool pointerActive)
    {
        ReadOnlySpan<TitleCommand> choices = CurrentTitleCommands;
        int count = choices.Length;
        titleSelection = Math.Min(titleSelection, count - 1);
        bool clicked = pointerActive && previous.LeftButton == ButtonState.Released && pointerState.LeftButton == ButtonState.Pressed;
        bool moved = pointerActive && (previous.X != pointerState.X || previous.Y != pointerState.Y);
        bool overMenu = titleMenuBounds.Contains(pointerState.X, pointerState.Y);
        if (overMenu && (clicked || moved))
        {
            titleSelection = Math.Clamp((int)((pointerState.Y - titleMenuBounds.Y) * count / titleMenuBounds.Height), 0, count - 1);
        }
        else if (semanticInput.MenuVertical != 0)
        {
            titleSelection = (titleSelection + Math.Sign(semanticInput.MenuVertical) + count) % count;
        }
        if (semanticInput.Confirm || clicked && overMenu)
        {
            choices[titleSelection].Confirm(this);
        }
    }

    private void DrawTitle(SpriteBatch batch, Rectangle windowBounds)
    {
        SystemTextRenderer text = dialogueText ?? throw new InvalidOperationException("FFVII title requires shared text presentation.");
        ReadOnlySpan<TitleCommand> choices = CurrentTitleCommands;
        const string family = "Times New Roman";
        // The FFVII wordmark underline ends at y = 568 in the artwork's 900-unit design height.
        float blackAreaTop = windowBounds.Y + windowBounds.Height * (568f / 900f);
        float rowHeight = Math.Min(windowBounds.Height * 0.058f, (windowBounds.Bottom - blackAreaTop) / (choices.Length + 0.5f));
        float size = Math.Min(rowHeight * 0.76f, windowBounds.Width * 0.06f);
        float width = 0;
        foreach (TitleCommand choice in choices)
        {
            width = Math.Max(width, text.MeasureWrapped(choice.Label(this), size, float.PositiveInfinity, family).X);
        }
        float scale = Math.Min(1, windowBounds.Width / Math.Max(1, width + 4 * size));
        width *= scale;
        size *= scale;
        float left = windowBounds.Center.X - width / 2;
        float top = (blackAreaTop + windowBounds.Bottom - rowHeight * choices.Length) / 2;
        float pointerHeight = size * 0.85f;
        float pointerWidth = pointerHeight * 1.8f;
        titleMenuBounds = new UiRect(left - pointerWidth, top, width + pointerWidth, rowHeight * choices.Length);
        for (int index = 0; index < choices.Length; index++)
        {
            string label = choices[index].Label(this);
            float center = top + rowHeight * (index + 0.5f);
            float height = text.MeasureWrapped(label, size, float.PositiveInfinity, family).Y;
            text.DrawLine(batch, label, size, new Vector2(left, center - height / 2), Color.White, family);
            if (index == titleSelection)
            {
                dialogueCanvas?.MenuPointer(new UiRect(left - pointerWidth, center - pointerHeight / 2, pointerHeight * 1.5f, pointerHeight));
            }
        }
    }

    private void DrawPlain(SpriteBatch batch, string value, int x, int y, Rectangle bounds, int color = 7)
    {
        Vector2 scale = new(bounds.Width / 320f, bounds.Height / 240f);
        if ((!UseNativeDialogue || !Ff7FontRenderer.SupportsPlain(value, font.Japanese)) && dialogueText is not null && dialoguePreferences is not null)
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
        if (dialogueCanvas is not null && dialoguePreferences is not null && (!UseNativeDialogue || PresentationPreferences.MenuPresentation == MenuPresentation.Classic))
        {
            Ff7MenuTheme().Panel(dialogueCanvas, area);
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
        ReleaseCondorPresentation();
        ResetAutoPlay();
        ResetMixedCombat();
        DisposeGuestCapabilityPreparation();
        StopMovie();
        ReleaseOpeningCredits();
        ResetEndingPresentation();
        DisposeNamingPresentation();
        DisposeReplacementArtwork();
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
        guestCardArtwork?.Dispose();
        mappedAppearanceAssets?.Dispose();
        crossoverAppearance?.Dispose();
        ff7ModLibrary?.Dispose();
        enemyIntegrationMods?.Dispose();
        DisposeDialoguePresentation();
        errorReporter?.Dispose();
        reportClipboard.Dispose();
        DisposeBattleArchives();
        arenaSurfaceCapture?.Dispose();
        battleCopyRenderer?.Dispose();
        ReleaseHighwayVisuals();
        if (ownsAudioOutput)
        {
            audioOutput.Dispose();
        }
        triangles.Dispose();
        ff7FieldSideBarBlur?.Dispose();
        movieOverlayRasterizer?.Dispose();
        enemyScanRenderer?.Dispose();
        replacementTitle?.Dispose();
        titleBackground?.Dispose();
        titleArtwork?.Dispose();
        numberWindowAtlas?.Dispose();
        pixel.Dispose();
        font.Dispose();
    }

    private void DisposeBattleArchives()
    {
        battleRenderer = null;
        battleModelResources = null;
        battleArenaResources = null;
        battleArchive?.Dispose();
        battleArchive = null;
        battleMagicArchive?.Dispose();
        battleMagicArchive = null;
    }
}
