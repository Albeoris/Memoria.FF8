using System.Reflection.PortableExecutable;
using Memoria.FF9.Formats;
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
    private readonly BattleShadow[] shadows;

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
        reader.Open("btl_init", afterField: "enemy_dummy_sa");
        shadows = reader.Rows(null, () =>
        {
            int[] row = reader.Values();
            if (row.Length != 5)
            {
                throw new InvalidDataException("Invalid player shadow record.");
            }
            return new BattleShadow(row[2], row[3], (byte)row[0], (byte)row[1], 0, row[4]);
        }, constructed: false);
        reader.Field(Stsfld, "ShadowDataPC");
        reader.Open("btl_mot");
        motions = reader.TextMatrix();
        reader.Field(Stsfld, "mot");
        weaponBones = reader.IndexedConstants("btl_eqp", "InitWeapon", "wep_bone", motions.GetLength(0));
        ArenaMaterials = reader.ArenaMaterials();
        Arena = reader.ReadArenaProfiles();
    }

    public IReadOnlyDictionary<string, string> Scenes { get; }
    public IReadOnlyDictionary<int, string> Geometry { get; }
    public IReadOnlyDictionary<int, string> Animations { get; }
    public IReadOnlyDictionary<int, (int Group, int Material)[]> ArenaMaterials { get; }
    public ArenaProfiles Arena { get; }

    public int Resolve(string name)
    {
        string alias = aliases.GetValueOrDefault(name, name);
        string file = files.GetValueOrDefault(alias, alias);
        return models.TryGetValue(file, out int id) ? id : throw new InvalidDataException($"Missing geometry {file}.");
    }

    public int Resolve(int geometry)
    {
        return Geometry.TryGetValue(geometry, out string? name) ? Resolve(name) : throw new InvalidDataException($"Missing geometry {geometry}.");
    }

    public int PlayerModel(int serial) => Resolve(party[serial]);

    public int PlayerGeometry(int serial) => models[party[serial]];

    public int WeaponBone(int serial) => weaponBones[serial];

    public BattleShadow PlayerShadow(int serial) => shadows[serial];

    public int PlayerMotion(int serial, int motion)
    {
        string name = motions[serial, motion];
        return clips.TryGetValue(name, out int id) ? id : throw new InvalidDataException($"Missing battle motion {name}.");
    }
}
