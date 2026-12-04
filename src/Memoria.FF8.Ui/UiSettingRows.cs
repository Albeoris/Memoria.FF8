using System.Globalization;

namespace Memoria.FF8.Ui;

/// <summary>A settings label and value, arranged in shared columns or on separate lines as space permits.</summary>
public abstract class UiSettingRow : UiElement
{
    private const float MinimumMeasuredHeight = 44;
    internal float ThemeRowSpacing { get; set; }
    private float VerticalPadding => 6 + ThemeRowSpacing / 2;
    private float _labelWidthRatio = 0.45f;
    private RowLayout _measuredLayout;

    protected UiSettingRow()
    {
        Focusable = true;
    }

    public string Text { get; set; } = string.Empty;
    public float FontSize { get; set; }
    /// <summary>Wraps the label and reserves a content-measured value column.</summary>
    public bool ContentMeasured { get; set; }
    internal IUiCanvas? MeasurementCanvas { get; set; }
    internal float ThemeFontSize { get; set; } = 16;
    internal float SharedValueWidth { get; set; }
    /// <summary>Mutes the label and appends a padlock without changing the value color or input policy.</summary>
    public bool LabelLocked { get; set; }
    public UiColor? LabelColor { get; set; }
    public float PointerSize { get; set; } = 10;
    public float TextInset { get; set; } = 24;
    public float RightInset { get; set; } = 8;
    public float ColumnGap { get; set; }
    public float LabelWidthRatio
    {
        get => _labelWidthRatio;
        set
        {
            if (!float.IsFinite(value) || value < 0 || value > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            _labelWidthRatio = value;
        }
    }

    public UiRect LabelBounds
    {
        get
        {
            if (ContentMeasured)
            {
                return _measuredLayout.Label;
            }

            float inset = Math.Clamp(TextInset, 0, Bounds.Width * LabelWidthRatio);
            float gap = Math.Clamp(ColumnGap, 0, Bounds.Width) / 2;
            return new UiRect(Bounds.X + inset, Bounds.Y, Math.Max(0, Bounds.Width * LabelWidthRatio - inset - gap), Bounds.Height);
        }
    }

    public UiRect ValueBounds
    {
        get
        {
            if (ContentMeasured)
            {
                return _measuredLayout.Value;
            }

            float gap = Math.Clamp(ColumnGap, 0, Bounds.Width) / 2;
            float left = Math.Min(Bounds.Right, Bounds.X + Bounds.Width * LabelWidthRatio + gap);
            return new UiRect(left, Bounds.Y, Math.Max(0, Bounds.Right - left - Math.Max(0, RightInset)), Bounds.Height);
        }
    }

    public override UiSize Measure(UiSize available)
    {
        if (ContentMeasured)
        {
            float width = MeasuredRowWidth(available.Width);
            return ResolveDesiredSize(width, MeasureLayout(width).Height, available);
        }

        float size = FontSize > 0 ? FontSize : 16;
        return ResolveDesiredSize(240, size * 1.5f + ThemeRowSpacing, available);
    }

    public override void Arrange(UiRect bounds)
    {
        if (ContentMeasured)
        {
            _measuredLayout = PositionLayout(bounds);
        }

        base.Arrange(bounds);
    }

    protected float EffectiveFontSize => FontSize > 0 ? FontSize : ThemeFontSize;
    protected virtual float MeasureValueWidth() => 0;
    protected virtual float MeasureValueHeight(float width) => 0;

    internal float GetBoundedValueWidth(float width)
    {
        return Math.Min(MeasureValueWidth(), MaximumValueWidth(MeasuredRowWidth(width)));
    }

    private float MeasuredRowWidth(float available)
    {
        return float.IsFinite(available) ? Math.Clamp(Width ?? available, 0, Math.Max(0, available)) : Math.Max(0, Width ?? 240);
    }

    private float MaximumValueWidth(float width)
    {
        return Math.Max(0, width - Math.Max(0, TextInset) - Math.Max(0, RightInset)) * 0.45f;
    }

    private RowLayout MeasureLayout(float width)
    {
        float left = Math.Clamp(TextInset, 0, width);
        float right = Math.Max(left, width - Math.Max(0, RightInset));
        float inner = right - left;
        float desiredValueWidth = MeasureValueWidth();
        float valueWidth = Math.Min(MaximumValueWidth(width), Math.Max(SharedValueWidth, desiredValueWidth));
        float gap = valueWidth > 0 && !string.IsNullOrEmpty(Text) ? Math.Min(Math.Max(8, ColumnGap), Math.Max(0, inner - valueWidth)) : 0;
        bool valueBelow = desiredValueWidth > valueWidth && !string.IsNullOrEmpty(Text);
        if (desiredValueWidth > valueWidth)
        {
            valueWidth = Math.Min(desiredValueWidth, inner);
        }

        float labelWidth = valueBelow ? inner : Math.Max(0, inner - valueWidth - gap);
        float typographySize = EffectiveFontSize;
        float labelHeight = MeasureText(Text, typographySize, LabelTextWidth(labelWidth, typographySize)).Height;
        float valueHeight = MeasureValueHeight(valueWidth);
        float valueTop = valueBelow ? labelHeight + VerticalPadding : 0;
        float textHeight = valueBelow ? valueTop + valueHeight : Math.Max(labelHeight, valueHeight);
        float height = Math.Max(MinimumMeasuredHeight, textHeight + VerticalPadding * 2);
        float contentHeight = height - VerticalPadding * 2;
        UiRect label = new(left, 0, labelWidth, valueBelow ? labelHeight : contentHeight);
        UiRect value = new(right - valueWidth, valueTop, valueWidth, valueBelow ? valueHeight : contentHeight);
        return new RowLayout(label, value, height);
    }

    private RowLayout PositionLayout(UiRect bounds)
    {
        RowLayout layout = MeasureLayout(bounds.Width);
        float y = bounds.Y + VerticalPadding + Math.Max(0, bounds.Height - layout.Height) / 2;
        UiRect inner = new(bounds.X, bounds.Y + Math.Min(VerticalPadding, bounds.Height / 2), bounds.Width, Math.Max(0, bounds.Height - VerticalPadding * 2));
        UiRect label = new UiRect(bounds.X + layout.Label.X, y, layout.Label.Width, layout.Label.Height).Intersect(inner);
        UiRect value = new UiRect(bounds.X + layout.Value.X, y + layout.Value.Y, layout.Value.Width, layout.Value.Height).Intersect(inner);
        return new RowLayout(label, value, layout.Height);
    }

    private float LabelTextWidth(float width, float fontSize)
    {
        return LabelLocked ? Math.Max(0, width - fontSize) : width;
    }

    protected UiSize MeasureText(string text, float fontSize, float width = float.PositiveInfinity)
    {
        if (string.IsNullOrEmpty(text) || width <= 0)
        {
            return default;
        }

        if (MeasurementCanvas != null)
        {
            try
            {
                return MeasurementCanvas.MeasureText(text, fontSize, width);
            }
            catch (NotSupportedException)
            {
                // Font metrics are optional for renderer-neutral canvases.
            }
        }

        string[] lines = text.Split('\n');
        float glyphWidth = fontSize * 0.6f;
        float lineCount = lines.Sum(line => Math.Max(1, MathF.Ceiling(line.Length * glyphWidth / width)));
        return new UiSize(Math.Min(width, lines.Max(line => line.Length) * glyphWidth), lineCount * fontSize * 1.5f);
    }

    protected void DrawMeasuredValue(IUiCanvas canvas, string text, float fontSize, UiRect bounds, UiColor color)
    {
        if (bounds.IsEmpty)
        {
            return;
        }

        float width = Math.Min(bounds.Width, MeasureText(text, fontSize).Width);
        canvas.Text(text, fontSize, new UiRect(bounds.Right - width, bounds.Y, width, bounds.Height), color, UiAlignment.Center, UiTextFlow.Wrap);
    }

    protected void DrawLabel(IUiCanvas canvas, UiTheme theme)
    {
        float fontSize = FontSize > 0 ? FontSize : theme.FontSize;
        UiColor color = Enabled && !LabelLocked ? LabelColor ?? theme.Foreground : theme.Muted;
        if (!ContentMeasured)
        {
            DrawDecoratedText(canvas, Text, fontSize, LabelBounds, color, LabelLocked);
            return;
        }

        UiRect label = LabelBounds;
        float textWidth = LabelTextWidth(label.Width, fontSize);
        canvas.Text(Text, fontSize, new UiRect(label.X, label.Y, textWidth, label.Height), color, UiAlignment.Center, UiTextFlow.Wrap);
        if (LabelLocked && !label.IsEmpty)
        {
            UiLockGlyph.Draw(canvas, new UiRect(label.X + textWidth, label.Y, label.Width - textWidth, label.Height));
        }
    }

    protected static void DrawDecoratedText(IUiCanvas canvas, string text, float fontSize, UiRect bounds, UiColor color, bool locked)
    {
        if (!locked || bounds.IsEmpty)
        {
            canvas.Text(text, fontSize, bounds, color, UiAlignment.Center, UiTextFlow.SingleLine);
            return;
        }

        float scale = Math.Min(fontSize / 20, bounds.Height / 20);
        float iconWidth = Math.Min(bounds.Width, 16 * scale);
        float gap = Math.Min(4 * scale, Math.Max(0, bounds.Width - iconWidth));
        UiRect textBounds = new(bounds.X, bounds.Y, Math.Max(0, bounds.Width - iconWidth - gap), bounds.Height);
        float textWidth = textBounds.Width;
        try
        {
            textWidth = Math.Min(textWidth, canvas.MeasureText(text, fontSize, float.PositiveInfinity).Width);
        }
        catch (NotSupportedException)
        {
            // Renderer-neutral canvases may omit measurement; keep the lock in its reserved space.
        }
        canvas.Text(text, fontSize, textBounds, color, UiAlignment.Center, UiTextFlow.SingleLine);
        UiLockGlyph.Draw(canvas, new UiRect(bounds.X + textWidth + gap, bounds.Y, iconWidth, bounds.Height));
    }

    protected override void DrawPointer(IUiCanvas canvas, UiTheme theme)
    {
        theme.PointerBefore(canvas, LabelBounds.X, Bounds.Y + (Bounds.Height - PointerSize) / 2, PointerSize);
    }

    private readonly record struct RowLayout(UiRect Label, UiRect Value, float Height);
}

/// <summary>A setting value whose editor opens on activation.</summary>
public sealed class UiActionSettingRow : UiSettingRow
{
    public string Value { get; set; } = string.Empty;
    public Action? Click { get; set; }
    public Action? OpenDetails { get; set; }

    protected override float MeasureValueWidth() => MeasureText(Value, EffectiveFontSize).Width;
    protected override float MeasureValueHeight(float width) => MeasureText(Value, EffectiveFontSize, width).Height;

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        DrawLabel(canvas, theme);
        float fontSize = FontSize > 0 ? FontSize : theme.FontSize;
        UiColor color = Enabled ? theme.Foreground : theme.Muted;
        if (ContentMeasured)
        {
            DrawMeasuredValue(canvas, Value, fontSize, ValueBounds, color);
        }
        else
        {
            canvas.Text(Value, fontSize, ValueBounds, color, UiAlignment.Center, UiTextFlow.SingleLine);
        }
    }

    public override bool Key(UiKey key)
    {
        if (!Enabled || key != UiKey.Confirm)
        {
            return false;
        }

        Click?.Invoke();
        return true;
    }

    public override void Pointer(float x, float y)
    {
        if (Enabled && Bounds.Contains(x, y))
        {
            if (OpenDetails is { } details && ValueBounds.Contains(x, y) && x >= ValueBounds.Right - Math.Max(24, EffectiveFontSize * 1.5f))
            {
                details();
            }
            else
            {
                Click?.Invoke();
            }
        }
    }
}

/// <summary>A discrete value with all choices visible in aligned, equally spaced columns.</summary>
public sealed class UiChoiceRow : UiSettingRow
{
    private int _selectedIndex;
    private int _maxVisibleItems = 3;
    private bool _showSingleChoice;

    public IList<string> Items { get; set; } = new List<string>();
    /// <summary>Choice indices whose displayed names have a padlock; does not restrict selection.</summary>
    public ISet<int> LockedItems { get; set; } = new HashSet<int>();
    public float OptionGap { get; set; } = 8;
    public int MaxVisibleItems
    {
        get => _maxVisibleItems;
        set
        {
            if (value < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            _maxVisibleItems = value;
        }
    }

    public int SelectedIndex
    {
        get => Items.Count == 0 ? -1 : Math.Clamp(_selectedIndex, 0, Items.Count - 1);
        set => _selectedIndex = Items.Count == 0 ? 0 : Math.Clamp(value, 0, Items.Count - 1);
    }

    /// <summary>Keeps the row focusable and its selected value visible while rejecting value changes.</summary>
    public bool ReadOnly { get; set; }
    public Action<int>? SelectionChanged { get; set; }

    private float ArrowWidth => Math.Max(24, EffectiveFontSize);

    protected override float MeasureValueWidth()
    {
        return Items.Count == 0 ? 0 : Items.Select((item, index) => MeasureText(item, EffectiveFontSize).Width + (LockedItems.Contains(index) ? EffectiveFontSize : 0)).Max() + 2 * ArrowWidth;
    }

    protected override float MeasureValueHeight(float width)
    {
        if (SelectedIndex < 0)
        {
            return 0;
        }

        float textWidth = width - 2 * GetArrowWidth(width) - (LockedItems.Contains(SelectedIndex) ? EffectiveFontSize : 0);
        return Math.Max(ArrowWidth, MeasureText(Items[SelectedIndex], EffectiveFontSize, textWidth).Height);
    }

    private float GetArrowWidth(float valueWidth) => Math.Min(ArrowWidth, valueWidth / 4);

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        DrawLabel(canvas, theme);
        UiRect values = ValueBounds;
        if (Items.Count == 0 || values.IsEmpty)
        {
            return;
        }

        if (ContentMeasured)
        {
            float fontSize = FontSize > 0 ? FontSize : theme.FontSize;
            float arrow = GetArrowWidth(values.Width);
            UiColor text = Enabled && !ReadOnly ? theme.Foreground : theme.Muted;
            float lockWidth = LockedItems.Contains(SelectedIndex) ? Math.Min(fontSize, values.Width - 2 * arrow) : 0;
            UiRect option = new(values.X + arrow, values.Y, values.Width - 2 * arrow - lockWidth, values.Height);
            DrawMeasuredValue(canvas, Items[SelectedIndex], fontSize, option, text);
            if (lockWidth > 0)
            {
                UiLockGlyph.Draw(canvas, new UiRect(option.Right, option.Y, lockWidth, option.Height));
            }
            DrawArrow(canvas, values.X + arrow / 2, values.Y + values.Height / 2, -1, SelectedIndex > 0 ? text : theme.Muted);
            DrawArrow(canvas, values.Right - arrow / 2, values.Y + values.Height / 2, 1, SelectedIndex < Items.Count - 1 ? text : theme.Muted);
            return;
        }

        float gap = Math.Clamp(OptionGap, 0, values.Width / Math.Max(1, Items.Count - 1));
        float width = Math.Max(0, values.Width - gap * (Items.Count - 1)) / Items.Count;
        _showSingleChoice = Items.Count > MaxVisibleItems;
        if (!_showSingleChoice && Items.Count > 1)
        {
            try
            {
                float fontSize = FontSize > 0 ? FontSize : theme.FontSize;
                for (int index = 0; index < Items.Count; index++)
                {
                    float decorationWidth = LockedItems.Contains(index) ? fontSize : 0;
                    if (canvas.MeasureText(Items[index], fontSize, float.PositiveInfinity).Width + decorationWidth > width)
                    {
                        _showSingleChoice = true;
                        break;
                    }
                }
            }
            catch (NotSupportedException)
            {
                // Measurement is optional for renderer-neutral canvases.
            }
        }
        if (_showSingleChoice)
        {
            float inset = Math.Min(20, values.Width / 4);
            UiRect option = new(values.X + inset, values.Y, Math.Max(0, values.Width - inset * 2), values.Height);
            DrawDecoratedText(canvas, Items[SelectedIndex], FontSize > 0 ? FontSize : theme.FontSize, option, theme.Foreground, LockedItems.Contains(SelectedIndex));
            DrawArrow(canvas, values.X + inset / 2, values.Y + values.Height / 2, -1, Enabled && !ReadOnly && SelectedIndex > 0 ? theme.Foreground : theme.Muted);
            DrawArrow(canvas, values.Right - inset / 2, values.Y + values.Height / 2, 1, Enabled && !ReadOnly && SelectedIndex < Items.Count - 1 ? theme.Foreground : theme.Muted);
            return;
        }

        for (int index = 0; index < Items.Count; index++)
        {
            UiRect option = new(values.X + index * (width + gap), values.Y, width, values.Height);
            DrawDecoratedText(canvas, Items[index], FontSize > 0 ? FontSize : theme.FontSize, option, index == SelectedIndex ? theme.Foreground : theme.Muted, LockedItems.Contains(index));
        }
    }

    public override bool Key(UiKey key)
    {
        if (!Enabled || ReadOnly || Items.Count == 0 || key is not (UiKey.Left or UiKey.Right or UiKey.Confirm))
        {
            return false;
        }

        int selected = key == UiKey.Confirm ? (SelectedIndex + 1) % Items.Count : SelectedIndex + (key == UiKey.Left ? -1 : 1);
        SetSelection(selected);
        return true;
    }

    public override void Pointer(float x, float y)
    {
        UiRect values = ValueBounds;
        if (!Enabled || ReadOnly || Items.Count == 0 || !values.Contains(x, y))
        {
            return;
        }

        if (ContentMeasured)
        {
            float arrow = GetArrowWidth(values.Width);
            if (x < values.X + arrow)
            {
                SetSelection(SelectedIndex - 1);
            }
            else if (x >= values.Right - arrow)
            {
                SetSelection(SelectedIndex + 1);
            }
        }
        else if (Items.Count > MaxVisibleItems || _showSingleChoice)
        {
            SetSelection(SelectedIndex + (x < values.X + values.Width / 2 ? -1 : 1));
        }
        else
        {
            SetSelection((int)((x - values.X) / values.Width * Items.Count));
        }
    }

    private static void DrawArrow(IUiCanvas canvas, float x, float y, int direction, UiColor color)
    {
        canvas.Line(x - direction * 2, y - 3, x + direction * 2, y, color, 1);
        canvas.Line(x + direction * 2, y, x - direction * 2, y + 3, color, 1);
    }

    private void SetSelection(int selected)
    {
        int previous = SelectedIndex;
        SelectedIndex = selected;
        if (previous != SelectedIndex)
        {
            SelectionChanged?.Invoke(SelectedIndex);
        }
    }
}

/// <summary>A compact Boolean setting with a switch position and a caller-supplied state label.</summary>
public sealed class UiToggleSettingRow : UiSettingRow
{
    public UiToggleSettingRow()
    {
        ContentMeasured = true;
    }

    public string OffText { get; set; } = string.Empty;
    public string OnText { get; set; } = string.Empty;
    public bool Value { get; set; }
    public bool ReadOnly { get; set; }
    public bool ToggleFromLabel { get; set; }
    public Action<bool>? ValueChanged { get; set; }
    private float SwitchWidth => Math.Max(32, EffectiveFontSize * 2);
    private bool HasStateText => OnText.Length > 0 || OffText.Length > 0;
    private string StateText => Value ? OnText : OffText;

    protected override float MeasureValueWidth()
    {
        return HasStateText ? SwitchWidth + 8 + Math.Max(MeasureText(OffText, EffectiveFontSize).Width, MeasureText(OnText, EffectiveFontSize).Width) : SwitchWidth;
    }

    protected override float MeasureValueHeight(float width)
    {
        return Math.Max(SwitchWidth / 2, MeasureText(StateText, EffectiveFontSize, width - GetSwitchWidth(width) - 8).Height);
    }

    private float GetSwitchWidth(float valueWidth) => Math.Min(SwitchWidth, HasStateText ? valueWidth / 2 : valueWidth);

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        DrawLabel(canvas, theme);
        UiRect values = ValueBounds;
        if (values.IsEmpty)
        {
            return;
        }

        float width = GetSwitchWidth(values.Width);
        float height = Math.Min(width / 2, values.Height);
        UiRect track = new(values.Right - width, values.Y + (values.Height - height) / 2, width, height);
        UiColor color = Enabled && !ReadOnly ? theme.Foreground : theme.Muted;
        canvas.Fill(track, theme.BorderDark);
        canvas.Fill(track.Inset(1), Value ? theme.Highlight : theme.BorderLight);
        float thumbSize = Math.Max(0, height - 4);
        float thumbX = Value ? track.Right - thumbSize - 2 : track.X + 2;
        canvas.Fill(new UiRect(thumbX, track.Y + 2, thumbSize, thumbSize), Value ? color : theme.BorderDark);

        UiRect text = new(values.X, values.Y, Math.Max(0, values.Width - width - 8), values.Height);
        DrawMeasuredValue(canvas, StateText, FontSize > 0 ? FontSize : theme.FontSize, text, color);
    }

    public override bool Key(UiKey key)
    {
        if (!Enabled || ReadOnly || key is not (UiKey.Confirm or UiKey.Left or UiKey.Right))
        {
            return false;
        }

        SetValue(key == UiKey.Right || key == UiKey.Confirm && !Value);
        return true;
    }

    public override void Pointer(float x, float y)
    {
        if (Enabled && !ReadOnly && (ToggleFromLabel ? Bounds : ValueBounds).Contains(x, y))
        {
            SetValue(!Value);
        }
    }

    private void SetValue(bool value)
    {
        if (Value != value)
        {
            Value = value;
            ValueChanged?.Invoke(value);
        }
    }
}

/// <summary>An inline stepped slider with a beveled purple bar and a persistent numeric value.</summary>
public sealed class UiNumericSlider : UiSlider
{
    /// <summary>Keeps focus and the numeric value visible while rejecting value changes.</summary>
    public bool ReadOnly { get; set; }
    public override bool CanAdjust => !ReadOnly && base.CanAdjust;
    public float ValueWidth { get; set; } = 40;
    public float ValueGap { get; set; } = 8;
    public float TrackHeight { get; set; } = 10;
    public string ValueFormat { get; set; } = "0";
    public float ForcedMinimum { get; set; }
    public string Caption { get; set; } = string.Empty;

    private float CaptionHeight => string.IsNullOrEmpty(Caption) ? 0 : (FontSize > 0 ? FontSize : 16) * 0.65f;
    private float DisplayValue => Math.Max(Value, Math.Clamp(ForcedMinimum, Min, Max));
    private string DisplayText => DisplayValue.ToString(ValueFormat, CultureInfo.InvariantCulture);

    private float MeasureNumberWidth()
    {
        return Math.Max(ValueWidth, Math.Max(MeasureText(Min.ToString(ValueFormat, CultureInfo.InvariantCulture), EffectiveFontSize).Width,
            Math.Max(MeasureText(Max.ToString(ValueFormat, CultureInfo.InvariantCulture), EffectiveFontSize).Width, MeasureText(DisplayText, EffectiveFontSize).Width)));
    }

    protected override float MeasureValueWidth() => Math.Max(EffectiveFontSize * 4 + MeasureNumberWidth() + Math.Max(0, ValueGap), MeasureText(Caption, CaptionHeight).Width);
    protected override float MeasureValueHeight(float width) => Math.Max(TrackHeight, MeasureText(DisplayText, EffectiveFontSize, Math.Min(width, MeasureNumberWidth())).Height) + CaptionHeight;

    private UiRect NumberBounds
    {
        get
        {
            UiRect values = ValueBounds;
            float width = Math.Clamp(ContentMeasured ? MeasureNumberWidth() : ValueWidth, 0, values.Width);
            return new UiRect(values.Right - width, values.Y, width, Math.Max(0, values.Height - CaptionHeight));
        }
    }

    protected override UiRect Track
    {
        get
        {
            UiRect values = ValueBounds;
            float availableHeight = Math.Max(0, values.Height - CaptionHeight);
            float height = Math.Clamp(TrackHeight, 0, availableHeight);
            return new UiRect(values.X, values.Y + (availableHeight - height) / 2, Math.Max(0, values.Width - NumberBounds.Width - Math.Max(0, ValueGap)), height);
        }
    }

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        DrawLabel(canvas, theme);
        UiRect track = Track;
        if (!track.IsEmpty)
        {
            float minimumRatio = Max == Min ? 0 : (Math.Clamp(ForcedMinimum, Min, Max) - Min) / (Max - Min);
            theme.NumericSlider(canvas, track, Max == Min ? 0 : (DisplayValue - Min) / (Max - Min), Enabled, minimumRatio);
        }

        UiColor valueColor = !Enabled ? theme.Muted : ForcedMinimum > Min && Value <= ForcedMinimum ? theme.SliderMarker : theme.Foreground;
        if (ContentMeasured)
        {
            DrawMeasuredValue(canvas, DisplayText, FontSize > 0 ? FontSize : theme.FontSize, NumberBounds, valueColor);
        }
        else
        {
            canvas.Text(DisplayText, FontSize > 0 ? FontSize : theme.FontSize, NumberBounds, valueColor, UiAlignment.Center, UiTextFlow.SingleLine);
        }
        if (!string.IsNullOrEmpty(Caption))
        {
            UiRect captionBounds = new(ValueBounds.X, ValueBounds.Bottom - CaptionHeight, ValueBounds.Width, CaptionHeight);
            canvas.Text(Caption, CaptionHeight, captionBounds, Enabled ? theme.Foreground : theme.Muted, UiAlignment.Center, UiTextFlow.SingleLine);
        }
    }

    protected override void DrawPointer(IUiCanvas canvas, UiTheme theme)
    {
        theme.PointerBefore(canvas, LabelBounds.X, Bounds.Y + (Bounds.Height - PointerSize) / 2, PointerSize);
    }

    public override void Pointer(float x, float y)
    {
        if (!ReadOnly && ValueBounds.Contains(x, y) && x < Track.Right)
        {
            base.Pointer(x, y);
        }
    }
}
