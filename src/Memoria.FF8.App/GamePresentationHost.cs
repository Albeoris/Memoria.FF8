using System.Diagnostics;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal abstract class GamePresentationHost : Game
{
    private GraphicsDeviceManager graphics = null!;
    private Func<UiPreferences> readPreferences = null!;
    private GraphicsHostReadiness? readiness;
    private readonly ApplicationWindowIcon applicationWindowIcon = new();
    private WindowTransferState? incomingWindow;
    private bool maximizeOnStartup;
    private bool paceFrames;
    private bool paceBeforePresent;
    private bool offscreen;
    private int appliedMsaaSamples;
    private int? appliedSoftwareFrameLimit;
#if MEMORIA_NATIVE
    private NativeWindowBackBufferSynchronizer? nativeBackBuffer;
    private nint nativeInputWindow;
#endif
    private WindowsDisplayRefreshRate? displayRefreshRate;

    protected WindowModeController? windowMode;
    protected readonly PresentationPacer presentationPacer = new();
    protected readonly PcmAudioOutput audioOutput = new();
    protected int? appliedFrameLimit;
    protected virtual string WindowIconResource => ApplicationWindowIcon.SilverCrest;
    protected (string Device, int VendorId, int DeviceId) RenderAdapter => readiness?.RenderAdapter ?? (GraphicsDevice.Adapter.Description, GraphicsDevice.Adapter.VendorId, GraphicsDevice.Adapter.DeviceId);

    protected void ConfigurePresentation(UiPreferences preferences, LaunchOptions? options, Func<UiPreferences> currentPreferences, string title, bool maximize, WindowTransferState? transfer = null, bool pace = true, bool offscreen = false)
    {
        readPreferences = currentPreferences;
        maximizeOnStartup = maximize;
        incomingWindow = transfer;
        paceFrames = pace;
        this.offscreen = offscreen;
        appliedMsaaSamples = preferences.Graphics.MsaaSamples;
        graphics = GraphicsDeviceSettings.Create(this, preferences, options, currentPreferences);
        Window.Title = title;
        Window.AllowUserResizing = true;
        Window.AllowAltF4 = options?.AcceptsPhysicalInput == false;
        IsMouseVisible = true;
        IsFixedTimeStep = false;
        TargetElapsedTime = TimeSpan.FromSeconds(1d / 60);
        MaxElapsedTime = PresentationTiming.MaximumElapsed;
        InactiveSleepTime = TimeSpan.Zero;
        if (transfer is not null || offscreen)
        {
            windowMode = WindowModeController.PrepareTransferChild(Window, graphics);
        }
    }

    protected override void Initialize()
    {
        base.Initialize();
        if (offscreen)
        {
            return;
        }
#if MEMORIA_NATIVE
        nativeInputWindow = OperatingSystem.IsWindows() ? NativeWindowsGameWindow.ResolveHandle(Window.Title) : 0;
        if (windowMode?.SupportsHiddenPresentation != false)
        {
            nativeBackBuffer = new NativeWindowBackBufferSynchronizer(Window, graphics, nativeInputWindow);
        }
#endif
        if (incomingWindow is { } transfer)
        {
            windowMode!.RestoreTransfer(transfer);
            SynchronizeWindowBackBuffer();
            return;
        }

        IGameWindowPlatform platform = WindowModeController.CreatePlatform(Window, graphics);
        if (maximizeOnStartup)
        {
            platform.Maximize();
        }
        windowMode = new WindowModeController(platform);
        ApplyWindowMode(readPreferences().BorderlessWindow);
    }

    protected sealed override void LoadContent()
    {
        RefreshWindowIcon();
        readiness = GraphicsHostReadiness.Initialize(() => new GraphicsHostReadiness(GraphicsDevice));
        LoadGameContent();
    }

    protected void RefreshWindowIcon()
    {
        applicationWindowIcon.Apply(Window, WindowIconResource);
    }

    protected abstract void LoadGameContent();

    protected void RevealTransferWindow()
    {
        windowMode!.RevealTransferChild();
#if MEMORIA_NATIVE
        nativeBackBuffer ??= new NativeWindowBackBufferSynchronizer(Window, graphics, nativeInputWindow);
#endif
        SynchronizeWindowBackBuffer();
    }

    protected bool HasWindowInputFocus()
    {
        if (!OperatingSystem.IsWindows())
        {
            return IsActive;
        }
#if MEMORIA_NATIVE
        return NativeWindowsGameWindow.HasForeground(nativeInputWindow);
#else
        return NativeWindowsGameWindow.HasForeground(Window.Handle);
#endif
    }

    protected void ApplyWindowMode(bool borderless)
    {
        if (offscreen)
        {
            return;
        }
        windowMode?.Apply(borderless);
        SynchronizeWindowBackBuffer();
    }

    private void SynchronizeWindowBackBuffer()
    {
#if MEMORIA_NATIVE
        nativeBackBuffer?.Synchronize();
#endif
    }

    protected void ApplyPresentationSettings(UiPreferences preferences, int frameLimit, Action invalidateSceneTargets)
    {
        if (offscreen)
        {
            preferences = preferences with { VSync = false };
            frameLimit = frameLimit == 0 ? 60 : Math.Min(frameLimit, 60);
        }
        ApplyWindowMode(preferences.BorderlessWindow);
        if (appliedFrameLimit != frameLimit)
        {
            // Simulations own their callback clocks. The host always uses a variable display step.
            if (frameLimit != 0)
            {
                TargetElapsedTime = TimeSpan.FromSeconds(1d / frameLimit);
            }
            appliedFrameLimit = frameLimit;
            presentationPacer.Reset();
        }
        bool samplesChanged = appliedMsaaSamples != preferences.Graphics.MsaaSamples;
        if (GraphicsDeviceSettings.Apply(graphics, preferences, ref appliedMsaaSamples))
        {
            if (OperatingSystem.IsWindows())
            {
                displayRefreshRate?.Invalidate();
            }
            if (samplesChanged)
            {
                invalidateSceneTargets();
            }
        }
        int softwareFrameLimit = frameLimit;
        if (OperatingSystem.IsWindows() && preferences.VSync && GraphicsDevice.PresentationParameters.PresentationInterval == PresentInterval.One)
        {
#if MEMORIA_NATIVE
            // MonoGame Native's Window.Handle is an SDL_Window pointer. Use the resolved Win32 window.
            nint handle = nativeInputWindow;
#else
            nint handle = Window.Handle;
#endif
            if (handle != 0)
            {
                displayRefreshRate ??= new WindowsDisplayRefreshRate(handle);
                softwareFrameLimit = PresentationPacingPolicy.SoftwareFrameLimit(frameLimit, true, displayRefreshRate.RefreshRate);
            }
        }
        appliedSoftwareFrameLimit = softwareFrameLimit;
        presentationPacer.RequestFrameLimit(softwareFrameLimit);
    }

    protected void BeginPresentationUpdate()
    {
        if (paceFrames)
        {
            presentationPacer.BeginUpdate(appliedSoftwareFrameLimit ?? appliedFrameLimit ?? 60, Stopwatch.GetTimestamp());
        }
    }

    protected virtual bool CanPresentFrame => true;

    protected sealed override bool BeginDraw()
    {
        if (!CanPresentFrame || !base.BeginDraw())
        {
            return false;
        }
        paceBeforePresent = paceFrames && PresentationPacingPolicy.WaitAfterDrawing(appliedSoftwareFrameLimit, presentationPacer.RequestedFrameLimit, GraphicsDevice.PresentationParameters.PresentationInterval == PresentInterval.Immediate, offscreen);
        if (paceFrames && !paceBeforePresent)
        {
            presentationPacer.WaitForPresentation(Stopwatch.GetTimestamp());
        }
        return true;
    }

    protected virtual bool ObservePresentTiming => false;

    protected sealed override void EndDraw()
    {
        if (paceBeforePresent)
        {
            presentationPacer.WaitForPresentation(Stopwatch.GetTimestamp());
        }
        bool observeTiming = ObservePresentTiming;
        long presentBegin = observeTiming ? Stopwatch.GetTimestamp() : 0;
        try
        {
            if (!offscreen)
            {
                base.EndDraw();
            }
        }
        catch (Exception failure) when (readiness is { FirstFramePresented: false } && !GraphicsHostReadiness.IsInitializationFailure(failure))
        {
            throw new GraphicsInitializationException($"The {GraphicsHostReadiness.Backend} graphics host could not present its first frame: {failure.Message}", failure);
        }
        long presentEnd = observeTiming ? Stopwatch.GetTimestamp() : 0;
        presentationPacer.CompletePresentedFrame();
        readiness?.Presented(Window);
        OnFramePresented(presentBegin, presentEnd);
    }

    protected virtual void OnFramePresented(long presentBegin, long presentEnd)
    {
    }

    protected Rectangle BackBufferBounds => new(0, 0, GraphicsDevice.PresentationParameters.BackBufferWidth, GraphicsDevice.PresentationParameters.BackBufferHeight);

    protected void WriteBackBufferPng(string path)
    {
        Rectangle bounds = BackBufferBounds;
        Color[] colors = new Color[checked(bounds.Width * bounds.Height)];
        GraphicsDevice.GetBackBufferData(colors);
        using Texture2D capture = new(GraphicsDevice, bounds.Width, bounds.Height);
        capture.SetData(colors);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using Stream output = File.Create(path);
        capture.SaveAsPng(output, bounds.Width, bounds.Height);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
#if MEMORIA_NATIVE
            nativeBackBuffer?.Dispose();
#endif
            if (OperatingSystem.IsWindows())
            {
                displayRefreshRate?.Dispose();
            }
            applicationWindowIcon.Dispose();
            presentationPacer.Dispose();
        }
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            if (disposing)
            {
                audioOutput.Dispose();
            }
        }
    }
}
