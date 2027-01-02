using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed partial class BattleHudElement
{
    private void DrawNativeDuel(IUiCanvas canvas, UiTheme theme, BattleNativeDuelState state)
    {
        if (state.WidgetClosed)
        {
            return;
        }
        float reveal = state.WidgetRevealQ12 / 4096f;
        if (state.Phase == BattleNativeDuelPhase.Ready && reveal > 0)
        {
            IReadOnlyList<BattleNativeDuelChoice> choices = controller.NativeDuelChoices;
            bool stacked = choices.Any(choice => choice.Buttons.Any(button => (button & (button - 1)) != 0));
            float rowHeight = stacked ? 66 : 39;
            float top = 492 - 3 * (rowHeight - 39);
            canvas.PushClip(Rect(36, top, 726 * reveal, (648 - top) * reveal));
            try
            {
                theme.Panel(canvas, Rect(36, top, 726, 648 - top));
                float fontSize = 24 * controller.TextScale;
                float longestName = choices.Select(choice => canvas.MeasureText(choice.Name, fontSize * Scale, 4096 * Scale).Width / Scale).DefaultIfEmpty(0).Max();
                float nameSize = fontSize * Math.Min(1, 324 / Math.Max(1, longestName));
                for (int row = 0; row < choices.Count; row++)
                {
                    BattleNativeDuelChoice choice = choices[row];
                    float y = top + 21 + row * rowHeight + (rowHeight - 39) / 2;
                    UiColor color = choice.Finisher ? new UiColor(255, 255, 123) : theme.Foreground;
                    Text(canvas, theme, choice.Name, 51, y, 324, 36, nameSize / controller.TextScale, color: color);
                    for (int button = 0; button < choice.Buttons.Length; button++)
                    {
                        ushort word = choice.Buttons[button];
                        if ((word & (word - 1)) == 0)
                        {
                            DrawPrompt(word, y, 36);
                        }
                        else
                        {
                            ushort first = (ushort)(word & -word);
                            DrawPrompt(first, y - 13, 30);
                            DrawPrompt((ushort)(word ^ first), y + 19, 30);
                        }

                        void DrawPrompt(ushort mask, float line, float height)
                        {
                            string prompt = controller.DuelPrompt(mask);
                            float promptWidth = canvas.MeasureText(prompt, fontSize * Scale, 4096 * Scale).Width / Scale;
                            float promptSize = fontSize * Math.Min(1, 66 / Math.Max(1, promptWidth));
                            Text(canvas, theme, prompt, 393 + button * 72, line, 66, height, promptSize / controller.TextScale, color: color);
                        }
                    }
                }
            }
            finally
            {
                canvas.PopClip();
            }
        }
        int timerHundredths = NativeBattleDuelRules.DisplayHundredths(state.RemainingTimer);
        int seconds = timerHundredths / 100;
        int hundredths = timerHundredths % 100;
        int blinkFrame = controller.NativeUiWindowFrame ?? (int)(controller.BattlePresentationSeconds * 4);
        byte modulation = seconds < 3 && (blinkFrame & 1) != 0 ? (byte)64 : (byte)128;
        // Icon111 has a +4 X sprite offset. Digit cells retain their size with 25% narrower gaps.
        canvas.Image(new UiImageSource(UiImageKind.Icon, 111), Rect(777, 525, 72, 24));
        canvas.ImageStretched(new UiImageSource(UiImageKind.SystemTimerDigit, seconds / 10) { RgbModulation = modulation }, Rect(777, 558, 45, 96));
        canvas.ImageStretched(new UiImageSource(UiImageKind.SystemTimerDigit, seconds % 10) { RgbModulation = modulation }, Rect(824.25f, 558, 45, 96));
        canvas.Image(new UiImageSource(UiImageKind.SystemTimerDigit, hundredths / 10) { RgbModulation = modulation }, Rect(873.75f, 588, 24, 48));
        canvas.Image(new UiImageSource(UiImageKind.SystemTimerDigit, hundredths % 10) { RgbModulation = modulation }, Rect(897.75f, 588, 24, 48));
    }
}
