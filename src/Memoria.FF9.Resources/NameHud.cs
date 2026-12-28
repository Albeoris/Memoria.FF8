namespace Memoria.FF9.Resources;

public sealed record NameHud(HudImage? Background, HudLabel Profile, HudSprite Header, HudSprite Line, HudLabel Input, HudLabel Limit, HudLabel Warning, HudSprite Confirm, HudLabel ConfirmLabel, HudSprite Reset);

public sealed partial class Ff9Resources
{
    public NameHud ReadNameHud(int character)
    {
        HudNode root = UiRoot.Child("Name Setting Container");
        HudNode field = root.Child("Name Input Field");
        HudNode confirm = root.Child("Confirm Button");
        HudNode header = root.Child("Name Header");
        // The serialized background is the editor preview. NameSettingUI selects the sprite by character, not party slot.
        int sprite = character switch
        {
            4 => 6,
            5 => 4,
            6 => 5,
            _ => character
        };
        HudImage? image = null;
        if ((uint)sprite < 8)
        {
            HudBox bounds = root.Child("Background").Image.Bounds;
            image = new HudImage(bounds, ReadInterfaceGraphic($"name{sprite:D2}", InterfaceFiles()));
        }
        string profile = InterfaceText.TryGetValue($"CharacterProfile{character}", out string? description) ? description : Catalog.CharacterNames[character];
        return new NameHud(image,
            HudLabelAt(root.Child("Character Profile")) with { Caption = profile.Replace("\\n", "\n") },
            HudSpriteAt(header) with { Sprite = InterfaceText[header.Component("UILocalize")["key"].String()] },
            HudSpriteAt(field.Child("Background"), field.Position),
            HudLabelAt(field.Child("Label"), field.Position),
            HudLabelAt(root.Child("Max Characters Label")) with { Caption = InterfaceText["MaxCharacters"].Replace("\\n", "\n") },
            HudLabelAt(root.Child("Warning")),
            HudSpriteAt(confirm),
            HudLabelAt(confirm.Child("Label"), confirm.Position),
            HudSpriteAt(root.Child("Reset Button")));
    }
}
