using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed record HudSurface(HudSprite Image, Vector4 Color);
public sealed record MenuBackdrop(HudSurface Pattern, HudSurface Gradient);
public sealed record WindowHud(HudSurface Shadow, string Body, string Border, string Portrait, string Highlight, Vector2 DialogInset);
public sealed record PauseHud(HudSurface Dim, HudSprite Label);
public sealed record TimerHud(HudSprite Background, HudSprite Colon, HudSprite[] Digits);
public sealed record NewIconHud(Vector2 Size, HudSprite Exclamation, HudSprite Label);

public sealed partial class Ff9Resources
{
    private WindowHud? windows;
    private PauseHud? pause;
    private TimerHud? timer;
    private NewIconHud? newIcon;
    private readonly Dictionary<string, MenuBackdrop> menuBackdrops = new(StringComparer.Ordinal);

    public WindowHud Windows => windows ??= ReadWindows();
    public PauseHud Pause => pause ??= ReadPause();
    public TimerHud Timer => timer ??= ReadTimer();
    public NewIconHud NewIcon => newIcon ??= ReadNewIcon();
    private HudNode UiRoot => ReadHud("UI Root");

    public MenuBackdrop ReadMenuBackdrop(string container)
    {
        if (!menuBackdrops.TryGetValue(container, out MenuBackdrop? backdrop))
        {
            HudNode root = UiRoot.Child(container);
            HudNode node = (container == "Battle Result Container" ? root.Child("All") : root).Child("Menu Background");
            backdrop = new(Surface(node), Surface(node.Child("Gradient")));
            menuBackdrops.Add(container, backdrop);
        }
        return backdrop;
    }

    private static HudSurface Surface(HudNode node)
    {
        return new(HudSpriteAt(node), HudNode.Color(node.Component("UISprite")["mColor"]));
    }

    private WindowHud ReadWindows()
    {
        HudNode character = UiRoot.Child("Main Menu Container").Child("Characters Panel").Child("Character 1");
        HudNode panel = character.Children.Single(node => node.Name == "Thin Background" && node.Children.Any(child => child.Name == "Shadow"));
        HudNode dialog = UiRoot.Child("Dialog Container").Child("Help Dialog");
        Vector2 inset = (HudSpriteAt(dialog.Child("Border")).Bounds.Size - HudSpriteAt(dialog.Child("Body")).Bounds.Size) / 2;
        return new(Surface(panel.Child("Shadow")), HudSpriteAt(panel.Child("Body")).Sprite, HudSpriteAt(panel.Child("Border")).Sprite,
            HudSpriteAt(character.Child("Avatar Background")).Sprite, HudSpriteAt(character.Child("Highlight")).Sprite, inset);
    }

    private PauseHud ReadPause()
    {
        HudNode panel = UiRoot.Child("Pause Container").Child("Panel");
        HudNode caption = panel.Child("Pause");
        string key = caption.Component("UILocalize")["key"].String();
        return new(Surface(panel.Child("Dim Background")), HudSpriteAt(caption) with { Sprite = InterfaceText[key] });
    }

    private HudNode ReadHudPrefab(string name)
    {
        UnityAssetSet links = InterfaceFiles();
        UnityArchive file = links.Open(Path.Combine(data, "resources.assets"));
        UnityGameObject prefab = file.ReadGameObject(Find(file, $"embeddedasset/ui/prefabs/{name}"));
        return HudNode.Open(links, file, prefab.Components.Single(component => component.ClassId == 4).Object);
    }

    private NewIconHud ReadNewIcon()
    {
        HudNode root = ReadHudPrefab("new icon");
        return new(HudNode.Size(root.Component("UIWidget")), HudSpriteAt(root.Children[0]), HudSpriteAt(root.Child("New Label")));
    }

    private TimerHud ReadTimer()
    {
        HudNode root = ReadHudPrefab("timer container");
        HudNode panel = root.Child("Digit Panel");
        HudSprite[] digits = Enumerable.Range(0, 4).Select(index => HudSpriteAt(panel.Child($"Digit{index}"), panel.Position)).ToArray();
        return new(HudSpriteAt(root.Child("Background")), HudSpriteAt(panel.Child("Collon"), panel.Position), digits);
    }
}
