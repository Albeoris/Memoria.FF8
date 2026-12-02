using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal static class PlayerLoadView
{
    public static void Draw(IUiCanvas canvas, UiRect viewport, float progress, string label, string fontFamily, float textScale)
    {
        float scale = Math.Min(viewport.Width / 960, viewport.Height / 540);
        float width = 338 * scale;
        float margin = 24 * scale;
        float headingHeight = 32 * scale * textScale;
        float height = headingHeight + 37 * scale;
        float left = viewport.X + (viewport.Width - width) / 2;
        float top = viewport.Y + (viewport.Height - height) / 2;
        float edge = Math.Max(1, scale);
        canvas.Fill(new UiRect(left, top, width, height), new UiColor(42, 44, 49));
        canvas.Fill(new UiRect(left + edge, top + edge, width - 2 * edge, height - 2 * edge), new UiColor(17, 18, 22));
        canvas.Fill(new UiRect(left + margin, top, width - 2 * margin, edge), new UiColor(71, 66, 56));

        float innerWidth = width - 2 * margin;
        canvas.Text(label, 15 * scale * textScale, new UiRect(left + margin, top + 4 * scale, innerWidth, headingHeight), new UiColor(227, 226, 222), fontFamily, UiAlignment.Center, UiTextFlow.SingleLine);

        float trackX = left + margin;
        float trackY = top + headingHeight + 8 * scale;
        float trackHeight = 5 * scale;
        canvas.Fill(new UiRect(trackX, trackY, innerWidth, trackHeight), new UiColor(44, 46, 51));
        float fill = innerWidth * progress;
        const int gradientStops = 24;
        float stepWidth = innerWidth / gradientStops;
        for (int step = 0; step < gradientStops && step * stepWidth < fill; step++)
        {
            float start = step * stepWidth;
            float end = Math.Min(fill, start + stepWidth);
            float tone = step / (gradientStops - 1f);
            canvas.Fill(new UiRect(trackX + start, trackY, end - start, trackHeight), new UiColor((byte)(166 + 70 * tone), (byte)(119 + 67 * tone), (byte)(67 + 65 * tone)));
        }
        if (fill > 0)
        {
            float tipWidth = Math.Min(fill, 2 * edge);
            canvas.Fill(new UiRect(trackX + fill - tipWidth, trackY, tipWidth, trackHeight), new UiColor(250, 222, 181));
        }
    }
}
