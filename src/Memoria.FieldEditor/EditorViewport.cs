using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal sealed class EditorViewport : Control, IDisposable
{
    private static readonly IBrush Background = new SolidColorBrush(Color.FromRgb(16, 20, 23));
    private static readonly Pen TargetBorder = new(new SolidColorBrush(Color.FromRgb(156, 232, 217)), 2);
    private static readonly IBrush TargetFill = new SolidColorBrush(Color.FromRgb(32, 63, 57));
    private readonly HashSet<string> keys = new(StringComparer.Ordinal);
    private WriteableBitmap? bitmap;
    private Point pointer;
    private bool left;
    private bool right;
    private bool middle;
    private int wheel;
    private bool dragging;
    private string? text;

    public EditorViewport()
    {
        Focusable = true;
        ClipToBounds = true;
        LostFocus += (_, _) => ClearInput();
    }

    public event Action<int, int>? InspectPointer;
    public event Action<int, int>? MovePointer;
    public event Action? CompleteMove;
    public event Action? CancelMove;
    public bool Playing { get; set; }
    public bool CanDragTarget { get; set; }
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
            Rect display = FrameRect();
            return new(display.X + target.X * display.Width / bitmap.PixelSize.Width, display.Y + target.Y * display.Height / bitmap.PixelSize.Height);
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
        if (!Playing && TargetPosition is { } location)
        {
            context.DrawEllipse(TargetFill, TargetBorder, location, 6, 6);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        PointerPoint point = e.GetCurrentPoint(this);
        ReadPointer(point);
        if (Playing || !left || FramePoint(pointer) is not { } pixel)
        {
            return;
        }
        if (CanDragTarget && TargetPosition is { } target && Math.Abs(pointer.X - target.X) <= 15 && Math.Abs(pointer.Y - target.Y) <= 15)
        {
            dragging = true;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        InspectPointer?.Invoke(pixel.X, pixel.Y);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        ReadPointer(e.GetCurrentPoint(this));
        if (dragging && FramePoint(pointer) is { } pixel)
        {
            MovePointer?.Invoke(pixel.X, pixel.Y);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        ReadPointer(e.GetCurrentPoint(this));
        if (dragging && !left)
        {
            dragging = false;
            e.Pointer.Capture(null);
            CompleteMove?.Invoke();
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (dragging)
        {
            dragging = false;
            CancelMove?.Invoke();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Playing)
        {
            wheel += (int)Math.Round(e.Delta.Y * 120);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Playing)
        {
            keys.Add(KeyName(e.Key));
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
        double scale = Math.Min(Bounds.Width / bitmap.PixelSize.Width, Bounds.Height / bitmap.PixelSize.Height);
        Size size = new(bitmap.PixelSize.Width * scale, bitmap.PixelSize.Height * scale);
        return new Rect(new Point((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2), size);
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
