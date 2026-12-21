using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal enum EditorViewportTool
{
    Move,
    Rotate,
    Pan
}

internal readonly record struct EditorViewportCamera(double Zoom, Vector Offset)
{
    public static EditorViewportCamera Centered { get; } = new(1, default);
}

internal readonly record struct EditorProjectedTriangle(FieldEditorScreenPoint A, FieldEditorScreenPoint B, FieldEditorScreenPoint C, bool Locked);

internal sealed class EditorViewport : Control, IDisposable
{
    private static readonly IBrush Background = new SolidColorBrush(Color.FromRgb(16, 20, 23));
    private static readonly Pen TargetBorder = new(new SolidColorBrush(Color.FromRgb(156, 232, 217)), 2);
    private static readonly IBrush TargetFill = new SolidColorBrush(Color.FromRgb(32, 63, 57));
    private static readonly Pen MeshLine = new(new SolidColorBrush(Color.FromArgb(153, 156, 232, 217)), 1);
    private static readonly Pen LockedMeshLine = new(new SolidColorBrush(Color.FromArgb(144, 210, 154, 120)), 1);
    private static readonly Pen RouteLine = new(new SolidColorBrush(Color.FromArgb(198, 156, 232, 217)), 1.5, DashStyle.Dash);
    private readonly HashSet<string> keys = new(StringComparer.Ordinal);
    private WriteableBitmap? bitmap;
    private Point pointer;
    private bool left;
    private bool right;
    private bool middle;
    private int wheel;
    private EditorViewportTool? gesture;
    private IPointer? captured;
    private Point gestureStart;
    private EditorViewportCamera gestureCamera;
    private bool spacePressed;
    private string? text;

    public EditorViewport()
    {
        Focusable = true;
        ClipToBounds = true;
        LostFocus += (_, _) => ClearInput();
    }

    public event Action<int, int>? InspectPointer;
    public event Action<int, int>? MovePointer;
    public event Action<Point>? RotatePointer;
    public event Action<int, int, Point>? ContextPointer;
    public event Action? StartMove;
    public event Action? StartRotate;
    public event Action? CompleteMove;
    public event Action? CompleteRotate;
    public event Action? CancelMove;
    public event Action? CancelRotate;
    public event Action? CameraChanged;
    public bool Playing { get; set; }
    public EditorViewportTool Tool { get; set; }
    public EditorViewportCamera Camera { get; private set; } = EditorViewportCamera.Centered;
    public bool CanDragTarget { get; set; }
    public bool CanRotateTarget { get; set; }
    public int? Facing { get; set; }
    public (Vector X, Vector Y)? FacingBasis { get; set; }
    public IReadOnlyList<EditorProjectedTriangle> Walkmesh { get; set; } = [];
    public IReadOnlyList<FieldEditorScreenPoint?> RoutePoints { get; set; } = [];
    public FieldEditorScreenPoint? Target { get; set; }
    public long FrameSequence { get; private set; }
    public Point? TargetPosition
    {
        get
        {
            if (Target is not { } target || bitmap is null)
            {
                return null;
            }
            return ToCanvas(target, FrameRect(), bitmap.PixelSize);
        }
    }

    public int? HeadingAt(Point location)
    {
        if (TargetPosition is not { } center || FacingBasis is not { } basis || bitmap is null)
        {
            return null;
        }
        Rect display = FrameRect();
        Vector relative = location - center;
        double x = relative.X * bitmap.PixelSize.Width / display.Width;
        double y = relative.Y * bitmap.PixelSize.Height / display.Height;
        double determinant = basis.X.X * basis.Y.Y - basis.X.Y * basis.Y.X;
        if (Math.Abs(determinant) < 0.00001 || relative.Length < 3)
        {
            return null;
        }
        double worldX = (x * basis.Y.Y - y * basis.Y.X) / determinant;
        double worldY = (basis.X.X * y - basis.X.Y * x) / determinant;
        return (int)Math.Round(Math.Atan2(worldX, -worldY) * 128 / Math.PI) & 255;
    }

    public void SetCamera(EditorViewportCamera camera)
    {
        Camera = camera;
        CameraChanged?.Invoke();
        InvalidateVisual();
    }

    public void ResetCamera() => SetCamera(EditorViewportCamera.Centered);

    public void Zoom(double factor, Point? anchor = null)
    {
        if (Playing)
        {
            return;
        }
        double zoom = Math.Clamp(Camera.Zoom * factor, 0.75, 4);
        Point center = new(Bounds.Width / 2, Bounds.Height / 2);
        Vector offset = (anchor ?? center) - center;
        SetCamera(new(zoom, offset - (offset - Camera.Offset) * (zoom / Camera.Zoom)));
    }

    public void FrameSelection()
    {
        if (!Playing && TargetPosition is { } target)
        {
            Zoom(1.55 / Camera.Zoom, target);
            if (TargetPosition is { } framed)
            {
                Point center = new(Bounds.Width / 2, Bounds.Height / 2);
                SetCamera(Camera with { Offset = Camera.Offset + (center - framed) });
            }
        }
    }

    public void Show(FieldEditorFrame frame)
    {
        PixelSize size = new(frame.Width, frame.Height);
        if (bitmap is null || bitmap.PixelSize != size)
        {
            bitmap?.Dispose();
            bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        }
        using (ILockedFramebuffer target = bitmap.Lock())
        {
            int rowBytes = checked(frame.Width * 4);
            for (int row = 0; row < frame.Height; row++)
            {
                Marshal.Copy(frame.Rgba, row * rowBytes, target.Address + row * target.RowBytes, rowBytes);
            }
        }
        FrameSequence = frame.Sequence;
        InvalidateVisual();
    }

    public void Clear()
    {
        bitmap?.Dispose();
        bitmap = null;
        FrameSequence = 0;
        Target = null;
        CanDragTarget = false;
        CanRotateTarget = false;
        Facing = null;
        FacingBasis = null;
        Walkmesh = [];
        RoutePoints = [];
        CancelGesture();
        ClearInput();
        InvalidateVisual();
    }

    public FieldEditorInput ReadInput()
    {
        (int x, int y) = FramePoint(pointer) ?? (0, 0);
        FieldEditorInput result = new(Playing && IsFocused, keys.ToArray(), x, y, wheel, left, right, middle, text);
        text = null;
        return result;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Background, new Rect(Bounds.Size));
        if (bitmap is null)
        {
            return;
        }
        Rect display = FrameRect();
        context.DrawImage(bitmap, new Rect(bitmap.Size), display);
        if (!Playing)
        {
            foreach (EditorProjectedTriangle triangle in Walkmesh)
            {
                Pen border = triangle.Locked ? LockedMeshLine : MeshLine;
                Point a = ToCanvas(triangle.A, display, bitmap.PixelSize);
                Point b = ToCanvas(triangle.B, display, bitmap.PixelSize);
                Point c = ToCanvas(triangle.C, display, bitmap.PixelSize);
                context.DrawLine(border, a, b);
                context.DrawLine(border, b, c);
                context.DrawLine(border, c, a);
            }
        }
        if (!Playing && TargetPosition is { } location && Tool != EditorViewportTool.Pan)
        {
            Point? previous = null;
            foreach (FieldEditorScreenPoint? routePoint in RoutePoints)
            {
                if (routePoint is not { } coordinate)
                {
                    previous = null;
                    continue;
                }
                Point point = ToCanvas(coordinate, display, bitmap.PixelSize);
                if (previous is { } start)
                {
                    context.DrawLine(RouteLine, start, point);
                }
                context.DrawEllipse(TargetFill, TargetBorder, point, 3, 3);
                previous = point;
            }
            if (Tool == EditorViewportTool.Rotate && CanRotateTarget && Facing is int direction && FacingBasis is { } basis)
            {
                const double ring = 33;
                context.DrawEllipse(null, TargetBorder, location, ring, ring);
                double radians = direction * Math.PI / 128;
                Vector arrow = basis.X * Math.Sin(radians) - basis.Y * Math.Cos(radians);
                if (arrow.Length > 0)
                {
                    Point end = location + arrow * (ring / arrow.Length);
                    context.DrawLine(TargetBorder, location, end);
                    context.DrawEllipse(TargetFill, TargetBorder, end, 5, 5);
                }
            }
            else
            {
                context.DrawEllipse(TargetFill, TargetBorder, location, 6, 6);
            }
        }
    }

    private static Point ToCanvas(FieldEditorScreenPoint point, Rect frame, PixelSize pixels) => new(frame.X + point.X * frame.Width / pixels.Width, frame.Y + point.Y * frame.Height / pixels.Height);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        PointerPoint point = e.GetCurrentPoint(this);
        ReadPointer(point);
        if (Playing)
        {
            return;
        }
        if (point.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed && FramePoint(pointer) is { } contextPixel)
        {
            ContextPointer?.Invoke(contextPixel.X, contextPixel.Y, pointer);
            e.Handled = true;
            return;
        }
        if (middle || left && (spacePressed || Tool == EditorViewportTool.Pan))
        {
            BeginGesture(EditorViewportTool.Pan, e);
        }
        else if (left && FramePoint(pointer) is { } pixel)
        {
            double distance = TargetPosition is { } target ? ((Vector)(pointer - target)).Length : double.PositiveInfinity;
            if (Tool == EditorViewportTool.Move && CanDragTarget && distance <= 15)
            {
                StartMove?.Invoke();
                BeginGesture(EditorViewportTool.Move, e);
            }
            else if (Tool == EditorViewportTool.Rotate && CanRotateTarget && distance is >= 21 and <= 45)
            {
                StartRotate?.Invoke();
                BeginGesture(EditorViewportTool.Rotate, e);
            }
            else
            {
                InspectPointer?.Invoke(pixel.X, pixel.Y);
                e.Handled = true;
            }
        }
    }

    private void BeginGesture(EditorViewportTool kind, PointerPressedEventArgs arguments)
    {
        gesture = kind;
        gestureStart = pointer;
        gestureCamera = Camera;
        captured = arguments.Pointer;
        captured.Capture(this);
        arguments.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        ReadPointer(e.GetCurrentPoint(this));
        if (gesture == EditorViewportTool.Pan)
        {
            SetCamera(gestureCamera with { Offset = gestureCamera.Offset + (pointer - gestureStart) });
        }
        else if (gesture == EditorViewportTool.Move && FramePoint(pointer) is { } pixel)
        {
            MovePointer?.Invoke(pixel.X, pixel.Y);
        }
        else if (gesture == EditorViewportTool.Rotate)
        {
            RotatePointer?.Invoke(pointer);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        ReadPointer(e.GetCurrentPoint(this));
        if (gesture is { } kind && !left && !middle)
        {
            bool moved = ((Vector)(pointer - gestureStart)).Length >= 2;
            gesture = null;
            captured = null;
            e.Pointer.Capture(null);
            if (kind == EditorViewportTool.Move && moved && FramePoint(pointer) is { } pixel)
            {
                MovePointer?.Invoke(pixel.X, pixel.Y);
                CompleteMove?.Invoke();
            }
            else if (kind == EditorViewportTool.Rotate && moved)
            {
                RotatePointer?.Invoke(pointer);
                CompleteRotate?.Invoke();
            }
            else if (kind == EditorViewportTool.Move)
            {
                CancelMove?.Invoke();
            }
            else if (kind == EditorViewportTool.Rotate)
            {
                CancelRotate?.Invoke();
            }
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        CancelGesture();
    }

    public bool CancelGesture()
    {
        if (gesture is not { } kind)
        {
            return false;
        }
        gesture = null;
        IPointer? pointerOwner = captured;
        captured = null;
        pointerOwner?.Capture(null);
        switch (kind)
        {
            case EditorViewportTool.Move:
                CancelMove?.Invoke();
                break;
            case EditorViewportTool.Rotate:
                CancelRotate?.Invoke();
                break;
            case EditorViewportTool.Pan:
                SetCamera(gestureCamera);
                break;
        }
        return true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Playing)
        {
            wheel += (int)Math.Round(e.Delta.Y * 120);
        }
        else
        {
            Zoom(Math.Pow(1.16, e.Delta.Y), e.GetPosition(this));
        }
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Playing)
        {
            keys.Add(KeyName(e.Key));
            e.Handled = true;
        }
        else if (e.Key == Key.Space)
        {
            spacePressed = true;
            e.Handled = true;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (Playing)
        {
            keys.Remove(KeyName(e.Key));
            e.Handled = true;
        }
        else if (e.Key == Key.Space)
        {
            spacePressed = false;
            e.Handled = true;
        }
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (Playing && e.Text is { Length: > 0 } value)
        {
            text = (text ?? "") + value;
            e.Handled = true;
        }
    }

    private Rect FrameRect()
    {
        if (bitmap is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return new Rect(Bounds.Size);
        }
        EditorViewportCamera camera = Playing ? EditorViewportCamera.Centered : Camera;
        double scale = Math.Min(Bounds.Width / bitmap.PixelSize.Width, Bounds.Height / bitmap.PixelSize.Height) * camera.Zoom;
        Size size = new(bitmap.PixelSize.Width * scale, bitmap.PixelSize.Height * scale);
        return new Rect(new Point((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2) + camera.Offset, size);
    }

    private (int X, int Y)? FramePoint(Point location)
    {
        Rect frame = FrameRect();
        if (bitmap is null || !frame.Contains(location) || frame.Width <= 0 || frame.Height <= 0)
        {
            return null;
        }
        return (Math.Clamp((int)((location.X - frame.X) * bitmap.PixelSize.Width / frame.Width), 0, bitmap.PixelSize.Width - 1), Math.Clamp((int)((location.Y - frame.Y) * bitmap.PixelSize.Height / frame.Height), 0, bitmap.PixelSize.Height - 1));
    }

    private void ReadPointer(PointerPoint point)
    {
        pointer = point.Position;
        left = point.Properties.IsLeftButtonPressed;
        right = point.Properties.IsRightButtonPressed;
        middle = point.Properties.IsMiddleButtonPressed;
    }

    public void ClearInput()
    {
        keys.Clear();
        left = false;
        right = false;
        middle = false;
        wheel = 0;
        spacePressed = false;
        text = null;
    }

    private static string KeyName(Key key) => key switch
    {
        Key.Return => "Enter",
        Key.Back => "Back",
        Key.LWin => "LeftWindows",
        Key.RWin => "RightWindows",
        _ => key.ToString()
    };

    public void Dispose() => Clear();
}
