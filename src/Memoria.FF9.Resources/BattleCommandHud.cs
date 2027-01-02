using System.Numerics;

namespace Memoria.FF9.Resources;

public sealed record BattleMenuFrame(HudSprite Border, HudSprite Body, HudLabel[] Captions);
public sealed record BattleMenuButton(HudLabel Label, HudSprite Highlight, HudSprite Border);
public sealed record BattleCommandHud(BattleMenuFrame Commands, BattleMenuButton[] Buttons, BattleMenuFrame Targets, BattleMenuButton[] Enemies, BattleMenuButton[] Allies);
public sealed record BattleChoiceHud(BattleMenuFrame Frame, HudSprite Header, HudSprite Up, HudSprite Down, HudLabel Name, HudLabel Cost, HudSprite Highlight, HudSprite Border, HudSprite? Icon, float RowHeight)
{
    public int VisibleRows => (int)(Frame.Body.Bounds.Size.Y / RowHeight);
}

public sealed partial class Ff9Resources
{
    private BattleCommandHud? battleCommands;
    private BattleChoiceHud? battleAbilities;
    private BattleChoiceHud? battleItems;

    public BattleCommandHud BattleCommands => battleCommands ??= ReadBattleCommands();
    public BattleChoiceHud BattleAbilities => battleAbilities ??= ReadBattleChoices("Ability Panel", false);
    public BattleChoiceHud BattleItems => battleItems ??= ReadBattleChoices("Item Panel", true);

    private HudNode BattleMenus => ReadHud("Battle HUD Container").Child("All Menu Panel");

    private BattleCommandHud ReadBattleCommands()
    {
        HudNode commands = BattleMenus.Child("Command Panel");
        HudNode targets = BattleMenus.Child("Target Panel");
        Vector2 commandOrigin = BattleMenus.Position + commands.Position;
        Vector2 targetOrigin = BattleMenus.Position + targets.Position;
        BattleMenuButton[] buttons = new[] { "Attack", "Defend", "Skill 1", "Skill 2", "Item", "Change" }
            .Select(name => Button(commands.Child(name), commandOrigin)).ToArray();
        return new BattleCommandHud(Frame(commands, commandOrigin), buttons, Frame(targets, targetOrigin), Column("Enemy Table"), Column("Player Table"));

        BattleMenuButton Button(HudNode node, Vector2 origin)
        {
            Vector2 start = origin + node.Position;
            HudNode background = node.Child("Thin Background");
            return new BattleMenuButton(HudLabelAt(node.Child("Label"), start), HudSpriteAt(node.Child("Highlight"), start),
                HudSpriteAt(background.Child("Border"), start + background.Position));
        }

        BattleMenuButton[] Column(string name)
        {
            HudNode table = targets.Child(name);
            if (table.Children.Count != 4)
            {
                throw new InvalidDataException($"Invalid battle target count in '{name}'.");
            }
            return table.Children.Select(node => Button(node, targetOrigin + table.Position)).ToArray();
        }

        BattleMenuFrame Frame(HudNode panel, Vector2 origin)
        {
            HudNode frame = panel.Child("Frame Background");
            Vector2 start = origin + frame.Position;
            HudLabel[] captions = frame.Children.Where(node => node.Name == "Caption").Select(node => HudLabelAt(node, start)).ToArray();
            return new BattleMenuFrame(HudSpriteAt(frame.Child("Border"), start), HudSpriteAt(frame.Child("Body"), start), captions);
        }
    }

    private BattleChoiceHud ReadBattleChoices(string name, bool items)
    {
        HudNode panel = BattleMenus.Child(name);
        HudNode list = panel.Child("SubPanel");
        HudNode template = list.RowTemplate;
        HudNode content = items ? template : template.Child("Content");
        HudNode background = template.Child("Thin Background");
        float height = list.Component("RecycleListPopulator")["cellHeight"].Single();
        HudNode header = panel.Child("Caption Background");
        HudNode captions = header.Child("Panel");
        HudNode scroll = panel.Child("Scroll Button");
        Vector2 origin = BattleMenus.Position + panel.Position;
        Vector2 start = origin + header.Position;
        HudLabel[] labels = captions.Children.Where(node => node.Name == "Caption").Select(node => HudLabelAt(node, start + captions.Position)).ToArray();
        BattleMenuFrame frame = new(HudSpriteAt(header.Child("Border"), start), HudSpriteAt(header.Child("Body"), start), labels);
        if (!float.IsFinite(height) || height < 1 || height > frame.Body.Bounds.Size.Y || labels.Length != 2)
        {
            throw new InvalidDataException($"Invalid row geometry in '{name}'.");
        }
        return new BattleChoiceHud(frame, HudSpriteAt(header.Child("Top Border"), start),
            HudSpriteAt(scroll.Child("Up"), origin + scroll.Position), HudSpriteAt(scroll.Child("Down"), origin + scroll.Position),
            HudLabelAt(content.Child("Name")), HudLabelAt(content.Child("Cost")), HudSpriteAt(content.Child("Highlight")),
            HudSpriteAt(background.Child("Border"), background.Position), items ? HudSpriteAt(content.Child("Icon")) : null, height);
    }
}
