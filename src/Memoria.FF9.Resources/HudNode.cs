using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed record HudImage(HudBox Bounds, UnityTexture2D Texture);

public sealed partial class Ff9Resources
{
    private readonly Dictionary<string, HudNode> hudRoots = new(StringComparer.Ordinal);

    public HudImage GameOverImage => ReadHud("GameOver Sprite").Image;

    private HudNode ReadHud(string name)
    {
        if (hudRoots.TryGetValue(name, out HudNode? loaded))
        {
            return loaded;
        }
        UnityAssetSet links = InterfaceFiles();
        UnityArchive level = links.Open(Path.Combine(data, "level1"));
        UnityGameObject root = level.Objects.Values.Where(item => item.ClassId == 1).Select(level.ReadGameObject).Single(go => go.Name == name);
        UnityReference reference = root.Components.Single(component => component.ClassId == 4).Object;
        HudNode result = HudNode.Open(links, level, reference);
        hudRoots.Add(name, result);
        return result;
    }
}

/// <summary>Reads the installed NGUI hierarchy without creating Unity objects or executing UI scripts.</summary>
internal sealed class HudNode
{
    private readonly Dictionary<string, UnityField> components = new(StringComparer.Ordinal);
    private readonly Lazy<HudNode[]> children;
    private readonly Lazy<HudNode>? rowTemplate;
    private readonly Lazy<HudNode>? prototype;
    private readonly Lazy<HudImage>? image;

    private HudNode(UnityAssetSet links, UnityArchive level, UnityTransform transform, bool includeInactiveTweens)
    {
        (UnityArchive source, UnityObject definition) = links.Resolve(level, transform.Owner);
        UnityGameObject owner = source.ReadGameObject(definition);
        Name = owner.Name;
        Position = new Vector2(transform.Local.Position.X, transform.Local.Position.Y);
        children = new Lazy<HudNode[]>(() => transform.Children.Select(pointer => Open(links, level, pointer, includeInactiveTweens)).ToArray());
        foreach (UnityComponent reference in owner.Components)
        {
            if (reference.ClassId != 114)
            {
                continue;
            }

            (UnityArchive file, UnityObject item) = links.Resolve(source, reference.Object);
            UnityMonoBehaviour behaviour = file.ReadMonoBehaviour(item);
            (UnityArchive scripts, UnityObject script) = links.Resolve(file, behaviour.Script);
            string type = scripts.ReadMonoScript(script).ClassName;
            if (type == "RecycleListPopulator")
            {
                UnityField list = links.ReadTree(file, item);
                components.Add(type, list);
                rowTemplate = new Lazy<HudNode>(() => Open(links, file, list["itemPrefab"].Reference()));
            }
            else if (type == "UI2DSprite")
            {
                image = new Lazy<HudImage>(() =>
                {
                    UnityField widget = links.ReadTree(file, item);
                    (UnityArchive archive, UnityObject sprite) = links.Resolve(file, widget["mSprite"].Reference());
                    return new HudImage(Ff9Resources.HudBoundsAt(this, widget, default), archive.ReadStandaloneSprite(sprite, links));
                });
            }
            else if (type == "HUDMessage")
            {
                UnityField message = links.ReadTree(file, item);
                components.Add(type, message);
                prototype = new Lazy<HudNode>(() =>
                {
                    (UnityArchive archive, UnityObject prefab) = links.Resolve(file, message["prototype"].Reference());
                    UnityReference root = archive.ReadGameObject(prefab).Components.Single(component => component.ClassId == 4).Object;
                    return Open(links, archive, root, true);
                });
            }
            else if (type is "UIWidget" or "UILabel" or "UISprite" or "UILocalize" or "HonoFading" or "HonoTweenPosition" or "HonoTweenClipping" || behaviour.Enabled && type is "TweenColor" or "TweenAlpha" or "UISpriteAnimation" || includeInactiveTweens && type is "TweenPosition" or "TweenAlpha")
            {
                components.Add(type, links.ReadTree(file, item));
            }
        }
    }

    public string Name { get; }
    public HudImage Image => image?.Value ?? throw new InvalidDataException($"Missing UI image on '{Name}'.");
    public Vector2 Position { get; }
    public IReadOnlyList<HudNode> Children => children.Value;
    public HudNode RowTemplate => rowTemplate?.Value ?? throw new InvalidDataException($"Missing UI row template on '{Name}'.");
    public HudNode Prototype => prototype?.Value ?? throw new InvalidDataException($"Missing UI prototype on '{Name}'.");

    public static HudNode Open(UnityAssetSet links, UnityArchive source, UnityReference reference, bool includeInactiveTweens = false)
    {
        (UnityArchive file, UnityObject item) = links.Resolve(source, reference);
        return new HudNode(links, file, file.ReadTransform(item), includeInactiveTweens);
    }

    public HudNode Child(string name)
    {
        return Children.FirstOrDefault(node => node.Name == name) ?? throw new InvalidDataException($"Missing UI child '{name}' on '{Name}'.");
    }

    public UnityField? Optional(string type) => components.GetValueOrDefault(type);

    public UnityField Component(string type)
    {
        return Optional(type) ?? throw new InvalidDataException($"Missing {type} on '{Name}'.");
    }

    public static Vector2 Size(UnityField widget) => new(widget["mWidth"].Int32(), widget["mHeight"].Int32());

    public static float PingPongDuration(UnityField tween, string name)
    {
        float duration = tween["duration"].Single();
        if (!(duration > 0) || !float.IsFinite(duration) || tween["method"].Int32() != 0 || tween["style"].Int32() != 2 || tween["delay"].Single() != 0)
        {
            throw new NotSupportedException($"Unsupported UI tween on '{name}'.");
        }
        return duration;
    }

    public static float PingPong(double seconds, float duration)
    {
        return duration == 0 ? 0 : (float)(1 - Math.Abs(1 - seconds / duration % 2));
    }

    public static Vector4 Color(UnityField value)
    {
        ReadOnlySpan<byte> raw = value.Raw.Span;
        if (raw.Length != 16)
        {
            throw new InvalidDataException("Invalid UI color.");
        }
        Vector4 color = new(BitConverter.ToSingle(raw), BitConverter.ToSingle(raw[4..]), BitConverter.ToSingle(raw[8..]), BitConverter.ToSingle(raw[12..]));
        return float.IsFinite(color.LengthSquared()) ? color : throw new InvalidDataException("Invalid UI color.");
    }
}
