using Memoria.FF8.TitleScene;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private TitleSceneRenderer? titleBackground;
    private TitleArtworkRenderer? titleArtwork;
    private float titleTextSize;
    private float crossWorldWidth;

    internal void DrawTitle(Rectangle bounds, double seconds, Ff9GameStart start)
    {
        if (bounds.IsEmpty)
        {
            return;
        }
        titleBackground ??= GraphicsHostReadiness.Initialize(() => new TitleSceneRenderer(device, TitleSceneStyle.FinalFantasyIX));
        titleArtwork ??= GraphicsHostReadiness.Initialize(() => new TitleArtworkRenderer(device, TitleSceneStyle.FinalFantasyIX));
        titleBackground.Draw(bounds, seconds);
        titleArtwork.Draw(bounds, seconds, GraphicsDeviceSettings.SceneMsaaSamples(device));

        const string family = "Georgia";
        string newGame = resources.InterfaceText["TitleNewGame"];
        string resume = resources.InterfaceText["TitleContinue"];
        const string crossWorld = "Cross-world";
        const string pointer = "cursor_hand_choice";
        float size = Math.Min(bounds.Height * 0.043f, bounds.Width * 0.06f);
        if (size != titleTextSize)
        {
            titleTextSize = size;
            crossWorldWidth = SystemTextLayout.MeasureAdvance(crossWorld, size, family);
        }

        Color gold = new(255, 218, 124);
        Color ivory = new(255, 250, 239);
        float center = bounds.Center.X;
        float newGameY = bounds.Y + bounds.Height * 0.745f;
        float continueY = bounds.Y + bounds.Height * 0.81f;
        float crossY = bounds.Y + bounds.Height * 0.875f;
        float selectedY = start.CrossWorldSelected ? crossY : start.ContinueSelected ? continueY : newGameY;
        int labelHeight = Math.Max(1, (int)MathF.Round(size));
        int newGameWidth = general.WidthForHeight(newGame, labelHeight);
        int continueWidth = general.WidthForHeight(resume, labelHeight);
        float selectedWidth = start.CrossWorldSelected ? crossWorldWidth : start.ContinueSelected ? continueWidth : newGameWidth;
        int height = Math.Max(1, (int)MathF.Round(size * 0.68f));
        int width = general.WidthForHeight(pointer, height);
        int left = (int)MathF.Round(center - selectedWidth / 2 - size * 0.42f) - width;
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);
        try
        {
            general.Draw(batch, newGame, new Rectangle(bounds.Center.X - newGameWidth / 2, (int)MathF.Round(newGameY - labelHeight / 2f), newGameWidth, labelHeight), tint: start.ContinueSelected || start.CrossWorldSelected ? ivory : gold);
            general.Draw(batch, resume, new Rectangle(bounds.Center.X - continueWidth / 2, (int)MathF.Round(continueY - labelHeight / 2f), continueWidth, labelHeight), tint: start.ContinueSelected ? gold : ivory);
            text.DrawCentered(batch, crossWorld, size, new Vector2(center, crossY - size * 0.35f), start.CrossWorldSelected ? gold : ivory, family);
            general.Draw(batch, pointer, new Rectangle(left, (int)MathF.Round(selectedY - height / 2f), width, height));
            if (start.Notice is string message)
            {
                text.DrawCentered(batch, message, size * 0.56f, new Vector2(center, bounds.Y + bounds.Height * 0.93f), ivory);
            }
        }
        finally
        {
            batch.End();
        }
    }

    internal void CloseTitle()
    {
        titleArtwork?.Dispose();
        titleArtwork = null;
        titleBackground?.Dispose();
        titleBackground = null;
    }
}
