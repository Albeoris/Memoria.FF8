using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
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
        string background = BattleBackground(battleId);
        UnityArchive source = Bundle(2);
        return UnityModel.Read(source, Find(source, $"assets/resources/battlemap/battlemodel/battlemap_all/{background}/{background}.fbx"));
    }

    public UnityModel ReadWeapon(string name)
    {
        int id = Catalog.BattleModels.Resolve(name);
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
