using System.Reflection.PortableExecutable;
using Memoria.FF9.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed class BattleModelCatalog
{
    private readonly GeometryCatalog models;
    private readonly Dictionary<string, int> clips = new(StringComparer.OrdinalIgnoreCase);
    private readonly string[] party;
    private readonly string[,] motions;
    private readonly int[] weaponBones;
    private readonly BattleShadow[] shadows;

    internal BattleModelCatalog(PEReader pe, Dictionary<string, string> scenes, GeometryCatalog geometry, Dictionary<int, string> animations)
    {
        Scenes = new Dictionary<string, string>(scenes, StringComparer.OrdinalIgnoreCase);
        models = geometry;
        Animations = animations;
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
        StatusLighting = reader.ReadStatusLighting();
        EffectMotions = reader.ReadEffectMotions(clips);
    }

    public IReadOnlyDictionary<string, string> Scenes { get; }
    public IReadOnlyDictionary<int, string> Animations { get; }
    public IReadOnlyDictionary<int, (int Group, int Material)[]> ArenaMaterials { get; }
    public ArenaProfiles Arena { get; }
    public BattleStatusLighting StatusLighting { get; }
    public BattleEffectMotions EffectMotions { get; }

    // The alternate models follow the ordinary motion rows and share their animation banks.
    public bool HasTranceModel(int serial) => (uint)serial < party.Length - motions.GetLength(0);

    private string ModelName(int serial, bool trance) => party[serial + (trance && HasTranceModel(serial) ? motions.GetLength(0) : 0)];

    public int PlayerModel(int serial, bool trance = false) => models.Resolve(ModelName(serial, trance));

    public int PlayerGeometry(int serial, bool trance = false) => models.LogicalId(ModelName(serial, trance));

    public int WeaponBone(int serial) => weaponBones[serial];

    public BattleShadow PlayerShadow(int serial) => shadows[serial];

    public int PlayerMotion(int serial, int motion)
    {
        string name = motions[serial, motion];
        return clips.TryGetValue(name, out int id) ? id : throw new InvalidDataException($"Missing battle motion {name}.");
    }
}
