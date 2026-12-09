using Bitmap = SkiaSharp.SKBitmap;
using Color = SkiaSharp.SKColor;

using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleNoticePresentationTests
{
    [Theory]
    [InlineData(960, 672, null)]
    [InlineData(960, 672, "Arial")]
    [InlineData(1920, 1344, null)]
    [InlineData(1920, 1344, "Arial")]
    public void System_notice_uses_dialogue_padding_and_centers_a_content_sized_window(int width, int height, string? fontFamily)
    {
        using Bitmap bitmap = new(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        UiRect panel;
        float scale = height / 240f;
        using (BattlePreviewCanvas canvas = new(bitmap))
        {
            DialogueDocument document = DialogueTextFormatter.Parse("Quick saved.");
            panel = TopMessagePopup.Draw(canvas, new UiTheme(), document, new UiRect(0, 0, width, height), 10, fontFamily);
            UiSize text = canvas.MeasureText("Quick saved.", 10 * scale, float.PositiveInfinity, fontFamily);
            Assert.Equal(text.Width + 2 * DialoguePresentation.Padding * scale, panel.Width, precision: 3);
            Assert.Equal(text.Height + 2 * DialoguePresentation.Padding * scale, panel.Height, precision: 3);
        }
        int centerY = (int)(panel.Y + panel.Height / 2);
        Assert.Equal(SkiaSharp.SKColors.Black.ToArgb(), bitmap.GetPixel((int)panel.X - 1, centerY).ToArgb());
        Assert.NotEqual(SkiaSharp.SKColors.Black.ToArgb(), bitmap.GetPixel((int)panel.X + 2, centerY).ToArgb());
        Assert.Equal(SkiaSharp.SKColors.Black.ToArgb(), bitmap.GetPixel((int)panel.Right + 1, centerY).ToArgb());
        int left = width;
        int right = 0;
        UiRect content = panel.Inset(DialoguePresentation.Padding * scale);
        for (int y = (int)content.Y; y < content.Bottom; y++)
        {
            for (int x = (int)content.X; x < content.Right; x++)
            {
                Color color = bitmap.GetPixel(x, y);
                if (color.R > 200 && color.G > 200 && color.B > 200)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
            }
        }
        Assert.True(right > left);
        Assert.InRange((left + right) / 2f, width / 2f - scale, width / 2f + scale);
    }
}
