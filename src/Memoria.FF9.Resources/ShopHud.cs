using System.Numerics;

namespace Memoria.FF9.Resources;

public sealed record ShopPanel(HudSprite Border, HudSprite Body, HudSprite? Header, HudLabel[] Captions);
public sealed record ShopList(ShopPanel Panel, HudSprite Up, HudSprite Down, HudSprite Icon, HudLabel Name, HudLabel Price, HudSprite Highlight, HudSprite Border, float RowHeight);
public sealed record ShopValue(HudLabel Label, HudLabel Value);
public sealed record ShopDialog(ShopPanel Panel, HudSprite Icon, HudLabel Name, HudLabel Count, HudSprite Divider, HudLabel Quantity, HudLabel Decrease, HudLabel Increase, ShopValue Price, HudLabel Confirm, HudLabel Cancel);
public sealed record ShopHud(ShopPanel Title, HudLabel Mode, ShopPanel Help, HudLabel Prompt, ShopList List, ShopPanel Info, ShopValue Funds, ShopValue Stock, ShopValue Equipped, ShopPanel Controls, ShopDialog Dialog);

public sealed partial class Ff9Resources
{
    private ShopHud? shopHud;
    public ShopHud ShopHud => shopHud ??= ReadShopHud();

    private ShopHud ReadShopHud()
    {
        HudNode root = UiRoot.Child("Shop Container");
        HudNode title = root.Child("SubMenu Panel");
        HudNode help = root.Child("Help Panel");
        HudNode shop = root.Child("Item Shop Container");
        HudNode list = shop.Child("Shop Item List");
        HudNode scroll = list.Child("Scroll Button");
        HudNode rows = list.Child("SubPanel");
        HudNode template = rows.RowTemplate;
        HudNode background = template.Child("Thin Background");
        HudNode info = shop.Child("Info Panel");
        HudNode controls = root.Child("Control Panel").Child("Non Synthesis Control Panel");
        HudNode dialog = root.Child("Confirm Dialog Panel").Child("Set Quantity Dialog");
        HudNode item = dialog.Child("Item Panel");
        HudNode quantity = dialog.Child("Quantity Panel");

        ShopPanel panel = Panel(list);
        float height = rows.Component("RecycleListPopulator")["cellHeight"].Single();
        if (!float.IsFinite(height) || height < 1 || height > panel.Body.Bounds.Size.Y)
        {
            throw new InvalidDataException("Invalid shop row height.");
        }
        ShopList offers = new(panel, HudSpriteAt(scroll.Child("Up"), list.Position + scroll.Position), HudSpriteAt(scroll.Child("Down"), list.Position + scroll.Position),
            HudSpriteAt(template.Child("Icon")), HudLabelAt(template.Child("Name")), HudLabelAt(template.Child("Price")), HudSpriteAt(template.Child("Highlight")), HudSpriteAt(background.Child("Border"), background.Position), height);
        Vector2 start = dialog.Position + item.Position;
        ShopDialog purchase = new(Panel(dialog, true), HudSpriteAt(item.Child("Icon"), start), HudLabelAt(item.Child("Name"), start), HudLabelAt(item.Child("Value"), start),
            HudSpriteAt(dialog.Child("Spliter"), dialog.Position), HudLabelAt(quantity.Child("Label"), dialog.Position + quantity.Position),
            Button(quantity.Child("Decrease Button"), quantity.Position), Button(quantity.Child("Increase Button"), quantity.Position),
            Value(dialog, "Price Panel"), Button(dialog.Child("Accept Button")), Button(dialog.Child("Cancel Button")));
        return new ShopHud(Panel(title, true), HudLabelAt(title.Child("Label"), title.Position), Panel(help), HudLabelAt(help.Child("Label"), help.Position), offers,
            Panel(info), Value(info, "Gil Panel"), Value(info, "Item in Stock Panel"), Value(info, "Equipped Panel"), Panel(controls), purchase);

        HudLabel Button(HudNode node, Vector2 origin = default) => HudLabelAt(node.Child("Label"), dialog.Position + origin + node.Position);

        ShopValue Value(HudNode parent, string name)
        {
            HudNode node = parent.Child(name);
            Vector2 origin = parent.Position + node.Position;
            return new(HudLabelAt(node.Child("Label"), origin), HudLabelAt(node.Child("Value"), origin));
        }

        ShopPanel Panel(HudNode node, bool dialogFrame = false)
        {
            HudNode frame = node.Child(dialogFrame ? "Frame Background" : "Caption Background");
            Vector2 origin = node.Position + frame.Position;
            HudNode? labels = frame.Children.FirstOrDefault(child => child.Name == "Panel");
            Vector2 labelOrigin = origin + (labels?.Position ?? default);
            HudLabel[] captions = (labels ?? frame).Children.Where(child => child.Name == "Caption").Select(child => HudLabelAt(child, labelOrigin)).ToArray();
            return new(HudSpriteAt(frame.Child("Border"), origin), HudSpriteAt(frame.Child("Body"), origin), dialogFrame ? null : HudSpriteAt(frame.Child("Top Border"), origin), captions);
        }
    }
}
