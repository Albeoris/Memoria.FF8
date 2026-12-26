using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private Ff9Battle? result;
    private int resultTicks;
    private int resultPage;
    private int resultPageTicks;
    private string[] drops = [];
    private bool canContinue;
    private double gameOverAlpha;
    private bool leavingGameOver;

    public bool AdvanceGameOver(TimeSpan elapsed, bool confirm)
    {
        if (gameOverAlpha == 1 && confirm)
        {
            leavingGameOver = true;
        }
        double delta = elapsed.TotalSeconds;
        gameOverAlpha = Math.Clamp(gameOverAlpha + (leavingGameOver ? -delta : delta), 0, 1);
        return leavingGameOver && gameOverAlpha == 0;
    }

    private void DrawGameOver(Rectangle bounds)
    {
        HudImage image = resources.GameOverImage;
        Rectangle area = new BattleViewport(bounds).Area(image.Bounds);
        batch.Draw(UiTexture(image.Texture), area, Color.White * (float)gameOverAlpha);
    }

    public bool ShowingResult => result != null;
    private int ResultDelay => result == null ? 0 : combat.ResultDelay(result);

    public void ShowResult(Ff9Battle battle, GameProgress progress)
    {
        if (!battle.Finished)
        {
            return;
        }

        result = battle;
        resultTicks = 0;
        resultPage = 0;
        resultPageTicks = 0;
        canContinue = false;
        renderedTick = -1;
        drops = [];
        if (!battle.Rewards.Paid)
        {
            return;
        }
        List<string> loot = [];
        foreach (var group in battle.Rewards.Items.GroupBy(id => id))
        {
            loot.Add($"{progress.ItemName(resources, group.Key)}   ×{group.Count()}");
        }
        if (battle.Rewards.Card is int id)
        {
            loot.Add(progress.ItemName(resources, 512 + id));
        }
        foreach (BattleUnit unit in battle.Units)
        {
            if (unit.Member is not { } member || !battle.Rewards.Members.TryGetValue(member.Slot, out BattleMemberReward? gain))
            {
                continue;
            }
            foreach (int ability in gain.Mastered)
            {
                string name = ability < resources.AbilityNames.Count ? resources.AbilityNames[ability] : resources.SupportNames[ability - resources.AbilityNames.Count];
                loot.Add($"{battle.CharacterName(member)}   ★ {FieldMessages.PlainText(name)}");
            }
        }
        drops = loot.ToArray();
    }

    public void AdvanceResult(FieldInput input, bool automatic)
    {
        if (result == null)
        {
            return;
        }
        resultTicks++;
        renderedTick = -1;
        bool pressed = (input.Buttons & (Ff9Session.ConfirmButton | Ff9Session.CancelButton)) != 0;
        bool trigger = canContinue && pressed;
        canContinue = !pressed;
        if (resultTicks < ResultDelay)
        {
            return;
        }
        if (!result.Rewards.Paid)
        {
            result = null;
            return;
        }
        resultPageTicks++;
        if (!trigger && (!automatic || resultPageTicks < Ff9Session.FieldTicksPerSecond * 2))
        {
            return;
        }
        resultPageTicks = 0;
        if (++resultPage * DropsPerPage >= drops.Length)
        {
            result = null;
            drops = [];
        }
    }

    private const int DropsPerPage = 5;

    private void DrawResult(Ff9Battle battle, KeyboardInput keyboard, Rectangle bounds, int margin, float size)
    {
        if (resultTicks < ResultDelay)
        {
            return;
        }
        int row = (int)Math.Ceiling(size * 1.28f);
        int height = row * 7 + margin * 2;
        if (bounds.Width < margin * 8 || bounds.Height < height)
        {
            return;
        }
        int width = (bounds.Width - 3 * margin) / 2;
        Rectangle party = new(bounds.Left + margin, bounds.Bottom - margin - height, width, height);
        Rectangle items = new(party.Right + margin, party.Top, width, height);
        Panel(party, margin);
        Panel(items, margin);
        float font = size * 0.9f;
        Line(party, 0, $"EXP   {battle.Rewards.Experience:N0}        AP   {battle.Rewards.AbilityPoints}", Accent);
        int memberRow = 1;
        foreach (BattleUnit unit in battle.Units)
        {
            if (unit.Member is not { } member || unit.Expelled)
            {
                continue;
            }
            bool receives = battle.Rewards.Members.TryGetValue(member.Slot, out BattleMemberReward? gain);
            string level = gain is { Levels: > 0 } ? $"Lv {member.Level} ↑" : $"Lv {member.Level}";
            string exp = receives ? $"+{gain!.Experience:N0}" : "—";
            Line(party, memberRow, battle.CharacterName(member), receives ? Color.White : Color.Gray);
            Line(party, memberRow, level, gain is { Levels: > 0 } ? Accent : Color.White, 0.43f);
            Line(party, memberRow, exp, Color.White, 0.72f);
            memberRow++;
        }

        Line(items, 0, $"+{battle.Rewards.Gil:N0} Gil", Accent);
        int start = resultPage * DropsPerPage;
        for (int i = start; i < Math.Min(drops.Length, start + DropsPerPage); i++)
        {
            Line(items, 1 + i - start, drops[i], Color.White);
        }
        string action = start + DropsPerPage < drops.Length ? "Next" : "Continue";
        Line(items, 6, $"{keyboard.BindingHint(ControlAction.Confirm)}   {action}", Color.LightBlue);

        void Line(Rectangle panel, int index, string value, Color color, float column = 0)
        {
            text.DrawLineClipped(batch, value, font, new Vector2(panel.Left + margin + width * column, panel.Top + margin + row * index), color, panel);
        }
    }
}
