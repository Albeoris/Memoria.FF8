using System.Numerics;
using System.Reflection.PortableExecutable;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed record BattleStatusMark(uint Mask, uint Blocked, int Anchor, int Blend, bool Rotate, string Name, string? Sprite, int TextureCount, Vector3 Offset, float Scale, float Distance);
public sealed record BattleStatusImages(UnityTexture2D[] Textures, FieldSps? Sprite);
public sealed record BattleStatusCatalog(BattleStatusMark[] Marks, BattleIcon[][] Characters, float DistanceScale);

public sealed partial class Ff9Resources
{
    private BattleStatusCatalog? statusCatalog;
    private readonly Dictionary<int, BattleStatusImages> statusImages = [];

    public BattleStatusCatalog StatusCatalog
    {
        get
        {
            if (statusCatalog == null)
            {
                using PEReader pe = new(File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll")));
                statusCatalog = new PartyTableReader(pe).StatusIcons();
            }

            return statusCatalog;
        }
    }

    public BattleStatusImages StatusImages(int index)
    {
        if (statusImages.TryGetValue(index, out BattleStatusImages? images))
        {
            return images;
        }

        BattleStatusMark mark = StatusCatalog.Marks[index];
        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        UnityTexture2D[] textures = new UnityTexture2D[mark.TextureCount];
        for (int i = 0; i < textures.Length; i++)
        {
            string key = $"embeddedasset/battlemap/status/{mark.Name}";
            if (mark.Sprite == null)
            {
                key += $"/{mark.Name}_{i + 1}";
            }
            textures[i] = embedded.ReadTexture2D(Find(embedded, key));
        }

        FieldSps? sps = mark.Sprite == null ? null : FieldSps.Parse(ReadBytes(Bundle(2), $"assets/resources/battlemap/battlesps/{mark.Sprite}.sps.bytes"));
        images = new BattleStatusImages(textures, sps);
        statusImages.Add(index, images);
        return images;
    }
}

internal sealed partial class PartyTableReader
{
    public BattleStatusCatalog StatusIcons()
    {
        Open("btl2d");
        var icons = Rows("STAT_ICON_TBL", () =>
        {
            uint mask = (uint)Number();
            uint blocked = (uint)Number();
            Expect(Ldnull);
            return (mask, blocked, Anchor: Number(), Blend: Number(), Kind: Number(), Rotate: Number() != 0);
        });
        Field(Stsfld, "wStatIconTbl");
        int[][] bones = Rows(null, () => Values(), false);
        Field(Stsfld, "wBonePC");
        int[][] y = Rows(null, () => Values("SByte"), false);
        Field(Stsfld, "wYofsPC");
        int[][] z = Rows(null, () => Values("SByte"), false);
        Field(Stsfld, "wZofsPC");
        if (bones.Length != y.Length || bones.Length != z.Length)
        {
            throw Invalid();
        }

        BattleIcon[][] characters = new BattleIcon[bones.Length][];
        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i].Length != y[i].Length || bones[i].Length != z[i].Length || icons.Any(icon => (uint)icon.Anchor >= bones[i].Length))
            {
                throw Invalid();
            }
            characters[i] = bones[i].Select((bone, j) => new BattleIcon((byte)bone, (sbyte)y[i][j], (sbyte)z[i][j])).ToArray();
        }

        Open("BattleSPS");
        float distanceScale = FloatValue();
        Field(Stsfld, "spsK");

        Open("BattleSPSSystem", "_loadSPSBin");
        Expect(Ldarg_0);
        Field(Ldfld, "_spsBinDict");
        Expect(Ldarg_1);
        Method(Callvirt, "ContainsKey");
        Expect(Brfalse);
        if (Word() != 2)
        {
            throw Invalid();
        }
        Expect(Ldc_i4_1, Ret);
        string?[] names = Rows("String", Text, false);
        Open("BattleSPSSystem");
        var textures = Rows("SPSTexture", () => (Name: Text() ?? throw Invalid(), Kind: Text(), Count: Number(), Offset: Vector(), Scale: FloatValue(), Distance: FloatValue()));
        Field(Stsfld, "statusTextures");
        if (textures.Length != icons.Length || names.Length != icons.Length || !(distanceScale > 0))
        {
            throw Invalid();
        }

        BattleStatusMark[] result = new BattleStatusMark[icons.Length];
        for (int i = 0; i < icons.Length; i++)
        {
            var icon = icons[i];
            var tex = textures[i];
            bool animatedSprite = icon.Kind == 0;
            if (tex.Count < 1 || !string.Equals(tex.Kind, animatedSprite ? "sps" : "shp", StringComparison.OrdinalIgnoreCase) || animatedSprite && (tex.Count != 1 || string.IsNullOrEmpty(names[i])))
            {
                throw Invalid();
            }
            result[i] = new BattleStatusMark(icon.mask, icon.blocked, icon.Anchor, icon.Blend, icon.Rotate, tex.Name, animatedSprite ? names[i] : null, tex.Count, tex.Offset, tex.Scale, tex.Distance);
        }

        return new BattleStatusCatalog(result, characters, distanceScale);
    }

    private Vector3 Vector()
    {
        if (Next(Call))
        {
            Method(Call, "get_zero");
            return Vector3.Zero;
        }

        Vector3 value = new(FloatValue(), FloatValue(), FloatValue());
        Method(Newobj, ".ctor");
        return value;
    }
}
