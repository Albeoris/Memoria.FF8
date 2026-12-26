using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed class HudFade
{
    private readonly float from;
    private readonly float to;
    private readonly float delay;
    private readonly float duration;
    private readonly UnityScalarCurve curve;

    internal HudFade(UnityField source, string prefix)
    {
        from = source[prefix + "From"].Single();
        to = source[prefix + "To"].Single();
        delay = source[prefix + "Delay"].Single();
        duration = source[prefix + "Duration"].Single();
        curve = new UnityScalarCurve(source[prefix + "Curve"]);
        if (duration <= 0 || delay < 0 || !float.IsFinite(Duration) || !float.IsFinite(from) || !float.IsFinite(to))
        {
            throw new InvalidDataException($"Invalid UI fade for {prefix}.");
        }
    }

    public float Duration => delay + duration;

    public float Opacity(float seconds)
    {
        if (seconds <= delay)
        {
            return from;
        }
        if (seconds >= Duration)
        {
            return to;
        }
        return Math.Clamp(from + (to - from) * curve.Sample((seconds - delay) / duration), 0, 1);
    }
}

public sealed record EndingSlide(HudSprite Image, int Depth, HudFade In, HudFade Out)
{
    // The second tween is scheduled after the first callback has released the widget.
    private float Reversal => In.Duration + 0.01f;
    public float Duration => Reversal + Out.Duration;

    public float Opacity(float seconds)
    {
        return seconds < Reversal ? In.Opacity(seconds) : Out.Opacity(seconds - Reversal);
    }
}

public sealed record EndingHud(string Atlas, IReadOnlyList<EndingSlide> Slides, float CreditsStart, HudFade LastFade, IReadOnlyList<HudSprite> Labels);

public sealed partial class Ff9Resources
{
    private EndingHud? endingHud;

    public EndingHud EndingHud => endingHud ??= ReadEndingHud();

    private EndingHud ReadEndingHud()
    {
        HudNode panel = ReadHud("Slideshow Panel");
        HudNode text = panel.Child("EndingTextContainer");
        HudNode last = panel.Child("LastEndingTextContainer");
        string atlas = Language is "US" or "UK" or "JP" or "GR" ? "Ending_Text_US_JP_GR_Atlas" : "Ending_Text_FR_IT_ES_Atlas";
        string suffix = Language == "UK" ? "us" : Language.ToLowerInvariant();
        List<EndingSlide> slides = [];
        for (int i = 1; i <= 8; i++)
        {
            HudNode child = text.Child($"Text {i} Sprite");
            UnityField fader = child.Component("HonoFading");
            UnityField widget = child.Component("UISprite");
            string frame = widget["mSpriteName"].String();
            int split = frame.LastIndexOf('_');
            if (split <= 0)
            {
                throw new InvalidDataException($"Missing locale on ending sprite {frame}.");
            }
            HudSprite image = new(HudBoundsAt(child, widget, text.Position), frame[..(split + 1)] + suffix);
            slides.Add(new EndingSlide(image, widget["mDepth"].Int32(), new HudFade(fader, "fadeIn"), new HudFade(fader, "fadeOut")));
        }
        // The fifth caption starts the credits. The remaining layers stay over the video.
        float credits = slides[4].Duration;
        HudFade fade = new(last.Component("HonoFading"), "fadeIn");
        HudSprite[] labels = last.Children.Select(child =>
        {
            string key = child.Component("UILocalize")["key"].String();
            return new HudSprite(HudBoundsAt(child, child.Component("UISprite"), last.Position), InterfaceText[key]);
        }).ToArray();
        return new EndingHud(atlas, slides.OrderBy(slide => slide.Depth).ToArray(), credits, fade, labels);
    }
}
