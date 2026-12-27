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
    private readonly record struct ResultDrop(string Label, int Item = byte.MaxValue);
    private ResultDrop[] drops = [];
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
        Rectangle area = new HudViewport(bounds).Area(image.Bounds);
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
        List<ResultDrop> loot = [];
        foreach (var group in battle.Rewards.Items.GroupBy(id => id))
        {
            loot.Add(new ResultDrop($"{progress.ItemName(resources, group.Key)}   ×{group.Count()}", group.Key));
        }
        if (battle.Rewards.Card is int id)
        {
            loot.Add(new ResultDrop(progress.ItemName(resources, 512 + id)));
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
                loot.Add(new ResultDrop($"{battle.CharacterName(member)}   ★ {FieldMessages.PlainText(name)}"));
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
        int height = row * (DropsPerPage + 1) + margin * 2;
        int memberHeight = (bounds.Height - height - row - margin * 7) / 2;
        if (bounds.Width < margin * 8 || memberHeight < row * 2 + margin * 2)
        {
            return;
        }
        int width = (bounds.Width - 3 * margin) / 2;
        Rectangle experience = new(bounds.Left + margin, bounds.Top + margin, width, row + margin * 2);
        Rectangle points = new(experience.Right + margin, experience.Top, width, experience.Height);
        Rectangle items = new(experience.Left, bounds.Bottom - margin - height, width, height);
        Rectangle gil = new(points.Left, items.Top, width, height);
        DrawBackdrop(bounds, "Battle Result Container");
        Panel(experience);
        Panel(points);
        Panel(items);
        Panel(gil);
        float font = size * 0.9f;
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        Line(experience, 0, $"{labels["EXP"]}   {battle.Rewards.Experience:N0}", Accent);
        Line(points, 0, $"{labels["AP"]}   {battle.Rewards.AbilityPoints}", Accent);
        int index = 0;
        foreach (BattleUnit unit in battle.Units)
        {
            if (unit.Member is not { } member || unit.Expelled)
            {
                continue;
            }
            bool receives = battle.Rewards.Members.TryGetValue(member.Slot, out BattleMemberReward? gain);
            Rectangle card = new(index % 2 == 0 ? experience.Left : points.Left, experience.Bottom + margin + index / 2 * (memberHeight + margin), width, memberHeight);
            Panel(card);
            Rectangle portrait = DrawPortrait(member, card.Left + margin, card.Top + margin, memberHeight - margin * 2);
            string level = gain is { Levels: > 0 } ? $"{member.Level} ↑" : member.Level.ToString();
            string exp = receives ? $"+{gain!.Experience:N0}" : "—";
            int x = portrait.Right + margin;
            int y = card.Center.Y - row;
            int split = card.Right - card.Width / 3;
            DrawPartyLine(battle.CharacterName(member), font, x, y, split - margin / 2, receives ? Color.White : Color.Gray, card);
            DrawStat(labels["LvIcon"], level, font, split, y, card.Right - margin, gain is { Levels: > 0 } ? Accent : Color.White, card);
            DrawPartyLine($"{labels["EXP"]}   {exp}", font, x, card.Center.Y, card.Right - margin, Color.White, card);
            index++;
        }

        Line(gil, 0, labels["ReceivedGil"], Accent);
        DrawStat("icon_gil", $"+{battle.Rewards.Gil:N0}", font, gil.Left + margin, gil.Top + margin + row, gil.Right - margin, Color.White, gil);
        Line(items, 0, labels["ItemCaption"], Accent);
        if (drops.Length == 0)
        {
            Line(items, 1, labels["NoItemGet"], Color.White);
        }
        int start = resultPage * DropsPerPage;
        for (int i = start; i < Math.Min(drops.Length, start + DropsPerPage); i++)
        {
            ResultDrop drop = drops[i];
            int y = items.Top + margin + row * (1 + i - start);
            int x = items.Left + margin;
            if (drop.Item is >= 0 and < byte.MaxValue)
            {
                DrawItemIcon(drop.Item, new Rectangle(x, y, row, row));
                x += row;
            }
            DrawPartyLine(drop.Label, font, x, y, items.Right - margin, Color.White, items);
        }
        string page = drops.Length > DropsPerPage ? $"   {resultPage + 1}/{(drops.Length + DropsPerPage - 1) / DropsPerPage}" : "";
        Line(gil, DropsPerPage, $"{keyboard.BindingHint(ControlAction.Confirm)}   {labels["Confirm"]}{page}", Color.LightBlue);

        void Line(Rectangle panel, int line, string value, Color color)
        {
            DrawPartyLine(value, font, panel.Left + margin, panel.Top + margin + row * line, panel.Right - margin, color, panel);
        }
    }
}
