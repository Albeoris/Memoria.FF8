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
        bool shortcut = battle.Choices.Count == 0;
        bool list = !shortcut && !battle.ChoosingTarget && (command is 14 or 15 || battle.SelectedGuestCommand is not null || resources.Party.Commands[command].Abilities.Length > 0);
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
            DrawMenuFrame(viewport, hud.Commands);
            string title = resources.InterfaceText["CommandCaption"];
            title = shortcut
                ? $"{keyboard.BindingHint(ControlAction.Menu)}  {title}    ↑  {resources.InterfaceText["Magic"]}    ↓  {resources.InterfaceText["ItemCaption"]}"
                : $"←  {title}  →";
            DrawHudLabel(viewport, hud.Commands.Captions[0], default, title, Color.White);
            for (int i = 0; i < hud.Buttons.Length; i++)
            {
                int id = battle.CommandAt(i);
                bool selected = command == id;
                bool available = id > 0 && (battle.Choices.Count == 0 || battle.Choices.Any(choice => choice.CommandId == id));
                string name = id > 0 ? FieldMessages.PlainText(resources.CommandNames[id]) : "";
                if (id == 1 && battle.ReadySlot is int owner && battle.Units.First(unit => unit.Slot == owner).Guest?.WeaponCommand is { } replacement)
                {
                    name = replacement.Name;
                }
                DrawMenuButton(viewport, hud.Buttons[i], name, available, selected);
            }
        }

        int mask = battle.SelectedMask;
        foreach (BattleUnit unit in battle.Units)
        {
            if ((mask & unit.Mask) == 0 || unit.Hidden)
            {
                continue;
            }
            var anchor = combat.ActorCenter(unit.Slot);
            general.Draw(batch, "cursor_hand_choice", new Rectangle(bounds.Left + (int)anchor.X - 4 * gap, bounds.Top + (int)anchor.Y - gap, 4 * gap, 2 * gap));
        }

        string action = battle.SelectedGuestCommand?.DisplayName ?? ActionName(progress, battle.SelectedAction, battle.SelectedAbility);
        string back = shortcut ? FieldMessages.PlainText(resources.CommandNames[4]) : "↩";
        string hint = $"{confirm}  {action}     {cancel}  {back}";
        if (battle.MenuSwitchTarget?.Member is { } next)
        {
            hint += $"     {keyboard.BindingHint(ControlAction.Menu)}  →  {battle.CharacterName(next)}";
        }
        if ((shortcut || battle.ChoosingTarget) && battle.CanGroup)
        {
            string card = keyboard.BindingHint(ControlAction.Card);
            string group = shortcut ? $"{card}+{confirm}" : card;
            string target = resources.InterfaceText[!shortcut && battle.GroupSelected ? "BattleTargetHelpIndividual" : "BattleTargetHelpAll"];
            hint += $"     {group}  {target}";
        }
        if (battle.SelectedGuestCommand?.UnavailableReason is string reason)
        {
            hint = reason;
        }
        HudLabel caption = hud.Commands.Captions[0];
        DrawHudLabel(viewport, caption, new Point2(0, caption.Bounds.Size.Y * (list ? 2 : 1)), hint, Color.LightBlue);
    }

    private void DrawMenuFrame(HudViewport viewport, BattleMenuFrame frame)
    {
        windows.Draw(batch, frame.Body.Sprite, viewport.Area(frame.Body.Bounds));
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
            BattleMenuButton button;
            string name;
            if (unit.Member is PartyMember member)
            {
                button = hud.Allies[ally++];
                name = battle.CharacterName(member);
            }
            else
            {
                button = hud.Enemies[enemy++];
                int index = battle.Resources.Scene.Patterns[battle.PatternIndex].Spawns[unit.Slot - 4].MonsterIndex;
                name = FieldMessages.PlainText(battle.Resources.Messages[index]);
            }
            DrawMenuButton(viewport, button, name, battle.IsSelectable(unit), (mask & unit.Mask) != 0);
        }
    }

    private void DrawMenuButton(HudViewport viewport, BattleMenuButton button, string name, bool enabled, bool selected)
    {
        Rectangle area = viewport.Area(button.Highlight.Bounds);
        if (selected)
        {
            windows.Draw(batch, button.Highlight.Sprite, area);
        }
        windows.DrawSliced(batch, button.Border.Sprite, viewport.Area(button.Border.Bounds), viewport.Scale);
        DrawHudLabel(viewport, button.Label, default, name, !enabled ? Color.Gray : selected ? Color.White : null);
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
        int rows = (int)(body.Size.Y / list.RowHeight);
        int start = Math.Clamp(selected - rows / 2, first, Math.Max(first, last - rows + 1));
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
            if (list.Icon is HudSprite icon)
            {
                ItemData data = resources.Party.Items[choice.Ability];
                IconSheet().Draw(batch, $"item{data.Shape:D2}_{data.Color:D2}", viewport.Area(icon.Bounds, origin));
            }

            Color? color = selected == i ? Color.White : null;
            DrawHudLabel(viewport, list.Name, origin, choice.Guest?.DisplayName ?? ActionName(progress, choice.Kind, choice.Ability), color);
            int cost = items ? battle.AvailableItemCount(choice.Ability) : choice.Guest?.Stock != null && choice.Cost == 0 ? choice.Guest.Stock() : choice.Cost;
            string label = choice.Guest?.CompletionHpCost != null ? $"{cost} HP" : cost.ToString(CultureInfo.InvariantCulture);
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
        string page = battle.SecondCast ? "2/2" : $"{selected - first + 1}/{last - first + 1}";
        DrawHudLabel(viewport, title, new Point2(0, title.Bounds.Size.Y), $"←  {commandName}  →   {page}", Color.White);
    }
}
