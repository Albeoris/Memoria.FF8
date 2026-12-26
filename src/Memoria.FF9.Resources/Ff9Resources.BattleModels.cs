using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    public UnityTexture2D ReadBattleDetail()
    {
        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        return embedded.ReadTexture2D(Find(embedded, "embeddedasset/battlemap/detailtexture"));
    }

    private Dictionary<int, UnityObject>? characterModels;

    public string BattleBackground(int battleId)
    {
        const string prefix = "evt_battle_";
        string name = BattleName(battleId);
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !Catalog.BattleModels.Scenes.TryGetValue("BSC_" + name[prefix.Length..], out string? background))
        {
            throw new InvalidDataException($"Missing battle background for {name}.");
        }
        return background;
    }

    public UnityModel ReadBattleBackground(int battleId)
    {
        return ReadArenaModel(BattleBackground(battleId));
    }

    public BattleEnvironment ReadBattleEnvironment(int battleId)
    {
        string background = BattleBackground(battleId);
        return BattleEnvironment.Read(ReadBytes(Bundle(2), $"assets/resources/battlemap/battleinfo/inb_{background[4..]}.inb.bytes"));
    }

    public UnityModel ReadArenaObject(int number, int index)
    {
        return ReadArenaModel($"BBG_B{number:D3}_OBJ{index + 1}");
    }

    public FieldTextureTrack[] ReadArenaTracks(int number)
    {
        byte[] bytes = ReadBytes(Bundle(2), $"assets/resources/battlemap/battletexanim/tam_b{number:D3}.tab.bytes");
        return FieldTextureTrack.Parse(bytes, null);
    }

    private UnityModel ReadArenaModel(string background)
    {
        UnityArchive source = Bundle(2);
        return UnityModel.Read(source, Find(source, $"assets/resources/battlemap/battlemodel/battlemap_all/{background}/{background}.fbx"));
    }

    public UnityModel ReadWeapon(string name)
    {
        int id = Catalog.Geometry.Resolve(name);
        UnityArchive source = Bundle(2);
        return UnityModel.Read(source, Find(source, $"assets/resources/battlemap/battlemodel/6/{id}/{id}.fbx"));
    }

    private static Dictionary<int, UnityObject> IndexModels(UnityArchive archive)
    {
        Dictionary<int, UnityObject> index = [];
        foreach ((string path, UnityObject asset) in archive.Assets)
        {
            if (path.StartsWith("assets/resources/models/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) && int.TryParse(Path.GetFileNameWithoutExtension(path), out int id))
            {
                index.Add(id, asset);
            }
        }
        return index;
    }
}
