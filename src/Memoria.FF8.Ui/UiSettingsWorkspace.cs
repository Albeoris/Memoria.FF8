namespace Memoria.FF8.Ui;

/// <summary>Arranges settings with persistent action slots and modal drawers for compact panes.</summary>
public sealed class UiSettingsWorkspace : UiElement
{
    private const float MaximumWidth = 1600;
    private const float Gap = 12;
    private const float NavigationWidth = 216;
    private const float InspectorWidth = 310;
    private const float MinimumContentWidth = 470;
    private const float MinimumActionHeight = 44;
    private readonly Slot _header = new();
    private readonly Slot _navigation = new();
    private readonly Slot _content = new();
    private readonly Slot _inspector = new();
    private readonly Slot _footer = new();
    private Slot? _drawer;
    private float _textScale = 1;

    public UiSettingsWorkspace()
    {
        Children.Add(_header);
        Children.Add(_navigation);
        Children.Add(_content);
        Children.Add(_inspector);
        Children.Add(_footer);
    }

    public UiElement Header { get => _header.Content; init => _header.Content = value; }
    public UiElement Navigation { get => _navigation.Content; init => _navigation.Content = value; }
    public UiElement Content { get => _content.Content; init => _content.Content = value; }
    public UiElement Inspector { get => _inspector.Content; init => _inspector.Content = value; }
    public UiElement Footer { get => _footer.Content; init => _footer.Content = value; }
    public float InspectorFraction { get; init; } = 0.27f;

    /// <summary>The effective text scale, including the user-selected font size.</summary>
    public float TextScale
    {
        get => _textScale;
        set
        {
            if (!float.IsFinite(value) || value <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            _textScale = value;
        }
    }

    public bool NavigationOpen { get; set; }
    public bool InspectorOpen { get; set; }
    public bool CompactNavigation { get; private set; }
    public bool CompactInspector { get; private set; }
    public Action<bool, bool>? CompactLayoutChanged { get; set; }
    internal bool IsDrawerOpen => _drawer != null;

    public override void Arrange(UiRect bounds)
    {
        Bounds = bounds;
        UiRect workspace = CenteredBounds(bounds);
        float width = workspace.Width;
        float left = workspace.X;
        float scale = Math.Max(1, TextScale);
        float bothPanesWidth = (MinimumContentWidth + NavigationWidth + InspectorWidth) * scale + Gap * 2;
        float inspectorAndContentWidth = (MinimumContentWidth + InspectorWidth) * scale + Gap;
        float navigationAndContentWidth = (MinimumContentWidth + NavigationWidth) * scale + Gap;
        CompactNavigation = _navigation.Content.Visible && width < (_inspector.Content.Visible ? bothPanesWidth : navigationAndContentWidth);
        CompactInspector = _inspector.Content.Visible && width < inspectorAndContentWidth;
        CompactLayoutChanged?.Invoke(CompactNavigation, CompactInspector);
        _drawer = CompactNavigation && NavigationOpen ? _navigation : CompactInspector && InspectorOpen ? _inspector : null;

        float height = Math.Max(0, bounds.Height);
        float headerHeight = MeasureActions(_header, width, height, scale);
        float footerHeight = MeasureActions(_footer, width, height, scale);
        float actionHeight = headerHeight + footerHeight;
        if (actionHeight > height)
        {
            headerHeight *= height / actionHeight;
            footerHeight = height - headerHeight;
        }

        ArrangeSlot(_header, new UiRect(left, bounds.Y, width, headerHeight));
        ArrangeSlot(_footer, new UiRect(left, bounds.Bottom - footerHeight, width, footerHeight));
        float bodyHeight = Math.Max(0, height - headerHeight - footerHeight);
        float headerGap = headerHeight > 0 ? Math.Min(Gap, bodyHeight / 2) : 0;
        float footerGap = footerHeight > 0 ? Math.Min(Gap, bodyHeight / 2) : 0;
        UiRect body = new(left, bounds.Y + headerHeight + headerGap, width, bodyHeight - headerGap - footerGap);

        float navigationWidth = _navigation.Content.Visible && !CompactNavigation ? NavigationWidth * scale : 0;
        float availableInspectorWidth = width - MinimumContentWidth * scale - Gap - (navigationWidth > 0 ? navigationWidth + Gap : 0);
        float inspectorWidth = _inspector.Content.Visible && !CompactInspector ? Math.Clamp(width * InspectorFraction, InspectorWidth * scale, Math.Max(InspectorWidth * scale, availableInspectorWidth)) : 0;
        float contentLeft = body.X + (navigationWidth > 0 ? navigationWidth + Gap : 0);
        float contentRight = body.Right - (inspectorWidth > 0 ? inspectorWidth + Gap : 0);
        ArrangeSlot(_content, new UiRect(contentLeft, body.Y, Math.Max(0, contentRight - contentLeft), body.Height));
        float navigationSlotWidth = _drawer == _navigation ? Math.Min(width, 350 * scale) : navigationWidth;
        float inspectorSlotWidth = _drawer == _inspector ? Math.Min(width, 540 * scale) : inspectorWidth;
        ArrangeSlot(_navigation, new UiRect(body.X, body.Y, navigationSlotWidth, body.Height));
        ArrangeSlot(_inspector, new UiRect(body.Right - inspectorSlotWidth, body.Y, inspectorSlotWidth, body.Height));
    }

    /// <summary>Centers a settings surface without stretching its reading width across ultrawide displays.</summary>
    public static UiRect CenteredBounds(UiRect bounds)
    {
        float width = Math.Clamp(bounds.Width, 0, MaximumWidth);
        return new UiRect(bounds.X + (bounds.Width - width) / 2, bounds.Y, width, bounds.Height);
    }

    private static float MeasureActions(Slot slot, float width, float height, float scale)
    {
        if (!slot.Content.Visible)
        {
            return 0;
        }

        float desired = slot.Measure(new UiSize(width, height)).Height;
        return slot.Content.Height.HasValue ? desired : Math.Min(height, Math.Max(MinimumActionHeight * scale, desired));
    }

    private void ArrangeSlot(Slot slot, UiRect bounds)
    {
        slot.Visible = slot.Content.Visible && !bounds.IsEmpty;
        slot.Enabled = _drawer == null || _drawer == slot;
        slot.Arrange(bounds);
    }

    public override void Draw(IUiCanvas canvas, UiTheme theme)
    {
        if (_drawer == null)
        {
            base.Draw(canvas, theme);
            return;
        }

        if (!Visible || Bounds.IsEmpty)
        {
            return;
        }

        canvas.PushClip(Bounds);
        try
        {
            foreach (UiElement child in Children)
            {
                if (child != _drawer)
                {
                    child.Draw(canvas, theme);
                }
            }
            canvas.Fill(Bounds, theme.BorderDark with { A = 192 });
            theme.Panel(canvas, _drawer.Bounds);
            _drawer.Draw(canvas, theme);
        }
        finally
        {
            canvas.PopClip();
        }
    }

    internal override void DrawAdornments(IUiCanvas canvas, UiTheme theme)
    {
        if (_drawer == null)
        {
            base.DrawAdornments(canvas, theme);
            return;
        }

        if (!Visible || _drawer.Bounds.IsEmpty)
        {
            return;
        }

        canvas.PushClip(_drawer.Bounds);
        try
        {
            _drawer.DrawAdornments(canvas, theme);
        }
        finally
        {
            canvas.PopClip();
        }
    }

    public override UiElement? HitTest(float x, float y)
    {
        if (_drawer == null)
        {
            return base.HitTest(x, y);
        }

        return Visible && Enabled && Bounds.Contains(x, y) ? _drawer.HitTest(x, y) ?? this : null;
    }

    private sealed class Slot : UiElement
    {
        public UiElement Content
        {
            get => Children[0];
            set => Children[0] = value ?? throw new ArgumentNullException(nameof(value));
        }

        public Slot()
        {
            Children.Add(new UiElement { Visible = false });
        }
    }
}
