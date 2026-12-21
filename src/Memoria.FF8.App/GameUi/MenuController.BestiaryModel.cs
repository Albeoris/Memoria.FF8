using System.Diagnostics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private const int BestiaryModelImageSlot = 92;
    // The software preview is redrawn at most this often and never wider than this, so it stays cheap at any resolution.
    private const float BestiaryModelFramesPerSecond = 30;
    private const int BestiaryModelMaximumWidth = 480;
    private const float BestiaryModelTurnSpeed = 0.35f;
    private const float BestiaryModelTurnStep = MathF.PI / 8;
    private const int BestiaryModelCacheSize = 6;

    private readonly Dictionary<int, BestiaryModelView> bestiaryModels = [];
    private int bestiaryModelShown = -1;
    private Task<EditableModel>? bestiaryModelPreparation;
    private CancellationTokenSource? bestiaryModelCancellation;
    private string? bestiaryModelError;
    private long bestiaryModelClock;
    private float bestiaryModelTurn;
    private long bestiaryTurnClock = Stopwatch.GetTimestamp();
    private bool bestiaryTurnPaused;
    private PixelImage? bestiaryModelImage;
    private long bestiaryModelRevision;
    private (int Model, int Tick, float Turn, int Width, int Height) bestiaryModelDrawn = (-1, -1, 0, 0, 0);

    /// <summary>Loads an enemy's battle model, with its animations and textures, away from the game thread.</summary>
    internal Func<int, CancellationToken, Task<EditableModel>>? PrepareBestiaryModel { get; set; }

    private sealed record BestiaryModelView(EditableModel Model, ModelPreviewBounds Framing);

    /// <summary>
    /// Draws the scanned enemy's model in its idle animation, slowly turning. Returns false when no model can be shown,
    /// so the caller can fall back to the portrait.
    /// </summary>
    private bool DrawBestiaryModel(IUiCanvas canvas, UiTheme theme, UiRect bounds, int model)
    {
        if (PrepareBestiaryModel is null || bounds.IsEmpty)
        {
            return false;
        }
        if (bestiaryModelShown != model)
        {
            ShowBestiaryModel(model);
        }
        if (bestiaryModelPreparation is { IsCompleted: true } prepared)
        {
            bestiaryModelPreparation = null;
            if (prepared.IsCompletedSuccessfully)
            {
                try
                {
                    BestiaryModelView view = new(prepared.Result, ModelPreviewRenderer.Measure(prepared.Result));
                    if (bestiaryModels.Count >= BestiaryModelCacheSize)
                    {
                        bestiaryModels.Remove(bestiaryModels.Keys.First());
                    }
                    bestiaryModels[model] = view;
                }
                catch (Exception exception) when (exception is InvalidDataException or ArgumentException or IndexOutOfRangeException)
                {
                    bestiaryModelError = exception.Message;
                }
            }
            else if (!prepared.IsCanceled)
            {
                bestiaryModelError = prepared.Exception?.GetBaseException().Message ?? "";
            }
            bestiaryModelClock = Stopwatch.GetTimestamp();
        }
        float seconds = (float)Stopwatch.GetElapsedTime(bestiaryModelClock).TotalSeconds;
        if (bestiaryModels.TryGetValue(model, out BestiaryModelView? shown))
        {
            float scale = Math.Min(1, BestiaryModelMaximumWidth / bounds.Width);
            int width = Math.Max(64, (int)(bounds.Width * scale));
            int height = Math.Max(64, (int)(bounds.Height * scale));
            int tick = (int)(seconds * BestiaryModelFramesPerSecond);
            float turn = BestiaryModelTurn;
            var key = (model, tick, turn, width, height);
            if (bestiaryModelImage is null || bestiaryModelDrawn != key)
            {
                try
                {
                    ModelPreviewCamera camera = new();
                    camera.SetView(0.4f + turn, 0.13f);
                    CatalogPreviewPresentation.PreviewRaster raster = new(preserveTransparentBackground: true);
                    ModelPreviewRenderer.Render(raster, shown.Model, width, height, camera, tick / BestiaryModelFramesPerSecond, framing: shown.Framing);
                    bestiaryModelImage = raster.Image;
                    bestiaryModelDrawn = key;
                    bestiaryModelRevision++;
                }
                catch (Exception exception) when (exception is InvalidDataException or ArgumentException or IndexOutOfRangeException)
                {
                    bestiaryModels.Remove(model);
                    bestiaryModelError = exception.Message;
                    return false;
                }
            }
            canvas.RasterImage(bestiaryModelImage, bounds, BestiaryModelImageSlot, bestiaryModelRevision);
            return true;
        }
        if (bestiaryModelError is not null)
        {
            return false;
        }
        DrawBattleLoadoutPreviewSpinner(canvas, theme.Foreground, bounds, Math.Max(1, bounds.Height / 385), seconds);
        return true;
    }

    private void ShowBestiaryModel(int model)
    {
        CancelBestiaryModel();
        bestiaryModelShown = model;
        bestiaryModelError = null;
        bestiaryModelImage = null;
        bestiaryModelTurn = 0;
        bestiaryTurnClock = bestiaryModelClock = Stopwatch.GetTimestamp();
        if (bestiaryModels.ContainsKey(model) || PrepareBestiaryModel is null)
        {
            return;
        }
        bestiaryModelCancellation = new();
        try
        {
            bestiaryModelPreparation = PrepareBestiaryModel(model, bestiaryModelCancellation.Token);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            bestiaryModelError = exception.Message;
        }
    }

    // The model turns slowly on its own until paused; snapping the angle to the frame tick keeps redraws at the frame rate.
    private float BestiaryModelTurn => bestiaryTurnPaused ? bestiaryModelTurn
        : bestiaryModelTurn + (int)((float)Stopwatch.GetElapsedTime(bestiaryTurnClock).TotalSeconds * BestiaryModelFramesPerSecond) / BestiaryModelFramesPerSecond * BestiaryModelTurnSpeed;

    internal bool BestiaryModelTurning => !bestiaryTurnPaused;

    /// <summary>Turns the model by a step; the automatic turn, if running, carries on from there.</summary>
    private void TurnBestiaryModel(int direction)
    {
        bestiaryModelTurn = MathF.IEEERemainder(BestiaryModelTurn + direction * BestiaryModelTurnStep, MathF.Tau);
        bestiaryTurnClock = Stopwatch.GetTimestamp();
    }

    /// <summary>Stops or restarts the automatic turn, keeping the current angle.</summary>
    private void ToggleBestiaryModelTurning()
    {
        bestiaryModelTurn = MathF.IEEERemainder(BestiaryModelTurn, MathF.Tau);
        bestiaryTurnClock = Stopwatch.GetTimestamp();
        bestiaryTurnPaused = !bestiaryTurnPaused;
    }

    private void CancelBestiaryModel()
    {
        bestiaryModelCancellation?.Cancel();
        bestiaryModelCancellation?.Dispose();
        bestiaryModelCancellation = null;
        if (bestiaryModelPreparation is { } pending)
        {
            _ = pending.ContinueWith(static task => task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        bestiaryModelPreparation = null;
        bestiaryModelShown = -1;
    }

    /// <summary>Frees the loaded models when the Bestiary page closes.</summary>
    private void ReleaseBestiaryModels()
    {
        CancelBestiaryModel();
        bestiaryModels.Clear();
        bestiaryModelImage = null;
    }
}
