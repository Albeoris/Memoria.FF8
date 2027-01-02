using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed record WorldMarker(string Sprite, Vector2 Size, Vector4 From, Vector4 To, float Duration)
{
    public Vector4 ColorAt(double seconds)
    {
        return Vector4.Lerp(From, To, HudNode.PingPong(seconds, Duration));
    }
}

public sealed record WorldMapMarkers(WorldMarker Player, WorldMarker Camera, WorldMarker Chocobo, WorldMarker Ship);

public sealed record WorldHud(WorldMapMarkers Mini, WorldMapMarkers Full, Vector2 FullOrigin, Vector2 ChocographCenter, Vector2 ChocographSize, Vector2 ChocographFrame);

public sealed partial class Ff9Resources
{
    private WorldHud? worldHud;

    public WorldHud WorldHud => worldHud ??= ReadWorldHud();

    private WorldHud ReadWorldHud()
    {
        HudNode panel = ReadHud("World HUD Container");
        HudNode mini = panel.Child("Mini Map Panel");
        HudNode full = panel.Child("Full Map Panel").Child("Full Map").Child("Content");
        HudNode hint = panel.Child("Chocograph Location Image");
        return new WorldHud(Markers(mini), Markers(full), full.Position, hint.Position, Sprite(hint, "Location Sprite").Size, Sprite(hint, "Frame").Size);

        static WorldMapMarkers Markers(HudNode container) => new(Sprite(container, "Player Pointer"), Sprite(container, "Player Vision"), Sprite(container, "Chocobo Pointer"), Sprite(container, "Ship Pointer"));

        static WorldMarker Sprite(HudNode container, string name)
        {
            HudNode widget = container.Child(name);
            UnityField sprite = widget.Component("UISprite");
            string image = sprite["mSpriteName"].String();
            Vector2 size = HudNode.Size(sprite);
            if (widget.Optional("TweenColor") is not { } tween)
            {
                Vector4 color = HudNode.Color(sprite["mColor"]);
                return new WorldMarker(image, size, color, color, 0);
            }
            float duration = HudNode.PingPongDuration(tween, name);
            return new WorldMarker(image, size, HudNode.Color(tween["from"]), HudNode.Color(tween["to"]), duration);
        }
    }
}
