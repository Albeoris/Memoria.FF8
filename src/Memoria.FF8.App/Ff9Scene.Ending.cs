using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private UnitySpriteSheet? endingText;

    private void DrawEnding(EndingState ending, MovieState? playingMovie, Rectangle bounds)
    {
        if (ending.Phase == EndingPhase.Movie)
        {
            if (playingMovie != null)
            {
                const int fadeFrames = 60;
                int remaining = playingMovie.Timing.FrameCount - playingMovie.Frame;
                if (remaining < fadeFrames)
                {
                    float ticks = (fadeFrames - remaining) * Ff9Session.FieldTicksPerSecond * (float)playingMovie.Timing.RateDenominator / playingMovie.Timing.RateNumerator;
                    batch.Draw(UiPixel, bounds, Color.Black * Math.Min(1, ticks / fadeFrames));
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
