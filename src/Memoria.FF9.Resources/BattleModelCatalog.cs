using System.Reflection.PortableExecutable;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed class BattleModelCatalog
{
    private readonly Dictionary<string, int> models = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> clips = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyDictionary<string, string> aliases;
    private readonly IReadOnlyDictionary<string, string> files;
    private readonly string[] party;
    private readonly string[,] motions;
    private readonly int[] weaponBones;

    internal BattleModelCatalog(PEReader pe, Dictionary<string, string> scenes, Dictionary<int, string> geometry, Dictionary<int, string> animations, Dictionary<string, string> aliases, Dictionary<string, string> files)
    {
        Scenes = new Dictionary<string, string>(scenes, StringComparer.OrdinalIgnoreCase);
        Geometry = geometry;
        Animations = animations;
        this.aliases = aliases;
        this.files = files;
        foreach ((int id, string name) in geometry)
        {
            models.TryAdd(name, id);
        }
        foreach ((int id, string name) in animations)
        {
            clips.TryAdd(name, id);
        }

        PartyTableReader reader = new(pe);
        reader.Open("btl_init");
        party = reader.Rows("String", () => reader.Text() ?? throw new InvalidDataException("Party battle model is missing."), constructed: false);
        reader.Field(Stsfld, "model_id");
        reader.Open("btl_mot");
        motions = reader.TextMatrix();
        reader.Field(Stsfld, "mot");
        weaponBones = reader.IndexedConstants("btl_eqp", "InitWeapon", "wep_bone", motions.GetLength(0));
    }

    public IReadOnlyDictionary<string, string> Scenes { get; }
    public IReadOnlyDictionary<int, string> Geometry { get; }
    public IReadOnlyDictionary<int, string> Animations { get; }

    public int Resolve(string name)
    {
        string alias = aliases.GetValueOrDefault(name, name);
        string file = files.GetValueOrDefault(alias, alias);
        return models.TryGetValue(file, out int id) ? id : throw new InvalidDataException($"Missing battle geometry {file}.");
    }

    public int PlayerModel(int serial) => Resolve(party[serial]);

    public int WeaponBone(int serial) => weaponBones[serial];

    public int PlayerMotion(int serial, int motion)
    {
        string name = motions[serial, motion];
        return clips.TryGetValue(name, out int id) ? id : throw new InvalidDataException($"Missing battle motion {name}.");
    }
}
