using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private readonly MenuTheme menuTheme = new();
    private MonoGameUiCanvas? menuCanvas;

    private MonoGameUiCanvas MenuCanvas
    {
        get
        {
            if (menuCanvas == null)
            {
                menuCanvas = new MonoGameUiCanvas(device, batch, UiPixel, text, resources.RootDirectory)
                {
                    HostMenuPointer = new UiImageSource(UiImageKind.HostArtwork, 1)
                };
                menuCanvas.RegisterHostImage(1, general.CopySprite("cursor_hand_choice"));
            }
            return menuCanvas;
        }
    }

    internal void DrawDebugRoom(MenuController menu, Rectangle bounds, TimeSpan time)
    {
        text.BeginFrame();
        MenuCanvas.BeginFrame(time);
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);
        try
        {
            menu.DrawDebugRoom(MenuCanvas, menuTheme.Resolve(preferences), preferences.MenuPresentation, bounds.Width, bounds.Height);
        }
        finally
        {
            batch.End();
        }
    }
}
