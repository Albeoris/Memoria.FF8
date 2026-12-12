using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed class BattleHudDrawBuffer : IUiCanvas, IBattleMessageCanvas, INativeButtonTextMetrics
{
    private readonly DrawOperation[] operations = new DrawOperation[1024];
    private MonoGameUiCanvas? metrics;
    private int count;
    private int clips;
    private bool overflowed;

    internal bool Capture(UiView view, UiTheme theme, MonoGameUiCanvas canvas)
    {
        Array.Clear(operations, 0, count);
        count = 0;
        clips = 0;
        overflowed = false;
        metrics = canvas;
        try
        {
            view.Draw(this, theme);
            return !overflowed && clips == 0;
        }
        finally
        {
            metrics = null;
        }
    }

    internal void Replay(MonoGameUiCanvas canvas, UiTheme theme, BattleSceneRecordedFrame visual)
    {
        foreach (DrawOperation operation in operations.AsSpan(0, count))
        {
            switch (operation.Kind)
            {
                case OperationKind.Fill:
                    canvas.Fill(operation.Bounds, operation.Color);
                    break;
                case OperationKind.Paper:
                    canvas.Paper(operation.Bounds, operation.Color);
                    break;
                case OperationKind.Text:
                    canvas.Text(operation.Text!, operation.Size, operation.Bounds, operation.Color, operation.Family, operation.Alignment, operation.Flow);
                    break;
                case OperationKind.Aligned:
                    ((IUiCanvas)canvas).AlignedText(operation.Text!, operation.Size, operation.Bounds, operation.Color, operation.Alignment);
                    break;
                case OperationKind.Outline:
                    canvas.OutlinedText(operation.Text!, operation.Size, operation.Bounds, operation.Color, operation.Outline, operation.OutlineThickness);
                    break;
                case OperationKind.Line:
                    canvas.Line(operation.Bounds.X, operation.Bounds.Y, operation.Bounds.Width, operation.Bounds.Height, operation.Color, operation.Size);
                    break;
                case OperationKind.Pointer:
                    canvas.MenuPointer(operation.Bounds);
                    break;
                case OperationKind.Image:
                    canvas.Image(operation.Image, operation.Bounds);
                    break;
                case OperationKind.Stretched:
                    canvas.ImageStretched(operation.Image, operation.Bounds);
                    break;
                case OperationKind.Clip:
                    canvas.PushClip(operation.Bounds);
                    break;
                case OperationKind.Unclip:
                    canvas.PopClip();
                    break;
                case OperationKind.TargetAnchor:
                    BattleHudElement.DrawModelPointer(canvas, theme, operation.Bounds, operation.Size, visual.GetActorBounds(operation.Text!));
                    break;
                case OperationKind.Message:
                    canvas.BattleMessage(operation.Message!, operation.Size, operation.Bounds, operation.Seconds, operation.Family, operation.MessageLayout);
                    break;
            }
        }
    }

    public UiRect OutputBounds(UiRect bounds) => ((IUiCanvas)metrics!).OutputBounds(bounds);
    public UiSize MeasureText(string value, float size, float width) => metrics!.MeasureText(value, size, width);
    public UiSize MeasureText(string value, float size, float width, string? family) => metrics!.MeasureText(value, size, width, family);
    public UiTextInkBounds? MeasureTextInkBounds(string value, float size, float height, string? family = null) => metrics!.MeasureTextInkBounds(value, size, height, family);
    public bool UsesNativeButtonMetrics => ((INativeButtonTextMetrics)metrics!).UsesNativeButtonMetrics;
    public float NativeButtonAdvance(string value, float size) => ((INativeButtonTextMetrics)metrics!).NativeButtonAdvance(value, size);
    public UiSize NativeButtonMetrics(string value, float size) => ((INativeButtonTextMetrics)metrics!).NativeButtonMetrics(value, size);
    public void Fill(UiRect bounds, UiColor color) => Add(new(OperationKind.Fill, bounds, color));
    public void Paper(UiRect bounds, UiColor color) => Add(new(OperationKind.Paper, bounds, color));
    public void Text(string value, float size, UiRect bounds, UiColor color) => Text(value, size, bounds, color, null, UiAlignment.Start, UiTextFlow.Auto);
    public void Text(string value, float size, UiRect bounds, UiColor color, string? family) => Text(value, size, bounds, color, family, UiAlignment.Start, UiTextFlow.Auto);
    public void Text(string value, float size, UiRect bounds, UiColor color, UiAlignment vertical) => Text(value, size, bounds, color, null, vertical, UiTextFlow.Auto);
    public void Text(string value, float size, UiRect bounds, UiColor color, UiAlignment vertical, UiTextFlow flow) => Text(value, size, bounds, color, null, vertical, flow);
    public void Text(string value, float size, UiRect bounds, UiColor color, string? family, UiAlignment vertical, UiTextFlow flow) => Add(new(OperationKind.Text, bounds, color, size, value, family, vertical, flow));
    public void AlignedText(string value, float size, UiRect bounds, UiColor color, UiAlignment horizontal) => Add(new(OperationKind.Aligned, bounds, color, size, value, Alignment: horizontal));
    public void OutlinedText(string value, float size, UiRect bounds, UiColor color, UiColor outline, float thickness) => Add(new(OperationKind.Outline, bounds, color, size, value, Outline: outline, OutlineThickness: thickness));
    public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness) => Add(new(OperationKind.Line, new(x1, y1, x2, y2), color, thickness));
    public void MenuPointer(UiRect bounds) => Add(new(OperationKind.Pointer, bounds));
    public void Image(UiImageSource image, UiRect bounds) => Add(new(OperationKind.Image, bounds, Image: image));
    public void ImageStretched(UiImageSource image, UiRect bounds) => Add(new(OperationKind.Stretched, bounds, Image: image));
    public BattleMessageLayout? PrepareBattleMessage(DialogueDocument document, float size, float maximumWidth, string? fontFamily = null, bool fitToContent = false) => metrics!.PrepareBattleMessage(document, size, maximumWidth, fontFamily, fitToContent);
    public void BattleMessage(DialogueDocument document, float size, UiRect bounds, double seconds, string? fontFamily = null, BattleMessageLayout? prepared = null) => Add(new(OperationKind.Message, bounds, Size: size, Family: fontFamily, Message: document, Seconds: seconds, MessageLayout: prepared));
    internal void AddTargetAnchor(string actorId, UiRect viewport, float scale) => Add(new(OperationKind.TargetAnchor, viewport, Size: scale, Text: actorId));

    public void PushClip(UiRect bounds)
    {
        clips++;
        Add(new(OperationKind.Clip, bounds));
    }

    public void PopClip()
    {
        clips--;
        Add(new(OperationKind.Unclip, default));
    }

    private void Add(DrawOperation operation)
    {
        if (count == operations.Length)
        {
            overflowed = true;
            return;
        }
        operations[count++] = operation;
    }

    private enum OperationKind { Fill, Paper, Text, Aligned, Outline, Line, Pointer, Image, Stretched, Clip, Unclip, TargetAnchor, Message }

    private readonly record struct DrawOperation(OperationKind Kind, UiRect Bounds, UiColor Color = default, float Size = 0, string? Text = null, string? Family = null,
        UiAlignment Alignment = default, UiTextFlow Flow = default, UiImageSource Image = default, UiColor Outline = default, float OutlineThickness = 0, DialogueDocument? Message = null, double Seconds = 0, BattleMessageLayout? MessageLayout = null);
}
