using System.Buffers.Binary;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly ChocoboJourneyLcd chocoboJourneyLcd = new();
    private readonly Color[] chocoboJourneyPixels = new Color[32 * 32];
    private Texture2D? chocoboJourneyTexture;
    private Texture2D? chocoboJourneyMapTexture;
    private ChocoboWorldPresentationAssets? chocoboJourneyResources;
    private ChocoboJourneyNativeDisplay? chocoboNativeDisplay;

    private ChocoboWorldPresentationAssets? ReadChocoboJourneyResources()
    {
        GameResourceHost host = ActiveResourceHost;
        bool remastered = host.Resources.Source.Edition == GameDataEdition.Remastered;
        ChocoboWorldPresentationAssets? selected;
        try
        {
            using GameAssets assets = new(options.GameDirectory, resources: host.Resources);
            selected = assets.ReadChocoboWorldPresentationAssets();
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            if (remastered)
            {
                if (GameAssets.ChocoboWorldRequirementText(options.GameDirectory) is { } requirement)
                {
                    throw requirement.InvalidOperation();
                }
                throw;
            }
            Console.Error.WriteLine(exception.Message);
            selected = null;
        }
        if (remastered && (selected?.DisplayData is null || ChocoboInstrumentBank(selected) is null))
        {
            throw ChocoboText.Create("chocobo.journey.required-files").InvalidOperation();
        }
        if (selected?.DisplayData is null)
        {
            Console.WriteLine("Chocobo World: using Memoria's LCD graphics. To use the Classic graphics, select a supported Chocobo_EN.exe with MEMORIA_FF8_CHOCOBO_WORLD_EXE.");
        }
        return selected;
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
        ChocoboPaletteSettings palette = ChocoboJourneyPalette;
        GraphicsDevice.Clear(ChocoboJourneyColorizer.Background(palette));
        uiCanvas?.BeginFrame(gameTime.TotalGameTime);
        text.BeginFrame();
        bool menuOpen = IsChocoboJourneyMenu;
        ChocoboJourneyLayout layout = ChocoboJourneyLayout.Measure(GetChocoboJourneyDisplayBounds(bounds), showRouteMap: play.Phase != ChocoboWorldPhase.Status);
        if (!menuOpen && layout.Display.Width > 0)
        {
            ReadOnlySpan<uint> scene = chocoboNativeDisplay is { } native ? native.Compose(play) : chocoboJourneyLcd.Compose(play, chocoboJourneyResources, showColorActors: palette.Custom);
            ReadOnlySpan<ChocoboPixelRole> roles = chocoboNativeDisplay is null ? chocoboJourneyLcd.PixelRoles : chocoboNativeDisplay.PixelRoles;
            ReadOnlySpan<uint> sun = chocoboNativeDisplay is null ? chocoboJourneyLcd.SunRows : chocoboNativeDisplay.SunRows;
            uint tick = BinaryPrimitives.ReadUInt32LittleEndian(play.World.AsSpan(8, 4));
            ChocoboJourneyColorizer.RenderScene(scene, roles, sun, palette, tick, chocoboJourneyPixels);
            UploadChocoboJourneyLcd(ref chocoboJourneyTexture);
            if (!layout.RouteMap.IsEmpty)
            {
                ReadOnlySpan<uint> map = chocoboNativeDisplay is { } mapDisplay ? mapDisplay.ComposeRouteMap(play) : chocoboJourneyLcd.ComposeRouteMap(play);
                ChocoboJourneyColorizer.RenderPanel(map, palette, chocoboJourneyPixels);
                UploadChocoboJourneyLcd(ref chocoboJourneyMapTexture);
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
        else if (IsChocoboJourneyPaletteOverlay)
        {
            DrawChocoboJourneyPalette(bounds);
        }
        else if (chocoboJourneyOverlay == ChocoboJourneyOverlay.Audio)
        {
            DrawChocoboJourneyAudioMenu(bounds);
        }
        else if (chocoboJourneyOverlay != ChocoboJourneyOverlay.None)
        {
            DrawChocoboJourneyOverlay(bounds, layout);
        }
        DrawFps(bounds);
        DrawGameConfirmation(bounds);
        DrawWindowCloseConfirmation(bounds);
        batch.End();
        CapturePresentedFrame(gameTime);
        base.Draw(gameTime);
        metrics.Draw();
        return true;
    }

    private void UploadChocoboJourneyLcd(ref Texture2D? texture)
    {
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
            ? [FormatAuthored("chocobo.journey.auto", "Auto-battle · {0}", ChocoboJourneyOnOff(session.State.ChocoboWorldAutoBattle)), LocalizeAuthored("chocobo.journey.cheat.label", "Cheat · Claim exclusive items…"), ChocoboPaletteText("title", "Palette"), ChocoboAudioText("title", "Audio"), resume]
            : [resume, LocalizeAuthored("chocobo.journey.home", "Bring Boko home"), LocalizeAuthored("chocobo.journey.exit", "Return to FFVIII")];
        for (int index = 0; index < labels.Length; index++)
        {
            Rectangle row = layout.OverlayRow(index, labels.Length);
            if (chocoboJourneySelection == index)
            {
                theme.Selection(canvas, new(row.X, row.Y, row.Width, row.Height));
                theme.Pointer(canvas, row.X + row.Height * 0.25f, row.Y + row.Height * 0.25f, row.Height * 0.5f);
            }
            UiRect label = new(row.X + unit + 4, row.Y, Math.Max(0, row.Width - unit - 8), row.Height);
            canvas.Text(labels[index], Math.Min(fontSize, row.Height * 0.8f), label, theme.Foreground, theme.FontFamily, UiAlignment.Center, UiTextFlow.SingleLine);
        }
    }
}
