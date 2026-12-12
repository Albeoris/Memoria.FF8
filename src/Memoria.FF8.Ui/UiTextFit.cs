namespace Memoria.FF8.Ui;

/// <summary>Fits wrapped text using the same measurements as its canvas renderer.</summary>
public static class UiTextFit
{
    public static float FontSize(IUiCanvas canvas, string text, float preferredSize, UiRect bounds, bool wrap = true)
    {
        if (bounds.IsEmpty || preferredSize <= 0)
        {
            return 0;
        }
        bool Fits(float size)
        {
            UiSize measured = UiLabel.MeasureText(canvas, text, size, wrap ? bounds.Width : float.PositiveInfinity, wrap);
            return measured.Height <= bounds.Height && (wrap || measured.Width <= bounds.Width);
        }
        if (Fits(preferredSize))
        {
            return preferredSize;
        }
        float lower = 0;
        float upper = preferredSize;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            float candidate = (lower + upper) / 2;
            if (Fits(candidate))
            {
                lower = candidate;
            }
            else
            {
                upper = candidate;
            }
        }
        return lower;
    }
}
