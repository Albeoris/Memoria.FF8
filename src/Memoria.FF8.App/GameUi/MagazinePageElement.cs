using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>Places original page objects in mmag coordinates; only the paper is procedural.</summary>
internal sealed class MagazinePageElement(NativeMagazineLayout layout, string? fontFamily, Func<int, string>? duelPrompt = null) : UiElement
{
    private UiRect tintBounds;

    public override void Arrange(UiRect bounds)
    {
        Bounds = bounds;
        Children.Clear();
        // Native page objects can extend beyond the paper tile rectangle.
        // Keep their authored positions and fit the whole composition into the page.
        float width = layout.Width;
        float height = layout.Height;
        foreach (NativeMagazineImage image in layout.Images)
        {
            width = Math.Max(width, image.X + image.Width);
            height = Math.Max(height, image.Y + image.Height);
        }
        foreach (NativeMagazineIcon icon in layout.Icons)
        {
            width = Math.Max(width, icon.X + 12);
            height = Math.Max(height, icon.Y + 12);
        }
        foreach (NativeMagazineButton button in layout.Buttons)
        {
            width = Math.Max(width, button.X + 12);
            height = Math.Max(height, button.Y + 12);
        }
        string[][] textLines = new string[layout.Texts.Length][];
        for (int index = 0; index < layout.Texts.Length; index++)
        {
            NativeMagazineText text = layout.Texts[index];
            string[] lines = text.Text.Replace("\r", "").Split('\n').Select(line => line.TrimEnd()).ToArray();
            textLines[index] = lines;
            int lastLine = Array.FindLastIndex(lines, line => line.Length > 0);
            if (lastLine >= 0)
            {
                height = Math.Max(height, text.Y + lastLine * text.LineHeight + NativeMagazineLayout.DefaultTextLineHeight);
            }
        }
        float scaleX = bounds.Width / width;
        float scaleY = bounds.Height / height;
        UiRect Map(float x, float y, float width, float height)
        {
            return new UiRect(bounds.X + x * scaleX, bounds.Y + y * scaleY, width * scaleX, height * scaleY);
        }
        tintBounds = layout.Tint is { } tint ? Map(tint.X, tint.Y, tint.Width, tint.Height).Intersect(bounds) : default;
        foreach (NativeMagazineImage image in layout.Images)
        {
            UiImage artwork = new() { Id = $"magazine-image-{image.ImageId}", Source = new UiImageSource(UiImageKind.Magazine, image.ImageId) };
            artwork.Arrange(Map(image.X, image.Y, image.Width, image.Height));
            Children.Add(artwork);
        }
        foreach (NativeMagazineIcon icon in layout.Icons)
        {
            UiImage artwork = new() { Source = new UiImageSource(UiImageKind.Icon, icon.IconId, icon.Palette) };
            artwork.Arrange(Map(icon.X, icon.Y, 12, 12));
            Children.Add(artwork);
        }
        foreach (NativeMagazineButton button in layout.Buttons)
        {
            if (duelPrompt is not null)
            {
                var prompt = new MagazineButton(duelPrompt(button.ButtonBit));
                prompt.Arrange(Map(button.X, button.Y, Math.Min(22, width - button.X), 12));
                Children.Add(prompt);
                continue;
            }
            UiImage artwork = new() { Source = new UiImageSource(UiImageKind.MagazineButton, button.ButtonBit) };
            artwork.Arrange(Map(button.X, button.Y, 12, 12));
            Children.Add(artwork);
        }
        for (int index = 0; index < layout.Texts.Length; index++)
        {
            NativeMagazineText text = layout.Texts[index];
            string[] lines = textLines[index];
            float size = text.FontSize * scaleY;
            float[] widths = new float[lines.Length];
            if (text.RightAligned)
            {
                for (int line = 0; line < lines.Length; line++)
                {
                    float advance = SystemTextLayout.MeasureAdvance(lines[line], size, fontFamily);
                    MagazineLine number = new(lines[line], size, fontFamily) { Id = $"magazine-text-{index}-{line}" };
                    number.Arrange(new UiRect(bounds.X + text.X * scaleX - advance, bounds.Y + (text.Y + line * text.LineHeight) * scaleY, advance + 2, NativeMagazineLayout.DefaultTextLineHeight * scaleY));
                    Children.Add(number);
                }
                continue;
            }
            for (int line = 0; line < lines.Length; line++)
            {
                float y = text.Y + line * text.LineHeight;
                float right = width - 4;
                foreach (NativeMagazineImage image in layout.Images)
                {
                    if (image.X > text.X && y < image.Y + image.Height && y + text.FontSize > image.Y)
                    {
                        right = Math.Min(right, image.X - 4);
                    }
                }
                foreach (NativeMagazineText other in layout.Texts)
                {
                    int lineCount = other.Text.Count(character => character == '\n') + 1;
                    if (other.X > text.X && y < other.Y + (lineCount - 1) * other.LineHeight + NativeMagazineLayout.DefaultTextLineHeight && y + text.FontSize > other.Y)
                    {
                        float otherLeft = other.X;
                        if (other.RightAligned)
                        {
                            otherLeft -= SystemTextLayout.MeasureAdvance(other.Text, other.FontSize * scaleY, fontFamily) / scaleX;
                        }
                        right = Math.Min(right, otherLeft - 2);
                    }
                }
                widths[line] = Math.Max(1, right - text.X) * scaleX;
                float advance = SystemTextLayout.MeasureAdvance(lines[line], text.FontSize * scaleY, fontFamily);
                float available = Math.Max(1, widths[line] - 2);
                if (advance > available)
                {
                    size = Math.Min(size, text.FontSize * scaleY * available / advance * 0.99f);
                }
            }
            for (int line = 0; line < lines.Length; line++)
            {
                if (string.IsNullOrEmpty(lines[line]))
                {
                    continue;
                }
                MagazineLine label = new(lines[line], size, fontFamily) { Id = $"magazine-text-{index}-{line}" };
                label.Arrange(new UiRect(bounds.X + text.X * scaleX, bounds.Y + (text.Y + line * text.LineHeight) * scaleY, widths[line], NativeMagazineLayout.DefaultTextLineHeight * scaleY));
                Children.Add(label);
            }
        }
    }

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        canvas.Paper(Bounds, new UiColor(layout.PaperColor.Red, layout.PaperColor.Green, layout.PaperColor.Blue));
        if (layout.Tint is { } tint)
        {
            canvas.Fill(tintBounds, new UiColor(tint.Red, tint.Green, tint.Blue, 128));
        }
        canvas.Line(Bounds.X, Bounds.Y, Bounds.Right - 1, Bounds.Y, theme.BorderLight, 2);
        canvas.Line(Bounds.X, Bounds.Y, Bounds.X, Bounds.Bottom - 1, theme.BorderLight, 2);
        canvas.Line(Bounds.X, Bounds.Bottom - 2, Bounds.Right - 1, Bounds.Bottom - 2, theme.BorderDark, 2);
        canvas.Line(Bounds.Right - 2, Bounds.Y, Bounds.Right - 2, Bounds.Bottom - 1, theme.BorderDark, 2);
    }

    private sealed class MagazineButton(string prompt) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            float size = UiTextFit.FontSize(canvas, prompt, Bounds.Height * 0.9f, Bounds, wrap: false);
            canvas.Text(prompt, size, Bounds, theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
        }
    }

    private sealed class MagazineLine(string text, float fontSize, string? fontFamily) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Text(text, fontSize, Bounds, theme.Foreground, fontFamily);
        }
    }
}
