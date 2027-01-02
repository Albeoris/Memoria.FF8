namespace Memoria.FF8.Ui;

public class UiElement
{
    public UiRect Bounds { get; protected set; }
    public string? Id { get; set; }
    public IList<UiElement> Children { get; } = new List<UiElement>();
    public bool Visible { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public bool Focusable { get; set; }
    public bool IsFocused { get; internal set; }
    public Action<bool>? FocusChanged { get; set; }
    public UiThickness Margin { get; set; }
    public UiAlignment HorizontalAlignment { get; set; } = UiAlignment.Stretch;
    public UiAlignment VerticalAlignment { get; set; } = UiAlignment.Stretch;
    public float? Width { get; set; }
    public float? Height { get; set; }
    public int GridRow { get; set; }
    public int GridColumn { get; set; }
    public int GridRowSpan { get; set; } = 1;
    public int GridColumnSpan { get; set; } = 1;
    public UiAnchors Anchors { get; set; } = UiAnchors.Full;

    public virtual UiSize Measure(UiSize available)
    {
        float width = 0;
        float height = 0;
        foreach (UiElement child in Children.Where(child => child.Visible))
        {
            UiSize desired = UiLayout.MeasureOuter(child, available);
            width = Math.Max(width, desired.Width);
            height = Math.Max(height, desired.Height);
        }

        return ResolveDesiredSize(width, height, available);
    }

    protected UiSize ResolveDesiredSize(float width, float height, UiSize available)
    {
        return new UiSize(Math.Clamp(Width ?? width, 0, Math.Max(0, available.Width)), Math.Clamp(Height ?? height, 0, Math.Max(0, available.Height)));
    }

    public virtual void Arrange(UiRect bounds)
    {
        Bounds = bounds;
        foreach (UiElement child in Children)
        {
            UiLayout.ArrangeChild(child, bounds);
        }
    }

    public virtual void Draw(IUiCanvas canvas, UiTheme theme)
    {
        if (!Visible || Bounds.IsEmpty)
        {
            return;
        }

        canvas.PushClip(Bounds);
        try
        {
            if (this is UiSettingRow row)
            {
                theme.RowSeparator(canvas, Bounds);
                if ((row.ContentMeasured || theme.AlwaysHighlightSelection) && IsFocused && Enabled)
                {
                    theme.Selection(canvas, Bounds.Inset(1));
                }
            }
            DrawSelf(canvas, theme);
            foreach (UiElement child in Children)
            {
                child.Draw(canvas, theme);
            }
        }
        finally
        {
            canvas.PopClip();
        }
    }

    protected virtual void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
    }

    internal virtual void DrawAdornments(IUiCanvas canvas, UiTheme theme)
    {
        if (!Visible || Bounds.IsEmpty)
        {
            return;
        }

        foreach (UiElement child in Children)
        {
            child.DrawAdornments(canvas, theme);
        }
        if (IsFocused && Enabled)
        {
            DrawPointer(canvas, theme);
        }
    }

    protected virtual void DrawPointer(IUiCanvas canvas, UiTheme theme)
    {
    }

    public virtual UiElement? HitTest(float x, float y)
    {
        if (!Visible || !Enabled || !Bounds.Contains(x, y))
        {
            return null;
        }

        for (int index = Children.Count - 1; index >= 0; index--)
        {
            UiElement? hit = Children[index].HitTest(x, y);
            if (hit != null)
            {
                return hit;
            }
        }

        return this;
    }

    /// <summary>Pointer movement without activation.</summary>
    public virtual void PointerHover(float x, float y)
    {
    }

    public virtual bool Key(UiKey key)
    {
        return false;
    }

    /// <summary>Lets a navigation container reveal or constrain the next focused descendant.</summary>
    public virtual bool TryNavigate(UiElement origin, UiKey key, out UiElement? target)
    {
        target = null;
        return false;
    }

    public virtual void Pointer(float x, float y)
    {
    }
}

public sealed class UiPanel : UiElement
{
    public string? Caption { get; set; }
    public bool DrawBackground { get; set; } = true;
    /// <summary>Draws the native caption and one divider even when the parent supplies the panel surface.</summary>
    public bool CaptionWithDivider { get; set; }
    public UiThickness Padding { get; set; }
    public float CaptionHeight { get; set; } = 32;
    public float CaptionFontSize { get; set; } = UiTheme.DefaultCaptionFontSize;
    /// <summary>Draws the caption on the border without reserving space inside the panel.</summary>
    public bool OverlayCaption { get; set; }
    internal float ThemeCaptionHeight { get; set; }
    public float ContentCaptionHeight => Math.Max(Math.Max(0, CaptionHeight), ThemeCaptionHeight);
    private float CaptionInset => OverlayCaption || string.IsNullOrEmpty(Caption) ? 0 : ContentCaptionHeight;

    public override UiSize Measure(UiSize available)
    {
        float caption = CaptionInset;
        UiSize inner = new(Math.Max(0, available.Width - Padding.Horizontal), Math.Max(0, available.Height - Padding.Vertical - caption));
        UiSize content = base.Measure(inner);
        return ResolveDesiredSize(content.Width + Padding.Horizontal, content.Height + Padding.Vertical + caption, available);
    }

    public override void Arrange(UiRect bounds)
    {
        Bounds = bounds;
        UiRect content = UiLayout.Inset(bounds, Padding);
        float caption = Math.Min(content.Height, CaptionInset);
        content = new UiRect(content.X, content.Y + caption, content.Width, content.Height - caption);
        foreach (UiElement child in Children)
        {
            UiLayout.ArrangeChild(child, content);
        }
    }

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        if (DrawBackground)
        {
            theme.Panel(canvas, Bounds);
        }
    }

    internal override void DrawAdornments(IUiCanvas canvas, UiTheme theme)
    {
        if (!Visible || Bounds.IsEmpty)
        {
            return;
        }

        if (CaptionWithDivider)
        {
            theme.CaptionWithDivider(canvas, Bounds, Caption, CaptionFontSize);
        }
        else if (DrawBackground)
        {
            theme.Caption(canvas, Bounds, Caption, CaptionFontSize);
        }
        base.DrawAdornments(canvas, theme);
    }
}

public sealed class UiLabel : UiElement
{
    internal IUiCanvas? MeasurementCanvas { get; set; }
    public string Text { get; set; } = string.Empty;
    public float FontSize { get; set; } = 16;
    public bool Muted { get; set; }
    public UiColor? Color { get; set; }
    public UiAlignment VerticalTextAlignment { get; set; } = UiAlignment.Start;
    public UiTextFlow TextFlow { get; set; } = UiTextFlow.Auto;
    /// <summary>Uses the largest wrapped font that fits the allocated window, up to FontSize.</summary>
    public bool FitTextToBounds { get; set; }

    public override UiSize Measure(UiSize available)
    {
        float width = TextFlow == UiTextFlow.SingleLine ? float.PositiveInfinity : Math.Min(Width ?? available.Width, available.Width);
        UiSize measured = MeasureText(MeasurementCanvas, Text, FontSize, width, TextFlow == UiTextFlow.Wrap);
        return ResolveDesiredSize(measured.Width, measured.Height, available);
    }

    /// <summary>Measures one normal font line independently of this label's text and wrapping.</summary>
    public float MeasureLineHeight()
    {
        return MeasurementCanvas is null ? FontSize * 1.5f : MeasureText(MeasurementCanvas, "Mg", FontSize, float.PositiveInfinity, false).Height;
    }

    internal static UiSize MeasureText(IUiCanvas? canvas, string text, float fontSize, float width, bool wrap)
    {
        if (canvas != null)
        {
            try
            {
                return canvas.MeasureText(text, fontSize, width);
            }
            catch (NotSupportedException)
            {
                // Renderer-neutral canvases may omit glyph measurement.
            }
        }
        return EstimateTextSize(text, fontSize, width, wrap);
    }

    private static UiSize EstimateTextSize(string text, float fontSize, float width, bool wrap)
    {
        string[] lines = text.Split('\n');
        float lineWidth = lines.Max(line => line.Length) * fontSize * 0.6f;
        float lineCount = lines.Length;
        if (wrap && width > 0)
        {
            lineCount = lines.Sum(line => Math.Max(1, MathF.Ceiling(line.Length * fontSize * 0.6f / width)));
        }

        return new UiSize(lineWidth, lineCount * fontSize * 1.5f);
    }

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        UiColor color = Muted || !Enabled ? theme.Muted : Color ?? theme.Foreground;
        float size = FitTextToBounds && TextFlow == UiTextFlow.Wrap ? UiTextFit.FontSize(canvas, Text, FontSize, Bounds) : FontSize;
        if (FitTextToBounds && TextFlow == UiTextFlow.Wrap && size <= 0)
        {
            return;
        }
        if (TextFlow != UiTextFlow.Auto)
        {
            canvas.Text(Text, size, Bounds, color, VerticalTextAlignment, TextFlow);
        }
        else if (VerticalTextAlignment == UiAlignment.Start)
        {
            canvas.Text(Text, size, Bounds, color);
        }
        else
        {
            canvas.Text(Text, size, Bounds, color, VerticalTextAlignment);
        }
    }
}

public sealed class UiButton : UiElement
{
    public UiButton()
    {
        Focusable = true;
    }

    public string Text { get; set; } = string.Empty;
    public Action? Click { get; set; }
    public Action? Hover { get; set; }
    public bool DrawBackground { get; set; } = true;
    public bool HighlightSelection { get; set; } = true;
    public bool SuppressSelection { get; set; }
    public float TextInset { get; set; } = 24;
    public float FontSize { get; set; }
    public UiColor? TextAccent { get; set; }
    public float PointerSize { get; set; } = 10;
    /// <summary>Wrap gives localized commands a measured width and height.</summary>
    public UiTextFlow TextFlow { get; set; } = UiTextFlow.SingleLine;
    internal IUiCanvas? MeasurementCanvas { get; set; }
    internal float ThemeFontSize { get; set; } = 16;

    public override UiSize Measure(UiSize available)
    {
        if (TextFlow == UiTextFlow.Wrap)
        {
            float fontSize = FontSize > 0 ? FontSize : ThemeFontSize;
            float inset = TextInset + 8;
            float textWidth = Math.Max(0, Math.Min(Width ?? available.Width, available.Width) - inset);
            UiSize text = UiLabel.MeasureText(MeasurementCanvas, Text, fontSize, textWidth, true);
            return ResolveDesiredSize(Math.Max(80, text.Width + inset), Math.Max(40, text.Height + Math.Max(12, fontSize / 3)), available);
        }

        return ResolveDesiredSize(Math.Max(80, Text.Length * 10 + 32), 40, available);
    }

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        if (DrawBackground)
        {
            theme.Panel(canvas, Bounds);
        }
        if (IsFocused && Enabled && !SuppressSelection && (HighlightSelection || theme.AlwaysHighlightSelection))
        {
            theme.Selection(canvas, Bounds.Inset(3));
        }

        UiColor color = Enabled ? TextAccent is { } accent ? theme.ReadableAccent(accent) : theme.Foreground : theme.Muted;
        canvas.Text(Text, FontSize > 0 ? FontSize : theme.FontSize, new UiRect(Bounds.X + TextInset, Bounds.Y, Math.Max(0, Bounds.Width - TextInset - 8), Bounds.Height), color, UiAlignment.Center, TextFlow);
    }

    protected override void DrawPointer(IUiCanvas canvas, UiTheme theme)
    {
        float contentLeft = Children.Where(child => child.Visible).Select(child => child.Bounds.X).DefaultIfEmpty(Bounds.X + TextInset).Min();
        if (!string.IsNullOrEmpty(Text))
        {
            contentLeft = Math.Min(contentLeft, Bounds.X + TextInset);
        }
        theme.PointerBefore(canvas, contentLeft, Bounds.Y + (Bounds.Height - PointerSize) / 2, PointerSize);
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
            Click?.Invoke();
        }
    }

    public override void PointerHover(float x, float y)
    {
        if (Enabled && Bounds.Contains(x, y))
        {
            Hover?.Invoke();
        }
    }
}
