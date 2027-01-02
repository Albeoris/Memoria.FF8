using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public readonly record struct HudBox(Vector2 Center, Vector2 Size);
public sealed record HudSprite(HudBox Bounds, string Sprite);
public sealed record HudLabel(HudBox Bounds, int Alignment, int FontSize, Vector4 Color, string? Caption);
public sealed record BattleBar(HudSprite Background, HudSprite Fill, HudSprite Highlight);
public sealed record BattleHudRow(Vector2 Center, HudLabel Name, HudLabel Hp, HudLabel Mp, BattleBar Atb, BattleBar Trance, HudSprite Highlight);
public sealed record BattleHud(Vector2 PartyOrigin, BattleHudRow[] Rows, HudSprite Border, HudLabel[] Captions, HudAnimation Auto, HudLabel Message, HudSprite MessageFrame, HudSprite MessageBody);

public sealed record HudAnimation(HudSprite Icon, HudLabel Caption, string Prefix, int Rate, bool Loop, bool Snap, float From, float To, float Duration)
{
    public float Opacity(double seconds) => float.Lerp(From, To, HudNode.PingPong(seconds, Duration));

    public int Frame(double seconds, int length)
    {
        int index = (int)(seconds * Rate);
        return Loop ? index % length : Math.Min(index, length - 1);
    }
}

public sealed partial class Ff9Resources
{
    private BattleHud? battleHud;

    public BattleHud BattleHud => battleHud ??= ReadBattleHud();

    private BattleHud ReadBattleHud()
    {
        HudNode root = ReadHud("Battle HUD Container");
        HudNode menus = root.Child("All Menu Panel");
        HudNode party = menus.Child("Party Detail Panel");
        HudNode table = party.Child("Table");
        HudNode header = party.Child("Caption Background");
        HudNode auto = menus.Child("Auto Attack HUD");
        HudNode info = root.Child("Battle Information Panel");
        HudNode background = info.Child("Normal Background");
        BattleHudRow[] rows = table.Children.Select(Row).ToArray();
        HudLabel[] captions = header.Children.Where(node => node.Name == "Caption").Select(node => HudLabelAt(node, header.Position)).ToArray();
        if (rows.Length != 4 || captions.Length != 4)
        {
            throw new InvalidDataException("Invalid party table dimensions in battle interface.");
        }
        Vector2 panel = info.Position + background.Position;
        return new BattleHud(menus.Position + party.Position, rows, HudSpriteAt(header.Child("Top Border"), header.Position), captions,
            Animation(auto, menus.Position + auto.Position),
            HudLabelAt(info.Child("Label"), info.Position), HudSpriteAt(background.Child("Border"), panel), HudSpriteAt(background.Child("Body"), panel));

        HudAnimation Animation(HudNode node, Vector2 origin)
        {
            HudNode sprite = node.Child("Sprite");
            HudNode caption = node.Child("Label");
            UnityField animation = sprite.Component("UISpriteAnimation");
            UnityField tween = caption.Component("TweenAlpha");
            int rate = animation["mFPS"].Int32();
            string prefix = animation["mPrefix"].String();
            if (rate <= 0 || prefix.Length == 0)
            {
                throw new InvalidDataException($"Invalid sprite animation on '{node.Name}'.");
            }
            return new HudAnimation(HudSpriteAt(sprite, origin), HudLabelAt(caption, origin), prefix, rate, animation["mLoop"].Raw.Span[0] != 0,
                animation["mSnap"].Raw.Span[0] != 0, tween["from"].Single(), tween["to"].Single(), HudNode.PingPongDuration(tween, node.Name));
        }

        BattleHudRow Row(HudNode node)
        {
            return new BattleHudRow(table.Position + node.Position, HudLabelAt(node.Child("Name")), HudLabelAt(node.Child("HP")), HudLabelAt(node.Child("MP")),
                Bar(node.Child("ATB Bar")), Bar(node.Child("Trance Bar")), HudSpriteAt(node.Child("Highlight")));
        }

        static BattleBar Bar(HudNode node)
        {
            HudNode foreground = node.Child("Foreground Widget");
            Vector2 origin = node.Position + foreground.Position;
            return new BattleBar(HudSpriteAt(node), HudSpriteAt(foreground.Child("Foreground"), origin), HudSpriteAt(foreground.Child("Highlight"), origin));
        }
    }

    private static HudSprite HudSpriteAt(HudNode node, Vector2 origin = default)
    {
        UnityField widget = node.Component("UISprite");
        return new HudSprite(HudBoundsAt(node, widget, origin), widget["mSpriteName"].String());
    }

    private HudLabel HudLabelAt(HudNode node, Vector2 origin = default)
    {
        UnityField widget = node.Component("UILabel");
        string? key = node.Optional("UILocalize")?["key"].String();
        string? caption = string.IsNullOrEmpty(key) ? null : LocalizedWidgetText(key);
        int alignment = widget["mPivot"].Int32() % 3 - 1;
        return new HudLabel(HudBoundsAt(node, widget, origin), alignment, widget["mFontSize"].Int32(), HudNode.Color(widget["mColor"]), caption);
    }

    internal static HudBox HudBoundsAt(HudNode node, UnityField widget, Vector2 origin)
    {
        Vector2 size = HudNode.Size(widget);
        int pivot = widget["mPivot"].Int32();
        if ((uint)pivot > 8 || size.X <= 0 || size.Y <= 0)
        {
            throw new InvalidDataException($"Invalid UI widget on '{node.Name}'.");
        }
        Vector2 offset = new(1 - pivot % 3, pivot / 3 - 1);
        return new HudBox(origin + node.Position + size * offset * 0.5f, size);
    }
}
