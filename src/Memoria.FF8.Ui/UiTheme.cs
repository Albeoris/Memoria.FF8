namespace Memoria.FF8.Ui;

/// <summary>Customizable beveled windows with the menu pointer supplied by the canvas.</summary>
public class UiTheme
{
    public const float DefaultCaptionFontSize = 13;

    private static readonly double[] ChannelLuminance = Enumerable.Range(0, 256).Select(value =>
    {
        double channel = value / 255.0;
        return channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
    }).ToArray();
    private readonly UiAppearanceStyle style;
    private readonly UiColor focus;
    private readonly UiColor windowTop;
    private readonly UiColor windowBottom;
    private readonly double maximumAccentLuminance;

    public UiTheme() : this(UiAppearanceStyle.Graphite)
    {
    }

    public UiTheme(UiAppearanceStyle style)
    {
        this.style = style;
        UiColor window = UiAppearanceStyle.TryParseColor(style.WindowColor, out UiColor surface) ? surface : new UiColor(65, 67, 71);
        focus = UiAppearanceStyle.TryParseColor(style.FocusColor, out UiColor accent) ? accent : new UiColor(234, 211, 156);
        UiColor white = new(255, 255, 255);
        UiColor black = new(0, 0, 0);
        bool darkText = Luminance(window) > 0.179f;
        // Keep both ends of the gradient and the selected surface on the readable side of mid-gray.
        UiColor ink = darkText ? black : white;
        UiColor awayFromInk = darkText ? white : black;
        windowTop = Blend(window, awayFromInk, darkText ? .13f : .03f);
        windowBottom = Blend(window, awayFromInk, darkText ? .03f : .17f);
        Foreground = ink;
        Muted = Blend(ink, window, .22f);
        BorderLight = Blend(window, white, .49f);
        BorderDark = Blend(window, black, .65f);
        Highlight = Blend(window, focus, .19f);
        if (darkText != (Luminance(Highlight) > .179f))
        {
            Highlight = Blend(window, awayFromInk, .15f);
        }
        maximumAccentLuminance = darkText ? (Math.Min(Luminance(windowBottom), Luminance(Highlight)) + .05) / 4.5 - .05 : 1;
    }

    private static double Luminance(UiColor color)
    {
        return .2126 * ChannelLuminance[color.R] + .7152 * ChannelLuminance[color.G] + .0722 * ChannelLuminance[color.B];
    }

    public UiTheme WithWindowColor(string color) => new(style with { WindowColor = color })
    {
        FontFamily = FontFamily,
        FontSize = FontSize,
        PanelBackgroundAlpha = PanelBackgroundAlpha
    };

    /// <summary>Keeps semantic accent text legible on a light window or its selected row.</summary>
    public UiColor ReadableAccent(UiColor color)
    {
        if (maximumAccentLuminance >= 1)
        {
            return color;
        }
        UiColor ink = new(0, 0, 0);
        UiColor result = color;
        for (int step = 1; step <= 8 && Luminance(result) > maximumAccentLuminance; step++)
        {
            result = Blend(color, ink, step / 8f) with { A = color.A };
        }
        return result;
    }

    public UiColor Foreground { get; init; }
    public UiColor Muted { get; init; }
    public UiColor Highlight { get; init; }
    public UiColor BorderLight { get; init; }
    public UiColor BorderDark { get; init; }
    public UiColor SliderFill { get; init; } = new(144, 104, 224);
    public UiColor SliderLight { get; init; } = new(232, 216, 255);
    public UiColor SliderDark { get; init; } = new(40, 20, 104);
    public UiColor SliderMarker { get; init; } = new(255, 201, 88);
    public byte PanelBackgroundAlpha { get; init; } = 255;
    public float FontSize { get; init; } = 16;

    public Func<int, int, string>? ListPageLabel { get; init; }

    public virtual string? FontFamily { get; init; }
    public virtual bool AlwaysHighlightSelection => true;
    public virtual float RowSpacing => style.ComfortableRows ? 6 : 0;

    /// <summary>Minimum interior space occupied by a caption and its divider, before panel content begins.</summary>
    public virtual float CaptionContentHeight(float captionFontSize) => 0;

    public virtual void Selection(IUiCanvas canvas, UiRect bounds, bool underline = false)
    {
        if (bounds.IsEmpty)
        {
            return;
        }
        float edge = Math.Min(2, underline ? bounds.Height : bounds.Width);
        if (underline)
        {
            canvas.Fill(new UiRect(bounds.X, bounds.Bottom - edge, bounds.Width, edge), focus);
            return;
        }
        canvas.Fill(bounds, Highlight);
        canvas.Fill(new UiRect(bounds.X, bounds.Y, edge, bounds.Height), focus);
    }

    public virtual void RowSeparator(IUiCanvas canvas, UiRect bounds)
    {
    }

    public virtual void Progress(IUiCanvas canvas, UiRect bounds, float ratio, bool enabled)
    {
        UiRect track = bounds.Inset(1);
        canvas.Fill(bounds, BorderDark);
        canvas.Fill(track, windowBottom);
        canvas.Fill(new UiRect(track.X, track.Y, track.Width * ratio, track.Height), enabled ? focus : Muted);
    }

    public virtual void NumericSlider(IUiCanvas canvas, UiRect track, float ratio, bool enabled, float minimumRatio = 0)
    {
        canvas.Fill(track, BorderDark);
        float bevel = Math.Min(3, Math.Min(track.Width, track.Height) / 2);
        UiRect frame = track.Inset(Math.Min(1, bevel));
        if (!frame.IsEmpty)
        {
            canvas.Fill(frame, BorderLight);
            float edge = Math.Min(1, Math.Min(frame.Width, frame.Height) / 2);
            canvas.Fill(new UiRect(frame.X, frame.Y, frame.Width, edge), new UiColor(248, 248, 248));
            canvas.Fill(new UiRect(frame.X, frame.Y, edge, frame.Height), new UiColor(248, 248, 248));
            canvas.Fill(new UiRect(frame.X, frame.Bottom - edge, frame.Width, edge), new UiColor(112, 112, 128));
            canvas.Fill(new UiRect(frame.Right - edge, frame.Y, edge, frame.Height), new UiColor(112, 112, 128));
        }

        UiRect well = track.Inset(bevel);
        canvas.Fill(well, BorderDark);
        UiRect inner = well.Inset(Math.Min(1, Math.Min(well.Width, well.Height) / 2));
        canvas.Fill(inner, new UiColor(24, 16, 48));
        UiRect fill = new(inner.X, inner.Y, inner.Width * ratio, inner.Height);
        if (!fill.IsEmpty)
        {
            const int bands = 16;
            for (int index = 0; index < bands; index++)
            {
                float position = (float)index / (bands - 1);
                UiColor color = position < 0.3f ? Blend(SliderLight, SliderFill, position / 0.3f) : position < 0.75f ? Blend(SliderFill, SliderDark, (position - 0.3f) / 0.45f) : Blend(SliderDark, SliderLight, (position - 0.75f) / 0.25f);
                float top = fill.Y + fill.Height * index / bands;
                float bottom = fill.Y + fill.Height * (index + 1) / bands;
                canvas.Fill(new UiRect(fill.X, top, fill.Width, bottom - top), enabled ? color : Muted);
            }
        }

        if (minimumRatio > 0 && !inner.IsEmpty)
        {
            canvas.Fill(new UiRect(inner.X, inner.Y, inner.Width * Math.Clamp(minimumRatio, 0, 1), inner.Height), enabled ? SliderMarker : Muted);
        }
    }

    private static UiColor Blend(UiColor from, UiColor to, float ratio)
    {
        return new UiColor((byte)MathF.Round(from.R + (to.R - from.R) * ratio), (byte)MathF.Round(from.G + (to.G - from.G) * ratio), (byte)MathF.Round(from.B + (to.B - from.B) * ratio));
    }

    public virtual void Panel(IUiCanvas canvas, UiRect bounds, string? caption = null, float captionFontSize = 0)
    {
        if (bounds.IsEmpty)
        {
            return;
        }

        canvas.PushClip(bounds);
        try
        {
            const int bands = 32;
            for (int index = 0; index < bands; index++)
            {
                float top = bounds.Y + bounds.Height * index / bands;
                float bottom = bounds.Y + bounds.Height * (index + 1) / bands;
                UiColor color = Blend(windowTop, windowBottom, index / (float)(bands - 1));
                canvas.Fill(new UiRect(bounds.X, top, bounds.Width, bottom - top), color with { A = PanelBackgroundAlpha });
            }
            float edge = Math.Min(Math.Clamp(style.BorderThickness, 1, 3), Math.Min(bounds.Width, bounds.Height) / 2);
            UiRect interior = bounds.Inset(edge);
            if (!interior.IsEmpty && PanelBackgroundAlpha > 0 && style.Texture is "Fine grain" or "Brushed")
            {
                DrawTexture(canvas, interior);
            }
            canvas.Fill(new UiRect(bounds.X, bounds.Y, bounds.Width, edge), BorderLight);
            canvas.Fill(new UiRect(bounds.X, bounds.Y + edge, edge, bounds.Height - edge * 2), BorderLight);
            canvas.Fill(new UiRect(bounds.X, bounds.Bottom - edge, bounds.Width, edge), BorderDark);
            canvas.Fill(new UiRect(bounds.Right - edge, bounds.Y + edge, edge, bounds.Height - edge * 2), BorderDark);
        }
        finally
        {
            canvas.PopClip();
        }
        Caption(canvas, bounds, caption, captionFontSize);
    }

    private void DrawTexture(IUiCanvas canvas, UiRect interior)
    {
        canvas.PushClip(interior);
        try
        {
            if (style.Texture == "Fine grain")
            {
                UiColor grain = new(0, 0, 0, (byte)(10 * PanelBackgroundAlpha / 255));
                for (float y = interior.Y + 1; y < interior.Bottom; y += 3)
                {
                    canvas.Line(interior.X, y, interior.Right, y, grain, 1);
                }
            }
            else
            {
                UiColor streak = new(255, 255, 255, (byte)(13 * PanelBackgroundAlpha / 255));
                float drift = interior.Height * .2f;
                for (float x = interior.X; x < interior.Right + drift; x += 6)
                {
                    canvas.Line(x, interior.Y, x - drift, interior.Bottom, streak, 1);
                }
            }
        }
        finally
        {
            canvas.PopClip();
        }
    }

    public virtual void Caption(IUiCanvas canvas, UiRect bounds, string? caption, float captionFontSize = 0, UiColor? color = null)
    {
        if (bounds.IsEmpty || string.IsNullOrEmpty(caption))
        {
            return;
        }

        float size = captionFontSize > 0 ? captionFontSize : DefaultCaptionFontSize;
        UiRect textBounds = CaptionTextBounds(bounds, size);
        UiColor text = color ?? Foreground;
        canvas.OutlinedText(caption, size, textBounds, text, Luminance(text) > .179f ? new UiColor(0, 0, 0) : new UiColor(255, 255, 255), 1);
    }

    public virtual UiRect CaptionTextBounds(UiRect bounds, float size)
    {
        const float inset = 8;
        float height = size * 1.5f;
        return new UiRect(bounds.X + inset, bounds.Y - height / 2, Math.Max(0, bounds.Width - inset * 2), height);
    }

    protected virtual bool CaptionIncludesDivider => false;

    /// <summary>Uses the native caption, fitting only an oversized title, with one themed divider.</summary>
    public void CaptionWithDivider(IUiCanvas canvas, UiRect bounds, string? caption, float captionFontSize = 0)
    {
        if (bounds.IsEmpty || string.IsNullOrEmpty(caption))
        {
            return;
        }
        float preferred = captionFontSize > 0 ? captionFontSize : DefaultCaptionFontSize;
        float size = UiTextFit.FontSize(canvas, caption, preferred, CaptionTextBounds(bounds, preferred), wrap: false);
        if (size <= 0)
        {
            return;
        }
        Caption(canvas, bounds, caption, size);
        if (!CaptionIncludesDivider)
        {
            UiRect text = CaptionTextBounds(bounds, size);
            float y = Math.Min(bounds.Bottom - 1, text.Bottom + 1);
            canvas.Line(text.X, y, text.Right, y, BorderLight, 1);
        }
    }

    public virtual void Pointer(IUiCanvas canvas, float x, float y, float size = 10)
    {
        canvas.MenuPointer(new UiRect(x, y, size * 1.5f, size));
    }

    internal void PointerBefore(IUiCanvas canvas, float contentLeft, float y, float size = 10)
    {
        if (size > 0)
        {
            Pointer(canvas, contentLeft - 4 - size * 1.5f, y, size);
        }
    }
}
