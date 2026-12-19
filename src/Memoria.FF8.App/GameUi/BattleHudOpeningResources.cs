using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed class BattleHudOpeningResources
{
    private const int MaximumTexturePixels = 256 * 1024;
    private const int MaximumOpeningPixels = 1024 * 1024;

    public Dictionary<(string Text, float Size, float Width, string Family), UiSize> Measurements { get; } = [];
    public Dictionary<(string Text, float Size, float Height, string Family), UiTextInkBounds?> InkBounds { get; } = [];
    public List<PreparedSystemText?> Textures { get; } = [];
    public List<UiImageSource> Images { get; } = [];

    public static BattleHudOpeningResources Prepare(UiRect bounds, UiTheme theme, string family, float textScale, bool showHpGauges, int partyCount, BattleHudElement.OpeningPartyMember[] rows, BattleHudElement.StatusBadge[][] badges, HashSet<(string Text, float Size, float Width, string Family, bool PreserveLineMetrics)> resident, CancellationToken cancellation)
    {
        BattleHudOpeningResources resources = new();
        PreparationCanvas canvas = new(resources, family, resident, cancellation);
        BattleHudLayout layout = new(bounds);
        bool compact = partyCount >= 4;
        for (int index = 0; index < rows.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            BattleHudElement.OpeningPartyMember actor = rows[index];
            BattleHudPartyRow row = BattleHudLayout.PartyRow(actor.Index, partyCount, textScale, showHpGauges);
            BattleHudElement.DrawPartyVitals(canvas, theme, layout, row, compact, showHpGauges, textScale, actor.Name, new(actor.HitPoints, actor.MaximumHitPoints), default, default);
            if (BattleHudElement.MeasureStatusWidth(canvas, layout.Scale, badges[index], row.StatusTextScale) <= 414)
            {
                BattleHudElement.DrawPartyStatuses(canvas, theme, layout, row, compact, showTimer: false, seconds: 0, badges[index]);
            }
        }
        return resources;
    }

    private sealed class PreparationCanvas(BattleHudOpeningResources resources, string family, HashSet<(string Text, float Size, float Width, string Family, bool PreserveLineMetrics)> resident, CancellationToken cancellation) : IUiCanvas
    {
        private readonly UiTextOverflow overflow = new();
        private int remainingPixels = MaximumOpeningPixels;

        public UiSize MeasureText(string value, float size, float width)
        {
            var key = (value, size, width, family);
            if (!resources.Measurements.TryGetValue(key, out UiSize measured))
            {
                cancellation.ThrowIfCancellationRequested();
                measured = ButtonPromptText.Contains(value) ? ButtonPromptText.Measure(value, size, width, family) : MonoGameUiCanvas.MeasurePlainText(value, size, width, family);
                resources.Measurements.Add(key, measured);
            }
            return measured;
        }

        public UiTextInkBounds? MeasureTextInkBounds(string value, float size, float height, string? fontFamily = null)
        {
            var key = (value, size, height, fontFamily ?? family);
            if (!resources.InkBounds.TryGetValue(key, out UiTextInkBounds? ink))
            {
                cancellation.ThrowIfCancellationRequested();
                ink = SystemTextLayout.MeasureInkBounds(value, size, height, key.Item4);
                resources.InkBounds.Add(key, ink);
            }
            return ink;
        }

        public void Text(string value, float size, UiRect bounds, UiColor color) => Text(value, size, bounds, color, UiAlignment.Start);

        public void Text(string value, float size, UiRect bounds, UiColor color, UiAlignment verticalAlignment) => Text(value, size, bounds, color, verticalAlignment, UiTextFlow.Auto);

        public void Text(string value, float size, UiRect bounds, UiColor color, UiAlignment verticalAlignment, UiTextFlow flow)
        {
            if (bounds.IsEmpty || size <= 0 || string.IsNullOrEmpty(value) || ButtonPromptText.Contains(value))
            {
                return;
            }
            cancellation.ThrowIfCancellationRequested();
            size = UiTextOverflow.FitFontSize(size, bounds.Height, MeasureText("Mg", size, float.PositiveInfinity).Height);
            UiTextViewport viewport = overflow.Layout(value, size, bounds, family, width => MeasureText(value, size, width), flow);
            var key = (value, size, viewport.WrapWidth, family, true);
            int margin = SystemTextLayout.RasterMargin(size) * 2;
            double width = Math.Max(1, Math.Ceiling(viewport.Content.Width * SystemTextLayout.RasterScale) + margin);
            double height = Math.Max(1, Math.Ceiling(viewport.Content.Height * SystemTextLayout.RasterScale) + margin);
            if (width * height > Math.Min(MaximumTexturePixels, remainingPixels) || !resident.Add(key))
            {
                return;
            }
            using var bitmap = SystemTextLayout.Rasterize(value, size, viewport.WrapWidth, family, preserveLineMetrics: true);
            int pixelCount = checked(bitmap.Width * bitmap.Height);
            if (pixelCount <= Math.Min(MaximumTexturePixels, remainingPixels))
            {
                resources.Textures.Add(new(key, bitmap.Width, bitmap.Height, SystemTextLayout.PremultipliedPixels(bitmap)));
                remainingPixels -= pixelCount;
            }
        }

        public void Image(UiImageSource source, UiRect bounds)
        {
            source = source.GetTextureIdentity();
            if (!resources.Images.Contains(source))
            {
                resources.Images.Add(source);
            }
        }

        public void Fill(UiRect bounds, UiColor color) { }
        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness) { }
        public void PushClip(UiRect bounds) { }
        public void PopClip() { }
        public void MenuPointer(UiRect bounds) { }
    }
}
