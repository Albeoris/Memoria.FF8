using System.Globalization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private sealed class ModListText
    {
        private readonly Dictionary<(string Text, float Size), (float Width, string Fitted)> cache = [];

        public string Fit(IUiCanvas canvas, string text, float size, float width)
        {
            if (cache.TryGetValue((text, size), out var cached) && cached.Width == width)
            {
                return cached.Fitted;
            }
            string line = text.Trim();
            int newline = line.AsSpan().IndexOfAny('\r', '\n');
            if (newline >= 0)
            {
                line = line[..newline].TrimEnd();
            }
            string fitted = line;
            if (canvas.MeasureText(line, size, float.PositiveInfinity).Width > width)
            {
                const string ellipsis = "…";
                int[] boundaries = StringInfo.ParseCombiningCharacters(line);
                int low = 0;
                int high = boundaries.Length;
                while (low < high)
                {
                    int mid = (low + high) / 2;
                    if (canvas.MeasureText(line[..boundaries[mid]] + ellipsis, size, float.PositiveInfinity).Width <= width)
                    {
                        low = mid + 1;
                    }
                    else
                    {
                        high = mid;
                    }
                }
                fitted = low > 0 ? line[..boundaries[low - 1]].TrimEnd() + ellipsis : "";
            }
            cache[(text, size)] = (width, fitted);
            return fitted;
        }
    }
}
