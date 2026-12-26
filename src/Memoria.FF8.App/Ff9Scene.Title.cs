using Memoria.FF8.TitleScene;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private TitleSceneRenderer? titleBackground;
    private TitleArtworkRenderer? titleArtwork;
    private float titleTextSize;
    private float newGameWidth;
    private float continueWidth;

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
        const string newGame = "New Game";
        const string resume = "Continue";
        const string pointer = "cursor_hand_choice";
        float size = Math.Min(bounds.Height * 0.043f, bounds.Width * 0.06f);
        if (size != titleTextSize)
        {
            titleTextSize = size;
            newGameWidth = SystemTextLayout.MeasureAdvance(newGame, size, family);
            continueWidth = SystemTextLayout.MeasureAdvance(resume, size, family);
        }

        Color gold = new(255, 218, 124);
        Color ivory = new(255, 250, 239);
        float center = bounds.Center.X;
        float newGameY = bounds.Y + bounds.Height * 0.765f;
        float continueY = bounds.Y + bounds.Height * 0.84f;
        float selectedY = start.ContinueSelected ? continueY : newGameY;
        float selectedWidth = start.ContinueSelected ? continueWidth : newGameWidth;
        int height = Math.Max(1, (int)MathF.Round(size * 0.68f));
        int width = general.WidthForHeight(pointer, height);
        int left = (int)MathF.Round(center - selectedWidth / 2 - size * 0.42f) - width;
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);
        try
        {
            text.DrawCentered(batch, newGame, size, new Vector2(center, newGameY - size * 0.35f), start.ContinueSelected ? ivory : gold, family);
            text.DrawCentered(batch, resume, size, new Vector2(center, continueY - size * 0.35f), start.ContinueSelected ? gold : ivory, family);
            general.Draw(batch, pointer, new Rectangle(left, (int)MathF.Round(selectedY - height / 2f), width, height));
            if (start.Notice is string message)
            {
                text.DrawCentered(batch, message, size * 0.56f, new Vector2(center, bounds.Y + bounds.Height * 0.90f), ivory);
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
