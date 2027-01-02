using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private UnitySpriteSheet? endingText;

    internal static float EndingFade(MovieState movie)
    {
        // The first movie starts a 60-update fade when fewer than 60 images
        // remain. Service its first step immediately, including on a restored tick.
        const int remainingImages = 60;
        const int fadeTicks = 60;
        int firstImage = Math.Max(0, movie.Timing.FrameCount - remainingImages + 1);
        int firstTick = FirstMovieTick(movie.Timing, firstImage);
        return Math.Clamp((movie.Ticks - firstTick + 1) / (float)fadeTicks, 0, 1);
    }

    private void DrawEnding(EndingState ending, MovieState? playingMovie, Rectangle bounds)
    {
        if (ending.Phase == EndingPhase.Movie)
        {
            if (playingMovie != null)
            {
                float alpha = EndingFade(playingMovie);
                if (alpha > 0)
                {
                    batch.Draw(UiPixel, bounds, Color.Black * alpha);
                }
            }
            return;
        }

        EndingHud hud = resources.EndingHud;
        HudViewport viewport = new(bounds);
        if (ending.Phase is EndingPhase.Captions or EndingPhase.Credits)
        {
            float seconds = ending.CaptionTime(hud, playingMovie);
            foreach (EndingSlide slide in hud.Slides)
            {
                float opacity = slide.Opacity(seconds);
                if (opacity > 0)
                {
                    endingText ??= new UnitySpriteSheet(device, resources.ReadUiAtlas(hud.Atlas));
                    endingText.DrawPadded(batch, slide.Image.Sprite, viewport.Area(slide.Image.Bounds), opacity);
                }
            }
        }
        else
        {
            float alpha = hud.LastFade.Opacity(ending.Ticks / (float)Ff9Session.FieldTicksPerSecond);
            foreach (HudSprite label in hud.Labels)
            {
                general.DrawPadded(batch, label.Sprite, viewport.Area(label.Bounds), alpha);
            }
        }
    }
}
