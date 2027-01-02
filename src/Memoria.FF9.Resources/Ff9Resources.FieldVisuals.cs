using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    public FieldLighting ReadLighting(FieldResources field)
    {
        UnityArchive common = Bundle(7);
        string path = $"assets/resources/commonasset/mapconfigdata/{field.Name}.bytes";
        return common.Assets.TryGetValue(path, out UnityObject? asset) ? FieldLighting.Parse(common.ReadTextAsset(asset)) : new FieldLighting();
    }

    public UnityTexture2D ReadShadowPlate()
    {
        UnityArchive common = Bundle(7);
        return common.ReadTexture2D(Find(common, "assets/resources/commonasset/common/shadow_plate.png"));
    }

    private readonly Dictionary<int, FieldSps> fieldSprites = [];
    private string? spriteSource;

    public FieldSps ReadFieldSps(string background, int id)
    {
        return FindFieldSps(background, id) ?? throw new InvalidDataException($"Missing field sprite {id} for {background}.");
    }

    public FieldSps? FindFieldSps(string background, int id)
    {
        if (spriteSource != background)
        {
            fieldSprites.Clear();
            spriteSource = background;
        }
        if (!fieldSprites.TryGetValue(id, out FieldSps? sprite))
        {
            UnityArchive source = FieldArchive(background);
            if (!source.Assets.TryGetValue($"assets/resources/fieldmaps/{background}/{id}.sps.bytes", out UnityObject? asset))
            {
                return null;
            }
            sprite = FieldSps.Parse(source.ReadTextAsset(asset));
            fieldSprites.Add(id, sprite);
        }
        return sprite;
    }

    public FieldTextureBank ReadFieldTextures(string background)
    {
        return FieldTextureBank.Parse(ReadBytes(FieldArchive(background), $"assets/resources/fieldmaps/{background}/spt.tcb.bytes"));
    }

    public FieldTextureTrack[] ReadTextureTracks(int model)
    {
        if (!Catalog.Geometry.Names.TryGetValue(model, out string? name))
        {
            return [];
        }

        UnityArchive models = Bundle(4);
        if (!models.Assets.TryGetValue($"assets/resources/models/geotexanim/{name}.tab.bytes", out UnityObject? table))
        {
            return [];
        }

        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        string path = $"embeddedasset/geotexanimindex/{name}.csv";
        string? bindings = embedded.Assets.TryGetValue(path, out UnityObject? asset) ? System.Text.Encoding.UTF8.GetString(embedded.ReadTextAsset(asset)) : null;
        return FieldTextureTrack.Parse(models.ReadTextAsset(table), bindings);
    }
}
