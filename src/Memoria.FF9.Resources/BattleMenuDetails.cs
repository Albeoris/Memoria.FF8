namespace Memoria.FF9.Resources;

public sealed record BattleTargetPanel(HudLabel Caption, BattleTargetRow[] Rows);
public sealed record BattleTargetRow(HudLabel[] Values, HudBox[] Icons);

public sealed partial class Ff9Resources
{
    private readonly Dictionary<int, BattleTargetPanel> targetPanels = [];

    public BattleTargetPanel TargetPanel(int display)
    {
        if (targetPanels.TryGetValue(display, out BattleTargetPanel? panel))
        {
            return panel;
        }
        string name = display switch
        {
            1 => "HP Parameter Detail Panel",
            2 => "MP Parameter Detail Panel",
            3 => "Bad Status Detail Panel",
            4 => "Good Status Detail Panel",
            _ => throw new ArgumentOutOfRangeException(nameof(display))
        };
        HudNode container = BattleMenus.Child("Status Container");
        HudNode detail = container.Child(name);
        HudNode header = detail.Child("Caption Background");
        HudNode table = detail.Child("Table");
        var origin = BattleMenus.Position + container.Position + detail.Position;
        HudLabel caption = HudLabelAt(header.Child("Caption"), origin + header.Position);
        BattleTargetRow[] rows = table.Children.Select(Row).ToArray();
        if (rows.Length != BattleHud.Rows.Length || caption.Caption == null)
        {
            throw new InvalidDataException($"Invalid battle target panel '{name}'.");
        }
        panel = new BattleTargetPanel(caption, rows);
        targetPanels.Add(display, panel);
        return panel;

        BattleTargetRow Row(HudNode node)
        {
            var start = origin + table.Position + node.Position;
            if (display is 1 or 2)
            {
                return new BattleTargetRow([HudLabelAt(node.Child("Value"), start), HudLabelAt(node.Child("Slash"), start), HudLabelAt(node.Child("Max Value"), start)], []);
            }
            HudNode icons = node.Child("Table");
            return new BattleTargetRow([], icons.Children.Select(icon => HudSpriteAt(icon, start + icons.Position).Bounds).ToArray());
        }
    }
}
