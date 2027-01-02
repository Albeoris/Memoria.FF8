using System.Text;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Events;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed record Ff7CommonDialogueText(DialogueDocument Document, int VisibleCharacters, int RetiredRows = 0)
{
    internal static Ff7CommonDialogueText Create(Ff7Dialogue dialogue, IReadOnlyList<FieldTextToken> tokens, Func<FieldTextToken, string> expand, Func<FieldTextToken, string> buttonLabel)
    {
        int row = 0;
        int visibleCharacters = 0;
        int retiredRows = Ff7DialoguePresentationPolicy.RetiredRows(dialogue);
        List<DialogueLine> lines = [];
        List<DialogueRun> runs = [];
        StringBuilder text = new();
        Color color = Color.White;
        Color runColor = color;

        void FlushText()
        {
            if (text.Length != 0)
            {
                runs.Add(new DialogueRun(text.ToString(), runColor));
                text.Clear();
            }
        }

        void Add(string value, Ff7ProjectedDialogueToken token)
        {
            if (row < retiredRows || value.Length == 0)
            {
                return;
            }
            if (runColor != color)
            {
                FlushText();
                runColor = color;
            }
            text.Append(value);
            visibleCharacters += token.VisibleCharacterCount(value);
        }
        foreach (Ff7ProjectedDialogueToken projected in new Ff7DialogueProjection(dialogue, tokens, nativeFont: false))
        {
            FieldTextToken token = projected.Token;
            if (projected.HasText)
            {
                Add(expand(token), projected);
                continue;
            }
            switch (token.Kind)
            {
                case FieldTextTokenKind.NewLine:
                    if (row >= retiredRows)
                    {
                        FlushText();
                        lines.Add(new DialogueLine(runs.ToArray(), row));
                    }
                    row++;
                    runs.Clear();
                    break;
                case FieldTextTokenKind.ControllerButton:
                    if (row < retiredRows)
                    {
                        break;
                    }
                    FlushText();
                    foreach (DialogueRun binding in ButtonPromptText.BindingRuns(buttonLabel(token), color))
                    {
                        runs.Add(binding);
                        if (projected.FullyVisible)
                        {
                            visibleCharacters += binding.IsButton ? 1 : UiTextReveal.CharacterCount(binding.Text);
                        }
                    }
                    break;
                case FieldTextTokenKind.Color:
                    color = TextColor(token.Argument);
                    break;
                case FieldTextTokenKind.Tab:
                    Add("    ", projected);
                    break;
                case FieldTextTokenKind.ChoiceTab:
                case FieldTextTokenKind.FixedSpacing:
                case FieldTextTokenKind.Wait:
                case FieldTextTokenKind.Pause:
                    break;
                default:
                    throw new NotSupportedException($"FFVII dialogue token {token.Kind} requires its native layout or variable binding.");
            }
        }
        if (row >= retiredRows)
        {
            FlushText();
            lines.Add(new DialogueLine(runs.ToArray(), row));
        }
        return new(new DialogueDocument([new DialoguePage(lines)]), visibleCharacters, retiredRows);
    }

    internal static Color TextColor(int color) => color switch
    {
        0 => Color.Gray,
        1 => Color.CornflowerBlue,
        2 => Color.Red,
        3 => Color.Violet,
        4 => Color.LimeGreen,
        5 => Color.Cyan,
        6 => Color.Yellow,
        7 => Color.White,
        _ => throw new InvalidDataException("FFVII dialogue color exceeds its native palette.")
    };
}
