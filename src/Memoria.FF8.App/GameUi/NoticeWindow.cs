using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>Tracks a timed system notice and renders messages in the shared notice window.</summary>
internal sealed class NoticeWindow
{
    public const double DefaultDurationSeconds = 5;
    public const double QuickSaveDurationSeconds = 1;

    private Func<string>? message;
    private DialogueDocument? document;
    private string? documentText;

    public double RemainingSeconds { get; private set; }
    public string? Text => RemainingSeconds > 0 ? message?.Invoke() : null;

    public void Show(Func<string> text, double durationSeconds = DefaultDurationSeconds)
    {
        message = text;
        RemainingSeconds = durationSeconds;
    }

    public void Advance(TimeSpan elapsed)
    {
        RemainingSeconds = Math.Max(0, RemainingSeconds - elapsed.TotalSeconds);
    }

    public void Clear()
    {
        message = null;
        RemainingSeconds = 0;
    }

    public void Draw(IUiCanvas canvas, UiTheme theme, float width, float height, string text, float fontSize = 10, string? fontFamily = null)
    {
        if (document is null || documentText != text)
        {
            document = DialogueTextFormatter.Parse(text);
            documentText = text;
        }
        TopMessagePopup.Draw(canvas, theme, document, new UiRect(0, 0, width, height), fontSize, fontFamily ?? theme.FontFamily);
    }
}
