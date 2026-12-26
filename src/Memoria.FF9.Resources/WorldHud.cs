using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed record WorldMarker(string Sprite, Vector2 Size, Vector4 From, Vector4 To, float Duration)
{
    public Vector4 ColorAt(double seconds)
    {
        if (Duration == 0)
        {
            return From;
        }
        double elapsed = seconds / Duration % 2;
        return Vector4.Lerp(From, To, (float)(1 - Math.Abs(1 - elapsed)));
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
        if (uiFiles == null)
        {
            ReadUiAtlas("General Atlas");
        }
        UnityAssetSet links = uiFiles!;
        UnityArchive level = links.Open(Path.Combine(data, "level1"));
        UnityGameObject root = level.Objects.Values.Where(item => item.ClassId == 1).Select(level.ReadGameObject).Single(go => go.Name == "World HUD Container");
        UnityTransform panel = level.ReadTransform(level.Objects[root.Components.Single(component => component.ClassId == 4).Object.PathId]);
        UnityTransform mini = Child(panel, "Mini Map Panel");
        UnityTransform full = Child(Child(Child(panel, "Full Map Panel"), "Full Map"), "Content");
        UnityTransform hint = Child(panel, "Chocograph Location Image");
        return new WorldHud(Markers(mini), Markers(full), Center(full), Center(hint), Sprite(hint, "Location Sprite").Size, Sprite(hint, "Frame").Size);

        static Vector2 Center(UnityTransform transform) => new(transform.Local.Position.X, transform.Local.Position.Y);

        UnityTransform Child(UnityTransform parent, string name)
        {
            foreach (UnityReference pointer in parent.Children)
            {
                UnityTransform child = level.ReadTransform(level.Objects[pointer.PathId]);
                if (level.ReadGameObject(level.Objects[child.Owner.PathId]).Name == name)
                {
                    return child;
                }
            }
            throw new InvalidDataException($"Missing world map widget '{name}'.");
        }

        WorldMapMarkers Markers(UnityTransform container) => new(Sprite(container, "Player Pointer"), Sprite(container, "Player Vision"), Sprite(container, "Chocobo Pointer"), Sprite(container, "Ship Pointer"));

        WorldMarker Sprite(UnityTransform container, string name)
        {
            UnityTransform widget = Child(container, name);
            UnityGameObject owner = level.ReadGameObject(level.Objects[widget.Owner.PathId]);
            UnityField? sprite = null;
            UnityField? tween = null;
            foreach (UnityComponent component in owner.Components)
            {
                if (component.ClassId != 114)
                {
                    continue;
                }

                UnityObject item = level.Objects[component.Object.PathId];
                UnityMonoBehaviour behaviour = level.ReadMonoBehaviour(item);
                (UnityArchive file, UnityObject definition) = links.Resolve(level, behaviour.Script);
                switch (file.ReadMonoScript(definition).ClassName)
                {
                    case "UISprite":
                        sprite = links.ReadTree(level, item);
                        break;
                    case "TweenColor" when behaviour.Enabled:
                        tween = links.ReadTree(level, item);
                        break;
                }
            }
            if (sprite == null)
            {
                throw new InvalidDataException($"Missing world map sprite on '{name}'.");
            }

            string image = sprite["mSpriteName"].String();
            Vector2 size = new(sprite["mWidth"].Int32(), sprite["mHeight"].Int32());
            Vector4 color = ReadColor(sprite["mColor"]);
            if (tween == null)
            {
                return new WorldMarker(image, size, color, color, 0);
            }
            float duration = tween["duration"].Single();
            if (!(duration > 0) || !float.IsFinite(duration) || tween["method"].Int32() != 0 || tween["style"].Int32() != 2 || tween["delay"].Single() != 0)
            {
                throw new NotSupportedException($"Unsupported map marker tween on '{name}'.");
            }
            return new WorldMarker(image, size, ReadColor(tween["from"]), ReadColor(tween["to"]), duration);
        }

        static Vector4 ReadColor(UnityField value)
        {
            ReadOnlySpan<byte> raw = value.Raw.Span;
            if (raw.Length != 16)
            {
                throw new InvalidDataException("Invalid world map color.");
            }
            Vector4 color = new(BitConverter.ToSingle(raw), BitConverter.ToSingle(raw[4..]), BitConverter.ToSingle(raw[8..]), BitConverter.ToSingle(raw[12..]));
            return float.IsFinite(color.LengthSquared()) ? color : throw new InvalidDataException("Invalid world map color.");
        }
    }
}
