using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed record CharacterAppearance(IReadOnlySet<string> HairModels, int ShortHairScenario)
{
    public bool? ShortHair(GeometryCatalog geometry, int model, int scenario)
    {
        return geometry.Names.TryGetValue(model, out string? name) && HairModels.Contains(name) ? scenario >= ShortHairScenario : null;
    }

    public bool? BattleHair(GeometryCatalog geometry, int model, int? serial)
    {
        return HairModels.Contains(geometry.Names[model]) ? serial is not (3 or 4) : null;
    }
}

internal sealed partial class PartyTableReader
{
    internal CharacterAppearance ReadCharacterAppearance()
    {
        Open("ModelFactory", afterField: "defaultWeaponBoneTable");
        Method(Newobj, ".ctor");
        Expect(Stloc_2);
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            Expect(Ldloc_2);
            if (Next(Stsfld))
            {
                break;
            }
            if (!names.Add(Text() ?? throw Invalid()))
            {
                throw Invalid();
            }
            Method(Callvirt, "Add");
        }
        Field(Stsfld, "garnetShortHairTable");

        Open("ModelFactory", "CreateModel", parameterCount: 2);
        LocateField(Ldsfld, "garnetShortHairTable", "ModelFactory");
        Locate([(byte)Ldc_i4_0, (byte)Call]);
        Expect(Ldc_i4_0);
        Method(Call, "ToUInt16");
        Expect(Stloc_s);
        byte local = Take(1)[0];
        Expect(Ldloc_s);
        ExpectLocal(local);
        if (names.Count == 0)
        {
            throw Invalid();
        }
        int scenario = Number();
        Expect(Clt, Ldc_i4_0, Ceq);
        return new CharacterAppearance(names, scenario);
    }
}
