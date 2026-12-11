using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.GameUi;

internal static class DescriptionTextLayout
{
    internal static float PreferredSize(float textScale)
    {
        return Math.Min(24, 19 * textScale);
    }

    internal static string Reflow(string original)
    {
        string text = string.Join(' ', original.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (LocalizationTextTrace.Find(original) is { } binding)
        {
            text = LocalizationTextTrace.Attach(text, binding);
        }
        return text;
    }
}
