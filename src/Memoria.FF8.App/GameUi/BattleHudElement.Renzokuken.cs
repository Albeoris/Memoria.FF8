using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed partial class BattleHudElement
{
    private void DrawNativeRenzokuken(IUiCanvas canvas, UiTheme theme, BattleNativeRenzokukenGauge gauge)
    {
        theme.Panel(canvas, Rect(24, 513, 912, 123));
        UiRect track = Rect(45, 546, 870, 66);
        canvas.Fill(track, new UiColor(12, 16, 24, 220));
        canvas.PushClip(track);
        try
        {
            canvas.Fill(Rect(132, 546, 156, 66), new UiColor(88, 94, 103, 128));
            foreach (BattleNativeRenzokukenGaugeBar bar in gauge.Bars)
            {
                canvas.Fill(Rect(3 * bar.X, 546, 192, 66), bar.NearTriggerZone ? new UiColor(162, 176, 0, 100) : new UiColor(78, 60, 191, 100));
                canvas.Fill(Rect(3 * bar.X, 546, 12, 66), bar.NearTriggerZone ? new UiColor(54, 58, 0) : new UiColor(26, 20, 63));
            }
            if (gauge.TriggerFlashRemaining > 0)
            {
                canvas.Fill(Rect(132, 546, 156, 66), new UiColor(245, 220, 95, (byte)(7 * gauge.TriggerFlashRemaining)));
            }
            UiColor cue = gauge.TriggerWindowOpen ? new UiColor(255, 235, 140) : theme.Muted;
            canvas.Fill(Rect(132, 546, 5, 66), cue);
            canvas.Fill(Rect(283, 546, 5, 66), cue);
        }
        finally
        {
            canvas.PopClip();
        }

        string title = gauge.TriggerWindowOpen
            ? controller.FormatSystemText("battle.ui.presentnativeshot.renzokuken.trigger.hit", "Renzokuken · {0}: Trigger · Hit {1}", ButtonPromptText.Mark(controller.GunbladeBindingHint), gauge.ContactIndex)
            : controller.SystemText("battle.ui.presentnativeshot.renzokuken", "Renzokuken");
        canvas.Text(title, 21 * Scale * controller.TextScale, Rect(45, 512, 870, 34), theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
    }
}
