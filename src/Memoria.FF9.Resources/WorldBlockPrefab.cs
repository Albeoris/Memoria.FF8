using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

/// <summary>Transform slots named by the world block's embedded component schema.</summary>
public enum WorldLayerSlot
{
    TerrainForm1, ObjectForm1, TerrainForm2, ObjectForm2,
    Beach1, Beach2, Stream, River, RiverJoint, Falls,
    Sea1, Sea2, Sea3, Sea4, Sea5, Sea6,
    VolcanoCrater1, VolcanoLava1, VolcanoCrater2, VolcanoLava2,
    Sea3_2, Sea4_2, Sea5_2
}

public readonly record struct WorldBlockFeatures(bool Is3_9, bool IsSea, bool HasSpecialObject, bool IsSwitchable, bool HasRiver, bool HasRiverJoint, bool HasStream, bool HasFalls, bool HasBeach1, bool HasBeach2, bool HasSea, bool HasVolcanoCrater, bool HasVolcanoLava)
{
    internal static WorldBlockFeatures Read(IReadOnlyDictionary<string, UnityField> fields)
    {
        return new WorldBlockFeatures(
            fields.TryGetValue("Is3_9", out UnityField? alternate) && alternate.Byte() != 0, Flag("IsSea"), Flag("HasSpecialObject"), Flag("IsSwitchable"),
            Flag("HasRiver"), Flag("HasRiverJoint"), Flag("HasStream"), Flag("HasFalls"),
            Flag("HasBeach1"), Flag("HasBeach2"), Flag("HasSea"), Flag("HasVolcanoCrater"), Flag("HasVolcanoLava"));

        bool Flag(string name) => fields[name].Byte() != 0;
    }
}

public sealed record WorldBlockPlacement(int Number, int InitialX, int InitialY, int CurrentX, int CurrentY, WorldBlockFeatures Features, bool InsideSight, Vector4 DebugColor, UnityBounds Bounds, bool StartedLoadAsync, bool IsReady, IReadOnlyList<UnityReference> FirstForm, IReadOnlyList<UnityReference> SecondForm)
{
    internal static WorldBlockPlacement Read(UnityField tree)
    {
        Dictionary<string, UnityField> fields = tree.Fields().ToDictionary(field => field.Node.Name, StringComparer.Ordinal);
        return new WorldBlockPlacement(
            fields["Number"].Int32(), fields["InitialX"].Int32(), fields["InitialY"].Int32(), fields["CurrentX"].Int32(), fields["CurrentY"].Int32(),
            WorldBlockFeatures.Read(fields), fields["IsInsideSight"].Byte() != 0, fields["DebugColor"].Point4(), fields["Bounds"].Bounds(),
            fields["StartedLoadAsync"].Byte() != 0, fields["IsReady"].Byte() != 0, References("Form1Transforms"), References("Form2Transforms"));

        UnityReference[] References(string key) => fields[key].Elements().Select(entry => entry.Reference()).ToArray();
    }
}

/// <summary>Serialized block state. Runtime form selection and visibility are evaluated separately.</summary>
public sealed record WorldBlockPrefab(int Number, int InitialX, int InitialY, int CurrentX, int CurrentY, WorldBlockFeatures Features, bool InsideFrustum, Vector4 DebugColor, UnityBounds Bounds, bool StartedLoadAsync, int Form, bool IsReady, IReadOnlyList<UnityReference> Transforms)
{
    private static readonly string[] SlotNames = Enum.GetNames<WorldLayerSlot>();

    public UnityReference this[WorldLayerSlot slot] => Transforms[(int)slot];

    internal static WorldBlockPrefab Read(UnityField tree)
    {
        Dictionary<string, UnityField> fields = tree.Fields().ToDictionary(field => field.Node.Name, StringComparer.Ordinal);
        UnityReference[] transforms = new UnityReference[SlotNames.Length];
        for (int i = 0; i < transforms.Length; i++)
        {
            transforms[i] = Get(SlotNames[i]).Reference();
        }

        return new WorldBlockPrefab(
            Get("Number").Int32(), Get("InitialX").Int32(), Get("InitialY").Int32(), Get("CurrentX").Int32(), Get("CurrentY").Int32(),
            WorldBlockFeatures.Read(fields), Flag("InsideFrustum"), Get("DebugColor").Point4(), Get("Bounds").Bounds(), Flag("StartedLoadAsync"), Get("Form").Int32(), Flag("IsReady"), transforms);

        UnityField Get(string name) => fields.TryGetValue(name, out UnityField? field) ? field : throw new InvalidDataException($"Missing world block field '{name}'.");
        bool Flag(string name) => Get(name).Byte() != 0;
    }
}
