using System.Text.RegularExpressions;
using Albeoris.Games.FF8.TextEncoding.Tags;
using Memoria.FF8.Ui;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

/// <summary>Places tutorial text and inline icons at their authored page positions.</summary>
internal sealed partial class NativeTutorialTextElement(string text, float nativeWidth, string? fontFamily, int lineSpacing = NativeMagazineLayout.DefaultTextLineHeight) : UiElement
{
    public string Text { get; } = text;
    private readonly LocalizationTextBinding? binding = LocalizationTextTrace.Find(text);
    public float FontSize { get; init; } = 27;

    public override void Arrange(UiRect bounds)
    {
        Bounds = bounds;
        Children.Clear();
        float scale = bounds.Width / nativeWidth;
        float glyphHeight = NativeMagazineLayout.DefaultTextLineHeight * scale;
        using SystemTextMeasurer measurer = SystemTextLayout.CreateMeasurer(FontSize, fontFamily);
        string[] lines = Text.Split('\n');
        for (int line = 0; line < lines.Length; line++)
        {
            float x = bounds.X;
            float y = bounds.Y + line * lineSpacing * scale;
            int cursor = 0;
            foreach (Match match in KeyTag().Matches(lines[line]))
            {
                if (!Enum.TryParse(match.Groups[1].Value, out TextTagKey key) || Icon(key) is not int icon)
                {
                    continue;
                }
                AddText(lines[line][cursor..match.Index]);
                UiImage image = new() { Source = new UiImageSource(UiImageKind.Icon, icon) };
                image.Arrange(new UiRect(x, y, glyphHeight, glyphHeight));
                Children.Add(image);
                x += glyphHeight;
                cursor = match.Index + match.Length;
            }
            AddText(lines[line][cursor..]);

            void AddText(string value)
            {
                string visible = value.TrimStart(' ', '\t');
                int leading = value.Length - visible.Length;
                float left = x + measurer.Measure(value[..leading]);
                float advance = measurer.Measure(value);
                if (visible.Length > 0)
                {
                    string displayed = binding is null ? visible : LocalizationTextTrace.Attach(visible, binding);
                    TutorialTextRun run = new(displayed, FontSize, fontFamily);
                    run.Arrange(new UiRect(left, y, Math.Max(1, bounds.Right - left), glyphHeight));
                    Children.Add(run);
                }
                x += advance;
            }
        }
    }

    internal static int? Icon(TextTagKey key) => NativeTextKeys.Icon(key);

    [GeneratedRegex(@"\{Key ([^{}]+)\}")]
    private static partial Regex KeyTag();

    private sealed class TutorialTextRun(string value, float size, string? family) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Text(value, size, Bounds, theme.Foreground, family);
        }
    }
}
