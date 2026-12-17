namespace Memoria.FF8.GameUi;

internal sealed record BattleMessageLayout(DialogueVisualLine[] Lines, float LineHeight, float? PopupWidth = null, int? PopupLineCount = null);

/// <summary>Retains bounded layouts and scalar advances for one canvas, without retaining native font resources.</summary>
internal sealed class BattleMessageLayoutCache
{
    private const int MaximumMeasurements = 1024;
    private const int MaximumCharacters = 32768;
    private const int MaximumLayouts = 32;
    private readonly Dictionary<MeasurementKey, float> advances = [];
    private readonly Queue<MeasurementKey> order = [];
    private readonly Dictionary<LayoutKey, CachedLayout> layouts = [];
    private readonly LinkedList<LayoutKey> layoutOrder = [];
    private int characters;
    private int layoutCharacters;

    internal int MeasurementCount => advances.Count;
    internal int RetainedCharacters => characters;
    internal int LayoutCount => layouts.Count;
    internal int RetainedLayoutCharacters => layoutCharacters;

    internal BattleMessageLayout Prepare(DialogueDocument source, float fontSize, float maximumWidth, string? fontFamily, Func<int, float, float>? iconWidth = null, bool fitToContent = false)
    {
        string selectedFamily = SystemFontCatalog.ResolveFamily(fontFamily);
        LayoutKey key = new(source, fontSize, maximumWidth, selectedFamily, fitToContent);
        if (layouts.TryGetValue(key, out CachedLayout cached))
        {
            layoutOrder.Remove(cached.Node);
            layoutOrder.AddLast(cached.Node);
            return cached.Layout;
        }
        BattleMessageLayout layout = Build(source, fontSize, maximumWidth, selectedFamily, iconWidth, fitToContent);
        int sourceCharacters = 0;
        foreach (DialoguePage page in source.Pages)
        {
            foreach (DialogueLine line in page.Lines)
            {
                sourceCharacters = checked(sourceCharacters + 1);
                foreach (DialogueRun run in line.Runs)
                {
                    sourceCharacters = checked(sourceCharacters + Math.Max(1, run.Text.Length));
                }
            }
        }
        if (sourceCharacters <= MaximumCharacters)
        {
            while (layouts.Count >= MaximumLayouts || layoutCharacters + sourceCharacters > MaximumCharacters)
            {
                LinkedListNode<LayoutKey> retired = layoutOrder.First!;
                layoutCharacters -= layouts[retired.Value].Characters;
                layouts.Remove(retired.Value);
                layoutOrder.RemoveFirst();
            }
            layouts.Add(key, new(layout, sourceCharacters, layoutOrder.AddLast(key)));
            layoutCharacters += sourceCharacters;
        }
        return layout;
    }

    private BattleMessageLayout Build(DialogueDocument source, float fontSize, float maximumWidth, string selectedFamily, Func<int, float, float>? iconWidth, bool fitToContent)
    {
        using SystemTextMeasurer measure = new(fontSize, selectedFamily);
        float Advance(string value)
        {
            MeasurementKey key = new(value, fontSize, selectedFamily);
            if (advances.TryGetValue(key, out float cached))
            {
                return cached;
            }
            float result = measure.Measure(value);
            if (value.Length <= MaximumCharacters)
            {
                while (advances.Count >= MaximumMeasurements || characters + value.Length > MaximumCharacters)
                {
                    MeasurementKey retired = order.Dequeue();
                    advances.Remove(retired);
                    characters -= retired.Text.Length;
                }
                advances.Add(key, result);
                order.Enqueue(key);
                characters += value.Length;
            }
            return result;
        }
        float? popupWidth = null;
        int? popupLineCount = null;
        float renderWidth = maximumWidth;
        if (fitToContent)
        {
            // Popup bounds use outward raster-grid advances; rich text uses exact shaping advances.
            // Both passes share the same scalar measurements and the same temporary font owner.
            static float RoundWidth(float width) => MathF.Ceiling(width * SystemTextLayout.RasterScale) / SystemTextLayout.RasterScale;
            float RoundedAdvance(string value) => RoundWidth(Advance(value));

            // A single shaped run that fits the popup needs no break positions in either pass.
            if (source.Pages is [var page] && page.Lines is [var singleLine] && singleLine.HangingIndent.Length == 0 &&
                singleLine.Runs is [var run] && !run.IsInlineObject && run.Text.Length > 0)
            {
                float width = Advance(run.Text);
                float rounded = RoundWidth(width);
                if (rounded <= maximumWidth)
                {
                    DialogueVisualLine visual = new([new DialoguePlacedRun(run, 0)], width, singleLine.SourceLineIndex, false);
                    return new([visual], measure.LineHeight, rounded, 1);
                }
            }
            DialogueVisualLine[] measured = source.Pages.SelectMany(page => page.Lines).SelectMany(line => DialogueLayout.Wrap(line, maximumWidth, RoundedAdvance, false, measure.LineHeight)).ToArray();
            popupWidth = renderWidth = Math.Min(maximumWidth, measured.Select(line => line.Width).DefaultIfEmpty(0).Max());
            popupLineCount = measured.Length;
        }
        return new(source.Pages.SelectMany(page => page.Lines).SelectMany(line => DialogueLayout.Wrap(line, renderWidth, Advance, false, measure.LineHeight, iconWidth is null ? null : icon => iconWidth(icon, measure.LineHeight))).ToArray(), measure.LineHeight, popupWidth, popupLineCount);
    }

    internal void Clear()
    {
        advances.Clear();
        order.Clear();
        characters = 0;
        layouts.Clear();
        layoutOrder.Clear();
        layoutCharacters = 0;
    }

    private readonly record struct MeasurementKey(string Text, float Size, string Family);
    private readonly record struct LayoutKey(DialogueDocument Document, float Size, float Width, string Family, bool Fitted);
    private readonly record struct CachedLayout(BattleMessageLayout Layout, int Characters, LinkedListNode<LayoutKey> Node);
}
