using System.Globalization;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Point2 = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private void DrawBattleInteraction(IBattleGuestInteraction interaction, KeyboardInput keyboard, Rectangle bounds)
    {
        HudViewport viewport = new(bounds);
        BattleMenuFrame frame = resources.BattleCommands.Commands;
        DrawMenuFrame(viewport, frame);
        HudLabel title = frame.Captions[0];
        DrawHudLabel(viewport, title, default, $"{interaction.Name}   {interaction.Value}", Color.White);
        if (interaction is IBattleInteractionHints prompts)
        {
            int line = 0;
            foreach (string hint in prompts.Hints(keyboard))
            {
                DrawHudLabel(viewport, title, new Point2(0, -title.Bounds.Size.Y * ++line), hint, Color.LightBlue);
            }
            return;
        }
        if (interaction is IBattleGuestChoice choice)
        {
            string choices = $"{keyboard.BindingHint(ControlAction.Cancel)} ↩";
            if (choice.CanCycle)
            {
                choices = $"{keyboard.BindingHint(ControlAction.Card)} ↻   {choices}";
            }
            if (interaction.AcceptsInput)
            {
                choices = $"{keyboard.BindingHint(ControlAction.Confirm)} OK   {choices}";
            }
            DrawHudLabel(viewport, title, new Point2(0, -title.Bounds.Size.Y * 2), choices, interaction.Warning ? Color.Red : Color.LightBlue);
            return;
        }
        string controls = keyboard.BindingHint(ControlAction.Card);
        if (interaction.RequiresMenu)
        {
            controls = $"{keyboard.BindingHint(ControlAction.Menu)} + {controls}";
        }
        string action = interaction.Warning ? "×" : interaction.AcceptsInput ? controls : "…";
        DrawHudLabel(viewport, title, new Point2(0, -title.Bounds.Size.Y * 2), action, interaction.Warning ? Color.Red : Color.LightBlue);
    }

    private void DrawBattleCommands(Ff9Battle battle, GameProgress progress, KeyboardInput keyboard, Rectangle bounds, int gap, string confirm, string cancel)
    {
        HudViewport viewport = new(bounds);
        BattleCommandHud hud = resources.BattleCommands;
        int command = battle.SelectedCommand;
        bool list = !battle.SelectingCommand && !battle.ChoosingTarget && battle.CommandHasList;
        if (battle.ChoosingTarget)
        {
            DrawTargetTable(viewport, battle, hud);
        }
        else if (list)
        {
            DrawBattleChoices(viewport, battle, progress, command);
        }
        else
        {
            DrawCommandColumn(viewport, battle, hud);
        }

        int mask = battle.ChoosingTarget ? battle.SelectedMask : 0;
        foreach (BattleUnit unit in battle.Units)
        {
            if ((mask & unit.Mask) == 0 || unit.Hidden)
            {
                continue;
            }
            var anchor = combat.ActorCenter(unit.Slot);
            general.Draw(batch, "cursor_hand_choice", new Rectangle(bounds.Left + (int)anchor.X - 4 * gap, bounds.Top + (int)anchor.Y - gap, 4 * gap, 2 * gap));
        }

        string action = battle.SelectingCommand ? CommandName(battle, command) : battle.SelectedGuestCommand?.DisplayName ?? ActionName(progress, battle.SelectedAction, battle.SelectedAbility);
        string hint = battle.SelectingCommand && command is not (4 or 7) ? $"{confirm}  {action}" : $"{confirm}  {action}     {cancel}  ↩";
        if (battle.MenuSwitchTarget?.Member is { } next)
        {
            hint += $"     {keyboard.BindingHint(ControlAction.Menu)}  →  {battle.CharacterName(next)}";
        }
        if (battle.ChoosingTarget && battle.CanGroup)
        {
            string card = keyboard.BindingHint(ControlAction.Card);
            string target = resources.InterfaceText[battle.GroupSelected ? "BattleTargetHelpIndividual" : "BattleTargetHelpAll"];
            hint += $"     {card}  {target}";
        }
        if (!battle.SelectingCommand && battle.SelectedGuestCommand?.UnavailableReason is string reason)
        {
            hint = reason;
        }
        HudLabel caption = hud.Commands.Captions[0];
        DrawHudLabel(viewport, caption, new Point2(0, caption.Bounds.Size.Y * (list ? 2 : 1)), hint, Color.LightBlue);
        if (battle.HelpVisible && battle.BattleMessage == null)
        {
            string help = BattleHelp(battle);
            if (help.Length > 0)
            {
                DrawPanel(help, bounds, bounds.Top + gap, gap, caption.FontSize * viewport.Scale, Color.White, atTop: true, dialog: true);
            }
        }
    }

    private string BattleHelp(Ff9Battle battle)
    {
        if (battle.SelectingCommand)
        {
            return FieldMessages.PlainText(resources.CommandHelp[battle.SelectedCommand]);
        }
        if (battle.ChoosingTarget)
        {
            string key = battle.TargetCursor switch
            {
                1 => "BattleTargetHelpIndividualPC",
                2 => "BattleTargetHelpIndividualNPC",
                3 => battle.GroupSelected ? "BattleTargetHelpMultiM" : "BattleTargetHelpMultiS",
                4 => battle.GroupSelected ? "BattleTargetHelpMultiPCM" : "BattleTargetHelpMultiPCS",
                5 => battle.GroupSelected ? "BattleTargetHelpMultiNPCM" : "BattleTargetHelpMultiNPCS",
                6 => "BattleTargetHelpAll",
                7 => "BattleTargetHelpAllPC",
                8 => "BattleTargetHelpAllNPC",
                9 => "BattleTargetHelpRand",
                10 => "BattleTargetHelpRandPC",
                11 => "BattleTargetHelpRandNPC",
                12 => "BattleTargetHelpWhole",
                13 => "BattleTargetHelpSelf",
                _ => "BattleTargetHelpIndividual"
            };
            string line = FieldMessages.PlainText(resources.InterfaceText[key]);
            if (battle.TargetCursor is >= 6 and <= 12 || battle.GroupSelected || battle.SelectedTarget < 0)
            {
                return line;
            }
            BattleUnit target = battle.Units.First(unit => unit.Slot == battle.SelectedTarget);
            return $"{line}\n{TargetName(battle, target)}";
        }
        if (battle.SelectedGuestCommand is { } guest)
        {
            return guest.UnavailableReason ?? guest.DisplayName;
        }
        int index = battle.SelectedAbility;
        if (index < 0)
        {
            return string.Empty;
        }
        return FieldMessages.PlainText(battle.SelectedAction is BattleActionKind.Item or BattleActionKind.Throw ? resources.BattleItemHelp[index] : resources.AbilityHelp[index]);
    }

    private string CommandName(Ff9Battle battle, int id)
    {
        if (id == 1 && battle.ReadySlot is int owner && battle.Units.First(unit => unit.Slot == owner).Guest?.WeaponCommand is { } replacement)
        {
            return replacement.Name;
        }
        return FieldMessages.PlainText(resources.CommandNames[id]);
    }

    private void DrawCommandColumn(HudViewport viewport, Ff9Battle battle, BattleCommandHud hud)
    {
        BattleMenuFrame frame = hud.Commands;
        BattleMenuButton button = hud.Buttons[0];
        float width = button.Highlight.Bounds.Size.X;
        float center = button.Highlight.Bounds.Center.X;
        HudBox body = Column(frame.Body.Bounds);
        windows.DrawTiled(batch, frame.Body.Sprite, viewport.Area(body), viewport.Scale);
        windows.DrawSliced(batch, frame.Border.Sprite, viewport.Area(Column(frame.Border.Bounds)), viewport.Scale);
        string title = $"← {CommandName(battle, 7)}    {resources.InterfaceText[battle.TranceMenu ? "TranceCaption" : "CommandCaption"]}    {CommandName(battle, 4)} →";
        DrawHudLabel(viewport, frame.Captions[0], default, title, battle.TranceMenu ? Color.LightPink : Color.White);

        Span<int> rows = stackalloc int[Ff9Battle.CommandRowCount];
        int count = 0;
        for (int row = 0; row < rows.Length; row++)
        {
            int command = battle.CommandRow(row);
            if (command > 0)
            {
                rows[count++] = command;
            }
        }
        float height = body.Size.Y / count;
        for (int row = 0; row < count; row++)
        {
            bool selected = battle.SelectedCommandRow == rows[row];
            int id = selected ? battle.SelectedCommand : rows[row];
            bool enabled = battle.CommandEnabled(id) && (battle.Choices.Count == 0 || battle.Choices.Any(choice => choice.CommandId == id));
            Point2 position = new(center, body.Center.Y + body.Size.Y / 2 - (row + 0.5f) * height);
            Rectangle area = viewport.Area(new HudBox(position, new Point2(width, height)));
            if (selected)
            {
                windows.Draw(batch, button.Highlight.Sprite, area);
                DrawBattleHand(area);
            }
            DrawHudLabel(viewport, button.Label, position - button.Label.Bounds.Center, CommandName(battle, id), !enabled ? Color.Gray : selected ? Color.White : null);
        }

        HudBox Column(HudBox box)
        {
            return new(new Point2(center, box.Center.Y), new Point2(width + box.Size.X - frame.Body.Bounds.Size.X, box.Size.Y));
        }
    }

    private void DrawMenuFrame(HudViewport viewport, BattleMenuFrame frame)
    {
        windows.DrawTiled(batch, frame.Body.Sprite, viewport.Area(frame.Body.Bounds), viewport.Scale);
        windows.DrawSliced(batch, frame.Border.Sprite, viewport.Area(frame.Border.Bounds), viewport.Scale);
        foreach (HudLabel caption in frame.Captions)
        {
            if (caption.Caption != null)
            {
                DrawHudLabel(viewport, caption, default, caption.Caption);
            }
        }
    }

    private void DrawTargetTable(HudViewport viewport, Ff9Battle battle, BattleCommandHud hud)
    {
        DrawMenuFrame(viewport, hud.Targets);
        int mask = battle.SelectedMask;
        int ally = 0;
        int enemy = 0;
        foreach (BattleUnit unit in battle.Units)
        {
            if (!unit.Active || !unit.Targetable || unit.Expelled)
            {
                continue;
            }
            BattleMenuButton button = unit.Member != null ? hud.Allies[ally++] : hud.Enemies[enemy++];
            bool selected = (mask & unit.Mask) != 0;
            Color? color = !battle.IsSelectable(unit) ? Color.Gray : selected ? Color.White : null;
            if (unit.IsPlayer && unit.Hp * 6 <= unit.MaxHp)
            {
                color = unit.Alive ? Color.Yellow : Color.IndianRed;
            }
            DrawMenuButton(viewport, button, TargetName(battle, unit), color, selected);
        }
    }

    private static string TargetName(Ff9Battle battle, BattleUnit unit)
    {
        if (unit.Member is PartyMember member)
        {
            return battle.CharacterName(member);
        }
        int index = battle.Resources.Scene.Patterns[battle.PatternIndex].Spawns[unit.Slot - 4].MonsterIndex;
        return FieldMessages.PlainText(battle.Resources.Messages[index]);
    }

    private void DrawMenuButton(HudViewport viewport, BattleMenuButton button, string name, Color? color, bool selected)
    {
        Rectangle area = viewport.Area(button.Highlight.Bounds);
        if (selected)
        {
            windows.Draw(batch, button.Highlight.Sprite, area);
        }
        windows.DrawSliced(batch, button.Border.Sprite, viewport.Area(button.Border.Bounds), viewport.Scale);
        DrawHudLabel(viewport, button.Label, default, name, color);
        if (selected)
        {
            DrawBattleHand(area);
        }
    }

    private void DrawBattleHand(Rectangle area)
    {
        int height = Math.Max(1, area.Height * 2 / 3);
        int width = general.WidthForHeight("cursor_hand_choice", height);
        general.Draw(batch, "cursor_hand_choice", new Rectangle(area.Left - width / 2, area.Center.Y - height / 2, width, height));
    }

    private void DrawBattleChoices(HudViewport viewport, Ff9Battle battle, GameProgress progress, int command)
    {
        bool items = command is 14 or 15;
        BattleChoiceHud list = items ? resources.BattleItems : resources.BattleAbilities;
        DrawMenuFrame(viewport, list.Frame);
        general.DrawSliced(batch, list.Header.Sprite, viewport.Area(list.Header.Bounds), viewport.Scale);
        IReadOnlyList<BattleChoice> choices = battle.Choices;
        int selected = battle.ChoiceIndex;
        int first = selected;
        int last = selected;
        while (first > 0 && choices[first - 1].CommandId == command)
        {
            first--;
        }
        while (last + 1 < choices.Count && choices[last + 1].CommandId == command)
        {
            last++;
        }

        HudBox body = list.Frame.Body.Bounds;
        int rows = list.VisibleRows;
        int start = Math.Clamp(first + battle.ListStart, Math.Max(first, selected - rows + 1), Math.Min(selected, Math.Max(first, last - rows + 1)));
        for (int i = start; i <= last && i < start + rows; i++)
        {
            Point2 origin = body.Center + new Point2(0, body.Size.Y / 2 - (i - start + 0.5f) * list.RowHeight);
            BattleChoice choice = choices[i];
            Rectangle area = viewport.Area(list.Highlight.Bounds, origin);
            if (selected == i)
            {
                windows.Draw(batch, list.Highlight.Sprite, area);
            }
            windows.DrawSliced(batch, list.Border.Sprite, viewport.Area(list.Border.Bounds, origin), viewport.Scale);
            if (choice.Ability < 0)
            {
                if (selected == i)
                {
                    DrawBattleHand(area);
                }
                continue;
            }
            if (list.Icon is HudSprite icon)
            {
                DrawItemIcon(choice.Ability, viewport.Area(icon.Bounds, origin));
            }

            Color? color = !battle.ChoiceAvailable(choice) ? Color.Gray : selected == i ? Color.White : null;
            DrawHudLabel(viewport, list.Name, origin, choice.Guest?.DisplayName ?? ActionName(progress, choice.Kind, choice.Ability), color);
            int cost = items ? battle.AvailableItemCount(choice.Ability) : choice.Guest?.Stock != null && choice.Cost == 0 ? choice.Guest.Stock() : choice.Cost;
            string label = choice.Guest?.CompletionHpCost != null ? $"{cost} HP" : !items && choice.Guest == null && cost == 0 ? string.Empty : cost.ToString(CultureInfo.InvariantCulture);
            DrawHudLabel(viewport, list.Cost, origin, label, color);
            if (selected == i)
            {
                DrawBattleHand(area);
            }
        }

        if (start > first)
        {
            general.Draw(batch, list.Up.Sprite, viewport.Area(list.Up.Bounds));
        }
        if (start + rows <= last)
        {
            general.Draw(batch, list.Down.Sprite, viewport.Area(list.Down.Bounds));
        }
        HudLabel title = resources.BattleCommands.Commands.Captions[0];
        string commandName = FieldMessages.PlainText(resources.CommandNames[command]);
        string page = Ff9Battle.DoubleCast(command) ? battle.SecondCast ? "2/2" : "1/2" : $"{selected - first + 1}/{last - first + 1}";
        DrawHudLabel(viewport, title, new Point2(0, title.Bounds.Size.Y), $"↑  {commandName}  ↓   {page}", Color.White);
    }
}
