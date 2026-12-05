using System.Numerics;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal static class ChocoboJourneyColorizer
{
    private const int Side = ChocoboJourneyLcd.Side;
    // At 25 companion steps per second. A power of two also wraps across the native 32-bit counter.
    internal const int CycleTicks = 2048;
    private static readonly Point[] Stars = [new(2, 4), new(9, 2), new(18, 5), new(27, 1), new(30, 11), new(5, 14), new(14, 11), new(23, 16), new(0, 20)];

    internal static Color Background(ChocoboPaletteSettings settings)
    {
        return settings.Custom ? Rgb(settings.GetColor(ChocoboPixelRole.Background)) : Color.White;
    }

    internal static void RenderPanel(ReadOnlySpan<uint> rows, ChocoboPaletteSettings settings, Span<Color> pixels)
    {
        Color paper = Background(settings);
        Color ink = settings.Custom ? Rgb(settings.GetColor(ChocoboPixelRole.Interface)) : Color.Black;
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                pixels[y * Side + x] = (rows[y] & (1u << x)) != 0 ? ink : paper;
            }
        }
    }

    internal static void RenderScene(ReadOnlySpan<uint> rows, ReadOnlySpan<ChocoboPixelRole> roles, ReadOnlySpan<uint> sunRows, ChocoboPaletteSettings settings, uint tick, Span<Color> pixels)
    {
        if (!settings.Custom)
        {
            RenderPanel(rows, settings, pixels);
            return;
        }

        Span<Color> fill = stackalloc Color[(int)ChocoboPixelRole.Sun + 1];
        Span<Color> ink = stackalloc Color[fill.Length];
        Span<Color> highlight = stackalloc Color[fill.Length];
        for (int i = 0; i < fill.Length; i++)
        {
            fill[i] = Rgb(settings.GetColor((ChocoboPixelRole)i));
        }

        Color paper = fill[(int)ChocoboPixelRole.Background];
        Color pen = fill[(int)ChocoboPixelRole.Interface];
        Color sky = fill[(int)ChocoboPixelRole.Sky];
        Color sun = fill[(int)ChocoboPixelRole.Sun];
        bool outdoors = roles.Contains(ChocoboPixelRole.Sky);
        bool cycling = outdoors && settings.DayNight;
        // Noon is the start of the cycle. Use a signed phase so the sun only crosses the visible sky eastward.
        int elapsed = (int)(tick % CycleTicks);
        int signedTicks = elapsed < CycleTicks / 2 ? elapsed : elapsed - CycleTicks;
        float angle = signedTicks * (MathF.Tau / CycleTicks);
        float elevation = cycling ? MathF.Cos(angle) : 1f;
        float night = 1f - Smooth(-0.45f, 0.22f, elevation);
        float sunset = 1f - Smooth(0.06f, 0.68f, MathF.Abs(elevation - 0.10f));
        float shade = (1f - elevation) * 0.5f;

        for (int i = 0; i < fill.Length; i++)
        {
            Color baseColor = fill[i];
            Color moonlit = i == (int)ChocoboPixelRole.Ground
                ? Color.Lerp(baseColor, Rgb(0x293D52), 0.84f)
                : Color.Lerp(baseColor, Rgb(0x7487A3), 0.54f);
            fill[i] = Color.Lerp(baseColor, moonlit, shade);
            Color outline = Color.Lerp(baseColor, Rgb(0x201B28), 0.62f);
            ink[i] = Color.Lerp(outline, Rgb(0x293147), 0.58f * shade);
            highlight[i] = Color.Lerp(fill[i], Color.Lerp(Rgb(0xFFE6AA), Rgb(0xC8D6D9), shade), 0.25f);
        }
        ink[(int)ChocoboPixelRole.Background] = pen;
        fill[(int)ChocoboPixelRole.Background] = paper;
        ink[(int)ChocoboPixelRole.Interface] = pen;
        fill[(int)ChocoboPixelRole.Interface] = paper;

        Point center = cycling
            ? new((int)MathF.Round(15.5f + 10.1f * angle), (int)MathF.Round(27 - 24 * elevation))
            : new(Side - 1, 0);
        Color sunlight = Color.Lerp(sun, Rgb(0xE98C60), 0.45f * sunset);
        SunDisk disk = new(center, sunlight, sunRows, cycling);
        for (int y = 0; y < Side; y++)
        {
            Color skyRow = SkyColor(y, sky, sun, shade, sunset, night);
            for (int x = 0; x < Side; x++)
            {
                int index = y * Side + x;
                ChocoboPixelRole role = roles[index];
                if (role is ChocoboPixelRole.Sky or ChocoboPixelRole.Sun)
                {
                    pixels[index] = disk.Sample(x, y, skyRow);
                    continue;
                }
                uint bit = 1u << x;
                bool marked = (rows[y] & bit) != 0;
                bool actor = role is ChocoboPixelRole.Chocobo or ChocoboPixelRole.Enemy or ChocoboPixelRole.Moomba or ChocoboPixelRole.Cactuar;
                if (!marked && actor && y > 0 && roles[index - Side] == role && (rows[y - 1] & bit) != 0)
                {
                    // Light the first row of feathers or fur just inside an upward-facing native outline.
                    pixels[index] = highlight[(int)role];
                }
                else
                {
                    pixels[index] = marked ? ink[(int)role] : fill[(int)role];
                }
            }
        }

        if (night > 0)
        {
            foreach (Point star in Stars)
            {
                int index = star.Y * Side + star.X;
                if (roles[index] is ChocoboPixelRole.Sky or ChocoboPixelRole.Sun)
                {
                    float strength = (star.X & 1) == 0 ? 0.79f : 0.51f;
                    pixels[index] = Color.Lerp(pixels[index], Rgb(0xDDDCC9), strength * night);
                }
            }
        }
    }

    private static Color SkyColor(int y, Color sky, Color sun, float shade, float sunset, float night)
    {
        // These five flat bands follow the native horizon at row 27. The narrower bands catch the evening light.
        float horizon = y switch { < 8 => 0f, < 15 => 0.24f, < 20 => 0.48f, < 24 => 0.74f, _ => 1f };
        Color day = Color.Lerp(sky, Rgb(0xF5EFE1), 0.48f * horizon);
        day = Color.Lerp(day, Rgb(0x636F89), shade * 0.36f);
        Color duskTop = Color.Lerp(sky, Rgb(0x7B7099), 0.80f);
        Color rose = Rgb(0xD39B9F);
        Color evening = horizon < 0.5f
            ? Color.Lerp(duskTop, rose, 2 * horizon)
            : Color.Lerp(rose, Color.Lerp(Rgb(0xF6A776), sun, 0.12f), 2 * horizon - 1);
        Color midnight = Color.Lerp(Color.Lerp(Rgb(0x111C37), sky, 0.035f), Color.Lerp(Rgb(0x344567), sky, 0.06f), horizon);
        return Color.Lerp(Color.Lerp(day, evening, sunset), midnight, night);
    }

    private readonly ref struct SunDisk
    {
        private readonly Point center;
        private readonly Color light;
        private readonly Color edge;
        private readonly Color glint;
        private readonly ReadOnlySpan<uint> source;
        private readonly bool visible;
        private readonly Point? replacementOffset;

        internal SunDisk(Point center, Color light, ReadOnlySpan<uint> rows, bool cycling)
        {
            this.center = center;
            this.light = light;
            edge = Color.Lerp(light, Rgb(0xAD683F), 0.28f);
            glint = Color.Lerp(light, Rgb(0xFFF3CB), 0.45f);
            source = rows.ContainsAnyExcept(0u) ? rows : [];
            visible = cycling || rows.IsEmpty || !source.IsEmpty;

            // The installed sprite is the lower-left quarter of a sun centered at the top-right LCD corner.
            // A package can supply its own complete shape elsewhere. Preserve its pixels and registration.
            int left = Side, right = -1, top = Side, bottom = -1;
            for (int y = 0; y < source.Length; y++)
            {
                if (source[y] == 0)
                {
                    continue;
                }
                left = Math.Min(left, BitOperations.TrailingZeroCount(source[y]));
                right = Math.Max(right, Side - 1 - BitOperations.LeadingZeroCount(source[y]));
                top = Math.Min(top, y);
                bottom = y;
            }
            if (left < Side - 8 || bottom >= 8)
            {
                replacementOffset = cycling ? new Point(center.X - (left + right) / 2, center.Y - (top + bottom) / 2) : Point.Zero;
            }
        }

        internal Color Sample(int x, int y, Color sky)
        {
            if (!visible)
            {
                return sky;
            }
            if (replacementOffset is { } offset)
            {
                int sx = x - offset.X;
                int sy = y - offset.Y;
                return (uint)sx < Side && (uint)sy < Side && (source[sy] & (1u << sx)) != 0 ? light : sky;
            }
            int dx = Math.Abs(x - center.X);
            int dy = Math.Abs(y - center.Y);
            if (dx >= 8 || dy >= 8)
            {
                return sky;
            }
            int squared = dx * dx + dy * dy;
            bool mark = source.IsEmpty
                ? squared is >= 16 and <= 21 || (dx == 0 && dy == 7) || (dx == 7 && dy == 0) || (dx == 5 && dy == 5)
                : (source[dy] & (1u << (Side - 1 - dx))) != 0;
            if (squared <= 16)
            {
                return mark && squared < 12 && x <= center.X && y <= center.Y ? glint : light;
            }
            if (!mark)
            {
                return sky;
            }
            return squared <= 22 ? edge : Color.Lerp(light, sky, 0.24f);
        }
    }

    private static float Smooth(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static Color Rgb(uint rgb)
    {
        return new((int)(rgb >> 16), (int)(rgb >> 8 & 255), (int)(rgb & 255));
    }
}
