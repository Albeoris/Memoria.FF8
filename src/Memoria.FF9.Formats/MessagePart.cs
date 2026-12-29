namespace Memoria.FF9.Formats;

public enum MessagePartKind
{
    Text,
    Button,
    Icon,
    Color,
    Center,
    Tab,
    Feed,
    Vertical,
    Choice,
    ButtonSprite
}

/// <summary>Inline text, graphic or layout instruction in message order. Distances use the field's logical pixels.</summary>
public readonly record struct MessagePart(MessagePartKind Kind, string Text, int Value = 0);
