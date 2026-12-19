namespace Memoria.FF8.Ui;

/// <summary>Controls whether a design space is letterboxed or expanded to the viewport with uniform scaling.</summary>
public enum UiViewportMode
{
    Fit,
    Expand
}

/// <summary>Owns focus, input routing and a uniformly scaled design coordinate space.</summary>
public sealed class UiView
{
    private bool _pointerPressed;
    private bool _hasPointerPosition;
    private float _pointerX;
    private float _pointerY;
    private float _viewportWidth;
    private float _viewportHeight;
    private float _designWidth;
    private float _designHeight;
    private bool _layoutDirty = true;
    private UiViewportMode _viewportMode;
    private UiElement? _focusedElement;
    private bool _revealFocusedElement = true;

    public UiView(UiElement root)
    {
        Root = root ?? throw new ArgumentNullException(nameof(root));
    }

    public UiElement Root { get; }
    public float ViewportWidth => _viewportWidth;
    public float ViewportHeight => _viewportHeight;
    public float DesignWidth
    {
        get => _designWidth;
        set
        {
            _designWidth = value;
            InvalidateLayout();
        }
    }

    public float DesignHeight
    {
        get => _designHeight;
        set
        {
            _designHeight = value;
            InvalidateLayout();
        }
    }
    public UiViewportMode ViewportMode
    {
        get => _viewportMode;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            if (_viewportMode != value)
            {
                _viewportMode = value;
                InvalidateLayout();
            }
        }
    }

    public Action? Cancel { get; set; }
    public UiElement? FocusedElement
    {
        get
        {
            EnsureLayout();
            EnsureFocus();
            return _focusedElement;
        }
    }

    public void Resize(float width, float height)
    {
        if (!float.IsFinite(width) || !float.IsFinite(height) || width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Viewport dimensions must be finite and positive.");
        }

        if (_viewportWidth != width || _viewportHeight != height)
        {
            _viewportWidth = width;
            _viewportHeight = height;
            InvalidateLayout();
        }

        EnsureLayout();
    }

    public void InvalidateLayout()
    {
        _layoutDirty = true;
    }

    private void EnsureLayout()
    {
        if (!_layoutDirty || _viewportWidth <= 0 || _viewportHeight <= 0)
        {
            return;
        }

        Root.Arrange(LayoutBounds());
        _layoutDirty = false;
    }

    public void Draw(IUiCanvas canvas, UiTheme theme)
    {
        if (BindThemeMetrics(Root, theme))
        {
            InvalidateLayout();
        }
        EnsureLayout();
        EnsureFocus();
        GetTransform(out float scale, out float offsetX, out float offsetY);
        IUiCanvas transformed = TransformCanvas(canvas, scale, offsetX, offsetY);
        if (theme.FontFamily is { } fontFamily)
        {
            transformed = ReferenceEquals(transformed, canvas) ? UiFontCanvas.For(canvas, fontFamily) : new UiFontCanvas(transformed, fontFamily);
        }
        if (BindTextMeasurements(Root, transformed, theme) && _viewportWidth > 0 && _viewportHeight > 0)
        {
            UiRect previousFocusBounds = _focusedElement?.Bounds ?? default;
            Root.Arrange(LayoutBounds());
            if (_revealFocusedElement && _focusedElement is { } focused && focused.Bounds != previousFocusBounds)
            {
                RevealScrollAncestors(Root, focused, measuredOnly: true);
            }
        }
        Root.Draw(transformed, theme);
        // Frame captions and selection pointers can extend beyond the panels' content clips.
        canvas.PushClip(new UiRect(0, 0, _viewportWidth, _viewportHeight));
        try
        {
            Root.DrawAdornments(transformed, theme);
        }
        finally
        {
            canvas.PopClip();
        }
    }

    /// <summary>Maps logical drawing coordinates to an output rectangle using uniform scale and translation.</summary>
    public static IUiCanvas TransformCanvas(IUiCanvas canvas, float scale, float offsetX, float offsetY)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (!float.IsFinite(scale) || scale <= 0 || !float.IsFinite(offsetX) || !float.IsFinite(offsetY))
        {
            throw new ArgumentOutOfRangeException(nameof(scale), "Canvas scale must be positive and the mapping must be finite.");
        }
        return scale == 1 && offsetX == 0 && offsetY == 0 ? canvas : new ScaledCanvas(canvas, scale, offsetX, offsetY);
    }

    private static bool BindThemeMetrics(UiElement element, UiTheme theme)
    {
        bool changed = false;
        if (element is UiList list && list.ThemeRowSpacing != theme.RowSpacing)
        {
            list.ThemeRowSpacing = theme.RowSpacing;
            changed = true;
        }
        if (element is UiSettingRow row && row.ThemeRowSpacing != theme.RowSpacing)
        {
            row.ThemeRowSpacing = theme.RowSpacing;
            changed = true;
        }
        if (element is UiPanel panel)
        {
            float required = (panel.DrawBackground || panel.CaptionWithDivider) && !panel.OverlayCaption && !string.IsNullOrEmpty(panel.Caption) ? theme.CaptionContentHeight(panel.CaptionFontSize) : 0;
            if (panel.ThemeCaptionHeight != required)
            {
                panel.ThemeCaptionHeight = required;
                changed = true;
            }
        }
        foreach (UiElement child in element.Children)
        {
            changed |= BindThemeMetrics(child, theme);
        }
        return changed;
    }

    private static bool BindTextMeasurements(UiElement element, IUiCanvas canvas, UiTheme theme)
    {
        bool measured = false;
        if (element is UiLabel label)
        {
            label.MeasurementCanvas = canvas;
            measured = true;
        }
        if (element is UiSettingRow { ContentMeasured: true } row)
        {
            row.MeasurementCanvas = canvas;
            row.ThemeFontSize = theme.FontSize;
            measured = true;
        }
        if (element is UiButton { TextFlow: UiTextFlow.Wrap } button)
        {
            button.MeasurementCanvas = canvas;
            button.ThemeFontSize = theme.FontSize;
            measured = true;
        }
        foreach (UiElement child in element.Children)
        {
            measured |= BindTextMeasurements(child, canvas, theme);
        }
        return measured;
    }

    public bool Focus(UiElement? element) => Focus(element, reveal: true);

    /// <summary>Focuses a control. Set reveal to false when restoring a saved scroll position.</summary>
    public bool Focus(UiElement? element, bool reveal)
    {
        EnsureLayout();
        if (element != null && !FocusableElements().Contains(element))
        {
            return false;
        }

        SetFocus(element, reveal);
        return true;
    }

    public bool Key(UiKey key)
    {
        EnsureLayout();
        EnsureFocus();
        if (key == UiKey.Cancel)
        {
            Cancel?.Invoke();
            return Cancel != null;
        }

        if (key != UiKey.Tab && _focusedElement?.Key(key) == true)
        {
            return true;
        }

        if (key is UiKey.PageUp or UiKey.PageDown && _focusedElement is { } origin)
        {
            List<UiElement> ancestors = [];
            FindAncestors(Root, origin, ancestors);
            return ancestors.OfType<UiScrollPanel>().Reverse().Any(scroll => scroll.MeasureContent && scroll.Key(key));
        }

        if (key is UiKey.Up or UiKey.Down or UiKey.Left or UiKey.Right)
        {
            return MoveFocus(key);
        }
        if (key != UiKey.Tab)
        {
            return false;
        }

        List<UiElement> candidates = FocusableElements().ToList();
        if (candidates.Count == 0)
        {
            return false;
        }

        int index = _focusedElement == null ? -1 : candidates.IndexOf(_focusedElement);
        int next = (index + 1 + candidates.Count) % candidates.Count;
        SetFocus(candidates[next]);
        return true;
    }

    /// <summary>Moves focus through navigation containers and then the nearest eligible control in the requested direction.</summary>
    public bool MoveFocus(UiKey direction, Func<UiElement, bool>? eligible = null)
    {
        if (direction is not (UiKey.Up or UiKey.Down or UiKey.Left or UiKey.Right))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }
        EnsureLayout();
        EnsureFocus();
        if (_focusedElement is not { } origin)
        {
            return false;
        }
        List<UiElement> ancestors = [];
        FindAncestors(Root, origin, ancestors);
        for (int index = ancestors.Count - 1; index >= 0; index--)
        {
            if (ancestors[index].TryNavigate(origin, direction, out UiElement? target))
            {
                if (target != null && (eligible == null || eligible(target)))
                {
                    Focus(target);
                }
                return true;
            }
        }
        UiElement? next = UiSpatialNavigation.FindNext(origin, FocusableElements().Where(element => eligible == null || eligible(element)), direction);
        if (next == null)
        {
            return false;
        }
        SetFocus(next);
        return true;
    }

    private static bool FindAncestors(UiElement node, UiElement target, List<UiElement> ancestors)
    {
        if (ReferenceEquals(node, target))
        {
            return true;
        }
        ancestors.Add(node);
        foreach (UiElement child in node.Children)
        {
            if (FindAncestors(child, target, ancestors))
            {
                return true;
            }
        }
        ancestors.RemoveAt(ancestors.Count - 1);
        return false;
    }

    public (float X, float Y) ToDesignPoint(float x, float y)
    {
        EnsureLayout();
        GetTransform(out float scale, out float offsetX, out float offsetY);
        return ((x - offsetX) / scale, (y - offsetY) / scale);
    }

    /// <summary>A press transition activates once; holding the pointer does not repeat activation.</summary>
    public void Pointer(float x, float y, bool pressed)
    {
        Pointer(x, y, pressed, !_hasPointerPosition || x != _pointerX || y != _pointerY);
    }

    /// <summary>Use movement sampled by the host when navigation can rebuild the view between frames.</summary>
    public void Pointer(float x, float y, bool pressed, bool moved)
    {
        EnsureLayout();
        bool activate = pressed && !_pointerPressed;
        _pointerPressed = pressed;
        _hasPointerPosition = true;
        _pointerX = x;
        _pointerY = y;
        if (!moved && !activate)
        {
            return;
        }
        EnsureFocus();
        GetTransform(out float scale, out float offsetX, out float offsetY);
        float designX = (x - offsetX) / scale;
        float designY = (y - offsetY) / scale;
        UiElement? hit = Root.HitTest(designX, designY);
        if (hit == null)
        {
            return;
        }

        if (hit is UiScrollPanel { MeasureContent: true } scroll && scroll.IsScrollbarPoint(designX, designY))
        {
            if (activate)
            {
                scroll.Pointer(designX, designY);
            }
            return;
        }

        UiElement? focusTarget = FindFocusableAncestor(Root, hit, null);
        if (focusTarget != null)
        {
            if (moved)
            {
                focusTarget.PointerHover(designX, designY);
            }
            if (activate)
            {
                SetFocus(focusTarget);
                focusTarget.Pointer(designX, designY);
            }
        }
    }

    private static UiElement? FindFocusableAncestor(UiElement node, UiElement target, UiElement? ancestor)
    {
        if (node is UiSettingsWorkspace { IsDrawerOpen: true })
        {
            ancestor = null;
        }

        UiElement? current = node.Focusable ? node : ancestor;
        if (ReferenceEquals(node, target))
        {
            return current;
        }

        foreach (UiElement child in node.Children)
        {
            UiElement? result = FindFocusableAncestor(child, target, current);
            if (result != null)
            {
                return result;
            }
        }

        return null;
    }

    private IEnumerable<UiElement> FocusableElements()
    {
        return TraverseFocusable(Root, Root.Bounds);
    }

    private static IEnumerable<UiElement> TraverseFocusable(UiElement element, UiRect clip)
    {
        UiRect visibleBounds = clip.Intersect(element.Bounds);
        if (!element.Visible || !element.Enabled || visibleBounds.IsEmpty)
        {
            yield break;
        }

        if (element.Focusable)
        {
            yield return element;
        }

        UiRect childClip = element is UiScrollPanel scroll
            ? new UiRect(visibleBounds.X, scroll.Bounds.Y - scroll.Offset, visibleBounds.Width, Math.Max(scroll.Bounds.Height, scroll.ContentHeight))
            : visibleBounds;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement candidate in TraverseFocusable(child, childClip))
            {
                yield return candidate;
            }
        }
    }

    private void EnsureFocus()
    {
        if (Root.Children.Count == 0)
        {
            UiElement? candidate = Root.Visible && Root.Enabled && Root.Focusable && !Root.Bounds.IsEmpty ? Root : null;
            if (!ReferenceEquals(_focusedElement, candidate))
            {
                SetFocus(candidate);
            }
            return;
        }
        List<UiElement> candidates = FocusableElements().ToList();
        if (_focusedElement == null || !candidates.Contains(_focusedElement))
        {
            SetFocus(candidates.FirstOrDefault());
        }
    }

    private void SetFocus(UiElement? element, bool reveal = true)
    {
        _revealFocusedElement = reveal;
        if (ReferenceEquals(_focusedElement, element))
        {
            if (reveal && element != null)
            {
                RevealScrollAncestors(Root, element);
            }
            return;
        }

        UiElement? previous = _focusedElement;
        if (previous != null)
        {
            previous.IsFocused = false;
        }

        _focusedElement = element;
        if (element != null)
        {
            if (reveal)
            {
                RevealScrollAncestors(Root, element);
            }
            element.IsFocused = true;
        }

        previous?.FocusChanged?.Invoke(false);
        element?.FocusChanged?.Invoke(true);
    }

    private static bool RevealScrollAncestors(UiElement parent, UiElement target, bool measuredOnly = false)
    {
        if (ReferenceEquals(parent, target))
        {
            return true;
        }
        foreach (UiElement child in parent.Children)
        {
            if (RevealScrollAncestors(child, target, measuredOnly))
            {
                if (parent is UiScrollPanel scroll && (!measuredOnly || scroll.MeasureContent))
                {
                    scroll.EnsureVisible(target);
                }
                return true;
            }
        }
        return false;
    }

    private UiRect LayoutBounds()
    {
        if (ViewportMode == UiViewportMode.Expand)
        {
            GetTransform(out float scale, out _, out _);
            return new UiRect(0, 0, _viewportWidth / scale, _viewportHeight / scale);
        }
        return new UiRect(0, 0, DesignWidth > 0 ? DesignWidth : _viewportWidth, DesignHeight > 0 ? DesignHeight : _viewportHeight);
    }

    private void GetTransform(out float scale, out float offsetX, out float offsetY)
    {
        scale = 1;
        offsetX = 0;
        offsetY = 0;
        if (DesignWidth > 0 && DesignHeight > 0 && _viewportWidth > 0 && _viewportHeight > 0)
        {
            scale = Math.Min(_viewportWidth / DesignWidth, _viewportHeight / DesignHeight);
            if (ViewportMode == UiViewportMode.Fit)
            {
                offsetX = (_viewportWidth - DesignWidth * scale) / 2;
                offsetY = (_viewportHeight - DesignHeight * scale) / 2;
            }
        }
    }

    private sealed class ScaledCanvas(IUiCanvas canvas, float scale, float offsetX, float offsetY) : IUiCanvas
    {
        public UiRect OutputBounds(UiRect bounds) => canvas.OutputBounds(Map(bounds));

        public UiSize MeasureText(string text, float fontSize, float maximumWidth)
        {
            UiSize measured = canvas.MeasureText(text, fontSize * scale, maximumWidth * scale);
            return new UiSize(measured.Width / scale, measured.Height / scale);
        }

        public UiSize MeasureText(string text, float fontSize, float maximumWidth, string? fontFamily)
        {
            UiSize measured = canvas.MeasureText(text, fontSize * scale, maximumWidth * scale, fontFamily);
            return new UiSize(measured.Width / scale, measured.Height / scale);
        }

        public float? MeasureTextInkCenter(string text, float fontSize, float maximumHeight, string? fontFamily = null)
        {
            return canvas.MeasureTextInkCenter(text, fontSize * scale, maximumHeight * scale, fontFamily) / scale;
        }

        public UiTextInkBounds? MeasureTextInkBounds(string text, float fontSize, float maximumHeight, string? fontFamily = null)
        {
            UiTextInkBounds? ink = canvas.MeasureTextInkBounds(text, fontSize * scale, maximumHeight * scale, fontFamily);
            return ink is { } bounds ? new(bounds.Top / scale, bounds.Bottom / scale) : null;
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, string? fontFamily, UiAlignment verticalAlignment, UiTextFlow flow)
        {
            canvas.Text(text, fontSize * scale, MapText(bounds), color, fontFamily, verticalAlignment, flow);
        }

        public void Paper(UiRect bounds, UiColor color)
        {
            canvas.Paper(Map(bounds), color);
        }

        public void OutlinedText(string text, float fontSize, UiRect bounds, UiColor color, UiColor outline, float thickness)
        {
            canvas.OutlinedText(text, fontSize * scale, MapText(bounds), color, outline, thickness * scale);
        }

        public void Fill(UiRect bounds, UiColor color)
        {
            canvas.Fill(Map(bounds), color);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color)
        {
            canvas.Text(text, fontSize * scale, MapText(bounds), color);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, string? fontFamily)
        {
            canvas.Text(text, fontSize * scale, MapText(bounds), color, fontFamily);
        }

        public void SystemFontText(string text, float fontSize, UiRect bounds, UiColor color, string fontFamily)
        {
            canvas.SystemFontText(text, fontSize * scale, MapText(bounds), color, fontFamily);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment)
        {
            canvas.Text(text, fontSize * scale, MapText(bounds), color, verticalAlignment);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment, UiTextFlow flow)
        {
            canvas.Text(text, fontSize * scale, MapText(bounds), color, verticalAlignment, flow);
        }

        public void MenuPointer(UiRect bounds)
        {
            canvas.MenuPointer(Map(bounds));
        }

        public void RasterImage(Albeoris.Games.FF8.Imaging.PixelImage image, UiRect bounds, int slot, long revision = 0)
        {
            canvas.RasterImage(image, Map(bounds), slot, revision);
        }

        public bool ModPreview(string url, UiRect bounds)
        {
            return canvas.ModPreview(url, Map(bounds));
        }

        public void Image(UiImageSource source, UiRect bounds)
        {
            canvas.Image(source, Map(bounds));
        }

        public void ImageStretched(UiImageSource source, UiRect bounds)
        {
            canvas.ImageStretched(source, Map(bounds));
        }

        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
        {
            canvas.Line(x1 * scale + offsetX, y1 * scale + offsetY, x2 * scale + offsetX, y2 * scale + offsetY, color, thickness * scale);
        }

        public void PushClip(UiRect bounds)
        {
            canvas.PushClip(Map(bounds));
        }

        public void PopClip()
        {
            canvas.PopClip();
        }

        private UiRect MapText(UiRect bounds)
        {
            return new UiRect(bounds.X * scale + offsetX, bounds.Y * scale + offsetY, bounds.Width * scale, bounds.Height * scale);
        }

        private UiRect Map(UiRect bounds)
        {
            float left = bounds.X * scale + offsetX;
            float top = bounds.Y * scale + offsetY;
            float right = bounds.Right * scale + offsetX;
            float bottom = bounds.Bottom * scale + offsetY;
            // Transform shared edges identically so translucent fills neither overlap nor leave gaps.
            return new UiRect(left, top, right - left, bottom - top);
        }
    }
}
