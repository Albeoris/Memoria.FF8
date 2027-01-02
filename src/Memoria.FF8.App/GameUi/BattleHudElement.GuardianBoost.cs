using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed partial class BattleHudElement
{
    private void DrawNativeGuardianBoost(IUiCanvas canvas, UiTheme theme, NativeBattleGuardianBoost boost)
    {
        UiRect panel = Rect(30, 530, 330, 82);
        theme.Panel(canvas, panel, controller.SystemText("battle.ui.boost.title", "GF Boost"), 18 * Scale * controller.TextScale);
        string percent = controller.FormatSystemText("battle.ui.boost.percent", "{0}%", boost.DisplayPercent);
        BattleHudLayout.DrawVitalNumber(canvas, percent, 30 * Scale * controller.TextScale, Rect(48, 552, 110, 42), theme.Foreground);
        string prompt = boost.Phase == 4
            ? boost.Window == 0 ? controller.SystemText("battle.ui.boost.stop", "STOP") : controller.FormatSystemText("battle.ui.boost.press", "{0}: PRESS", ButtonPromptText.Mark(controller.NativeButtonBindingHint(0x80)))
            : controller.SystemText("battle.ui.boost.wait", "WAIT");
        byte cross = boost.CrossOpacity;
        if (cross != 0)
        {
            canvas.Text("X", 28 * Scale, Rect(158, 552, 30, 42), new UiColor(255, 96, 96, cross), UiAlignment.Center, UiTextFlow.SingleLine);
        }
        UiRect promptBounds = cross == 0 ? Rect(170, 552, 172, 42) : Rect(190, 552, 152, 42);
        float font = UiTextFit.FontSize(canvas, prompt, 22 * Scale * controller.TextScale, promptBounds, wrap: false);
        canvas.Text(prompt, font, promptBounds, boost.Phase == 4 && boost.Window == 0 ? new UiColor(255, 96, 96) : theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
    }
}
