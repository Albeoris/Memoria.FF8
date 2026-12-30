using System.Numerics;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private readonly Dictionary<string, PartyWidget> partyPanels = new(StringComparer.Ordinal);
    private string[]? importantItemHelp;
    private string[]? importantItemDescriptions;

    public IReadOnlyList<string> ImportantItemHelp => importantItemHelp ??= ReadMenuText("keyitem/imp_help");
    public IReadOnlyList<string> ImportantItemDescriptions => importantItemDescriptions ??= ReadMenuText("keyitem/imp_skin");

    public PartyWidget PartyHud(string container)
    {
        if (!partyPanels.TryGetValue(container, out PartyWidget? root))
        {
            root = new PartyWidget(this, UiRoot.Child(container), default);
            partyPanels.Add(container, root);
        }
        return root;
    }

    internal HudLabel PartyLabel(HudNode node, Vector2 origin) => HudLabelAt(node, origin);

    internal HudSprite PartySprite(HudNode node, Vector2 origin)
    {
        HudSprite sprite = HudSpriteAt(node, origin);
        string? key = node.Optional("UILocalize")?["key"].String();
        return string.IsNullOrEmpty(key) ? sprite : sprite with { Sprite = LocalizedWidgetText(key) };
    }
}

/// <summary>Installed party menu widgets in UI Root coordinates. Recycled cells have their own local origin.</summary>
public sealed class PartyWidget
{
    private readonly Ff9Resources resources;
    private readonly HudNode node;
    private readonly Vector2 parent;
    private PartyWidget[]? children;
    private PartyWidget? cell;
    private HudSprite? sprite;
    private HudLabel? label;
    private PartyWidget? mirrored;

    internal PartyWidget(Ff9Resources resources, HudNode node, Vector2 parent)
    {
        this.resources = resources;
        this.node = node;
        this.parent = parent;
    }

    public string Name => node.Name;
    public Vector2 Origin => parent + node.Position;
    public HudBox Bounds => Ff9Resources.HudBoundsAt(node, node.Component("UIWidget"), parent);
    public HudLabel Label => label ??= resources.PartyLabel(node, parent);
    public HudSprite Sprite => sprite ??= resources.PartySprite(node, parent);
    public Vector4 Color => HudNode.Color(node.Component("UISprite")["mColor"]);
    private PartyWidget[] ChildArray => children ??= node.Children.Select(child => new PartyWidget(resources, child, Origin)).ToArray();
    public IReadOnlyList<PartyWidget> Children => ChildArray;
    public PartyWidget this[string name] => Find(name) ?? throw new InvalidDataException($"Missing party widget '{name}' on '{Name}'.");
    public PartyWidget Cell => cell ??= new PartyWidget(resources, node.RowTemplate, -node.RowTemplate.Position);
    public float RowHeight => node.Component("RecycleListPopulator")["cellHeight"].Single();

    public PartyWidget OppositeColumn => mirrored ??= new PartyWidget(resources, node, parent - new Vector2(2 * this["Frame Background"].Origin.X, 0));

    public PartyWidget? Find(string name)
    {
        foreach (PartyWidget child in ChildArray)
        {
            if (child.Name == name)
            {
                return child;
            }
        }
        return null;
    }
}
