using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private static readonly Color ChocoboJourneyLcdPaper = Color.White;
    private static readonly Color ChocoboJourneyLcdInk = Color.Black;
    private readonly ChocoboJourneyLcd chocoboJourneyLcd = new();
    private readonly Color[] chocoboJourneyPixels = new Color[32 * 32];
    private Texture2D? chocoboJourneyTexture;
    private Texture2D? chocoboJourneyMapTexture;
    private ChocoboWorldPresentationAssets? chocoboJourneyResources;
    private ChocoboJourneyNativeDisplay? chocoboNativeDisplay;

    private void LoadChocoboJourneyResources()
    {
        try
        {
            using GameAssets assets = new(options.GameDirectory, resources: resourceHost?.Resources);
            chocoboJourneyResources = assets.ReadChocoboWorldPresentationAssets();
            chocoboNativeDisplay = chocoboJourneyResources?.DisplayData is null ? null : new(chocoboJourneyResources);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
        }
    }

    private bool DrawChocoboJourney(GameTime gameTime)
    {
        if (!chocoboJourneyActive || session.ChocoboWorldPlay is not { } play)
        {
            return false;
        }
        InvalidateTexturePresentation();
        Rectangle bounds = GraphicsDevice.Viewport.Bounds;
        BeginMeasuredFrame();
        GraphicsDevice.Clear(ChocoboJourneyLcdPaper);
        uiCanvas?.BeginFrame(gameTime.TotalGameTime);
        text.BeginFrame();
        bool menuOpen = IsChocoboJourneyMenu;
        ChocoboJourneyLayout layout = ChocoboJourneyLayout.Measure(bounds, showRouteMap: play.Phase != ChocoboWorldPhase.Status);
        if (!menuOpen && layout.Display.Width > 0)
        {
            ReadOnlySpan<uint> scene = chocoboNativeDisplay is { } native ? native.Compose(play) : chocoboJourneyLcd.Compose(play, chocoboJourneyResources);
            UploadChocoboJourneyLcd(ref chocoboJourneyTexture, scene);
            if (!layout.RouteMap.IsEmpty)
            {
                ReadOnlySpan<uint> map = chocoboNativeDisplay is { } mapDisplay ? mapDisplay.ComposeRouteMap(play) : chocoboJourneyLcd.ComposeRouteMap(play);
                UploadChocoboJourneyLcd(ref chocoboJourneyMapTexture, map);
            }

            batch.Begin(samplerState: SamplerState.PointClamp);
            batch.Draw(chocoboJourneyTexture!, layout.Display, Color.White);
            if (!layout.RouteMap.IsEmpty)
            {
                batch.Draw(chocoboJourneyMapTexture!, layout.RouteMap, Color.White);
            }
            batch.End();
        }

        batch.Begin(samplerState: SamplerState.LinearClamp);
        if (menuOpen)
        {
            DrawGameUi(bounds);
        }
        else if (chocoboJourneyOverlay != ChocoboJourneyOverlay.None)
        {
            DrawChocoboJourneyOverlay(bounds, layout);
        }
        DrawGameConfirmation(bounds);
        DrawWindowCloseConfirmation(bounds);
        batch.End();
        CapturePresentedFrame(gameTime);
        base.Draw(gameTime);
        metrics.Draw();
        return true;
    }

    private void UploadChocoboJourneyLcd(ref Texture2D? texture, ReadOnlySpan<uint> rows)
    {
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                chocoboJourneyPixels[y * 32 + x] = (rows[y] & (1u << x)) == 0 ? ChocoboJourneyLcdPaper : ChocoboJourneyLcdInk;
            }
        }
        texture ??= new Texture2D(GraphicsDevice, 32, 32);
        texture.SetData(chocoboJourneyPixels);
    }

    private string ChocoboJourneyOnOff(bool enabled)
    {
        return enabled ? LocalizeAuthored("chocobo.journey.on", "On") : LocalizeAuthored("chocobo.journey.off", "Off");
    }

    private void DrawChocoboJourneyOverlay(Rectangle bounds, ChocoboJourneyLayout layout)
    {
        if (uiCanvas is not { } canvas || layout.Unit == 0)
        {
            return;
        }
        batch.Draw(pixel, bounds, Color.Black * 0.68f);
        canvas.UseNativeFonts = NativeGameFonts;
        UiTheme theme = gameMenus?.CreateTheme() ?? uiTheme;
        int unit = layout.Unit;
        float fontSize = Math.Min(theme.FontSize, unit * 0.72f);
        bool debug = chocoboJourneyOverlay == ChocoboJourneyOverlay.Debug;
        string title = debug ? LocalizeAuthored("debug.room.title", "Debug Room") : LocalizeAuthored("chocobo.journey.paused", "Journey paused");
        Rectangle panel = layout.Overlay;
        theme.Panel(canvas, new(panel.X, panel.Y, panel.Width, panel.Height), title, fontSize);
        string resume = LocalizeAuthored("chocobo.journey.continue", "Continue");
        string[] labels = debug
            ? [FormatAuthored("chocobo.journey.auto", "Auto-battle · {0}", ChocoboJourneyOnOff(session.State.ChocoboWorldAutoBattle)), LocalizeAuthored("chocobo.journey.cheat.label", "Cheat · Claim exclusive items…"), resume]
            : [resume, LocalizeAuthored("chocobo.journey.home", "Bring Boko home"), LocalizeAuthored("chocobo.journey.exit", "Return to FFVIII")];
        for (int index = 0; index < labels.Length; index++)
        {
            Rectangle row = layout.OverlayRow(index);
            if (chocoboJourneySelection == index)
            {
                theme.Selection(canvas, new(row.X, row.Y, row.Width, row.Height));
                theme.Pointer(canvas, row.X + unit * 0.25f, row.Y + unit * 0.25f, unit * 0.5f);
            }
            UiRect label = new(row.X + unit + 4, row.Y, Math.Max(0, row.Width - unit - 8), row.Height);
            canvas.Text(labels[index], fontSize, label, theme.Foreground, theme.FontFamily, UiAlignment.Center, UiTextFlow.SingleLine);
        }
    }
}
