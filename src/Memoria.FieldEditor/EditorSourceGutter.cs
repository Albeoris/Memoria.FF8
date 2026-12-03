using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Memoria.FieldEditor;

internal sealed class EditorSourceGutter : Control
{
    private readonly TextBox editor;
    private readonly IBrush foreground;
    private int lineCount = 1;

    public EditorSourceGutter(TextBox editor, IBrush foreground)
    {
        this.editor = editor;
        this.foreground = foreground;
        IsHitTestVisible = false;
        ClipToBounds = true;
        editor.TextChanged += (_, _) =>
        {
            lineCount = 1 + (editor.Text?.Count(character => character == '\n') ?? 0);
            InvalidateVisual();
        };
        editor.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => InvalidateVisual(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    public override void Render(DrawingContext context)
    {
        double lineHeight = editor.LineHeight;
        double offset = editor.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()?.Offset.Y ?? 0;
        double origin = editor.Padding.Top - offset;
        int first = Math.Max(0, (int)Math.Floor(-origin / lineHeight));
        int end = Math.Min(lineCount, first + (int)Math.Ceiling(Bounds.Height / lineHeight) + 2);
        Typeface face = new(editor.FontFamily);
        for (int line = first; line < end; line++)
        {
            FormattedText number = new((line + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 12, foreground);
            context.DrawText(number, new(Bounds.Width - 9 - number.Width, origin + line * lineHeight + (lineHeight - number.Height) / 2));
        }
    }
}
