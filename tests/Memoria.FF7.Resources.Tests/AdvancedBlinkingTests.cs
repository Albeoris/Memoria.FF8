using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class AdvancedBlinkingTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory();
    private static readonly Ff7NativeEyeProfile Profile = new(true, "c_eye2.tim", "c_eye2r.tim");

    [Fact]
    public void ModelSpecificExpressionsOverrideSharedTexturesPerMaterialAfterArchiveClose()
    {
        Ff7FieldEyeResources eyes;
        using (LgpArchive archive = Open(("c_eye2_3.tex", 10), ("Eye_AAAA_3.TEX", 11), ("c_eye2r_4.tex", 12), ("mouth_AAAA_2.tex", 13), ("c_mouth_2.tex", 14)))
        {
            eyes = new(0, 7, 1, null, null) { Expressions = new(archive, "aaaa", 0, Profile) };
        }
        Ff7FieldExpression expression = new(3, 4, 2);
        Assert.Equal(11, Pixel(eyes.Alternate(7, 1, 0, 0, expression)));
        Assert.Equal(12, Pixel(eyes.Alternate(7, 2, 0, 0, expression)));
        Assert.Equal(13, Pixel(eyes.Alternate(7, 3, 0, 0, expression)));
        Assert.Null(eyes.Alternate(4, 1, 0, 0, expression));
        Assert.Null(eyes.Alternate(7, 0, 0, 0, expression));
        Assert.Null(eyes.Alternate(7, 3, 0, 0, default));
    }

    [Fact]
    public void NpcTexturesUseIndependentOpenClosedAndMouthIndices()
    {
        using LgpArchive archive = Open(("eye_bbab_1.tex", 21), ("eye_bbabR_2.tex", 22), ("npc_eye2_2.tex", 23), ("npc_mouth_0.tex", 24), ("mouth_BBAB_255.tex", 25), ("c_mouth_1.tex", 26));
        Ff7FieldEyeResources eyes = new(9, 0, 1, null, null) { Expressions = new(archive, "BBAB", 9, Profile) };
        Assert.Equal(21, Pixel(eyes.Alternate(0, 1, 1, 2)));
        Assert.Equal(22, Pixel(eyes.Alternate(0, 2, 1, 2)));
        Assert.Equal(23, Pixel(eyes.Alternate(0, 1, 2, 1)));
        Assert.Equal(24, Pixel(eyes.Alternate(0, 3, 0, 0)));
        Assert.Equal(25, Pixel(eyes.Alternate(0, 3, 0, 0, new(0, 0, 255))));
        Assert.Null(eyes.Alternate(0, 3, 0, 0, new(0, 0, 1)));
        Assert.Equal(9, Ff7FieldExpressionTextures.Role("BBAB", 9));
        Assert.Equal(2, Ff7FieldExpressionTextures.Role("azbb", 9));
        Assert.Equal(3, Ff7FieldExpressionTextures.Role("FQCB", 9));
    }

    [Fact]
    public void ExtendedPairFallsBackPerEyeAndNeverChangesUnmodifiedMaterials()
    {
        using LgpArchive archive = Open(("c_eye2_255.tex", 31), ("c_eye2r_03.tex", 32), ("c_eye2r_256.tex", 33), ("c_mouth_3.tex", 34));
        PcTexture original = PcTexture.Read(Texture(35));
        Ff7FieldEyeResources normal = new(0, 0, 1, original, original);
        Ff7FieldEyeResources advanced = normal with { Expressions = new(archive, "AAAA", 0, Profile) };
        Ff7FieldExpression expression = new(255, 3, 3);
        Assert.Equal(31, Pixel(advanced.Alternate(0, 1, 1, 1, expression)));
        Assert.Same(original, advanced.Alternate(0, 2, 1, 1, expression));
        Assert.Equal(34, Pixel(advanced.Alternate(0, 3, 1, 1, expression)));
        Assert.Null(advanced.Alternate(0, 1, 1, 1, new(4, 4, 0)));
        Assert.Null(normal.Alternate(0, 1, 1, 1, expression));
        Assert.Null(normal.Alternate(0, 3, 1, 1, expression));
        Assert.Same(original, normal.Alternate(0, 1, 2, 2, expression));
        Assert.Equal(new Ff7FieldExpression(0, 0, 3), Ff7FieldExpression.FromCommand(2, 5, 3));
    }

    [Fact]
    public void SingleEyeUsesTheOnlyTexturedGroupOfTheOriginalHead()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the single-eye check.");
        Ff7Installation installation = Ff7Installation.Discover(root);
        using LgpArchive characters = installation.OpenArchive(Ff7ResourceRole.CharacterArchive);
        using LgpArchive fields = Open(("chi_red5_3.tex", 41));
        PcFieldModelDescriptor descriptor = new("Red XIII", 0, "ADDA.HRC", "512", [], 0, []);
        Ff7FieldModelResources model = Ff7FieldModelResources.Load(characters, descriptor, Ff7PcExecutableData.Load(installation), fields, advancedBlinking: true);
        Ff7FieldEyeResources eyes = Assert.IsType<Ff7FieldEyeResources>(model.Eyes);
        Assert.Equal(model.Geometry[eyes.HeadPart].Polygon.Groups.Count - 1, eyes.FirstGroup);
        Assert.Equal(41, Pixel(eyes.Alternate(eyes.HeadPart, eyes.FirstGroup, 1, 1, new(3, 3, 0))));
    }

    private LgpArchive Open(params (string Name, byte Value)[] files)
    {
        string path = Path.Combine(work.FullName, "flevel.lgp");
        byte[] empty = new byte[3618];
        "SQUARESOFT"u8.CopyTo(empty.AsSpan(2));
        File.WriteAllBytes(path, empty);
        Dictionary<string, string> members = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, byte value) in files)
        {
            string file = Path.Combine(work.FullName, name);
            File.WriteAllBytes(file, Texture(value));
            members.Add(name, file);
        }
        return LgpArchive.Open(path, replacements: new(members));
    }

    private static byte[] Texture(byte value)
    {
        byte[] texture = new byte[0xEC + 4];
        texture[0] = 1;
        texture[0x3C] = 1;
        texture[0x40] = 1;
        texture[0x68] = 4;
        texture[0xEC] = value;
        return texture;
    }

    private static byte Pixel(PcTexture? texture) => Assert.IsType<PcTexture>(texture).Pixels.Span[0];

    public void Dispose()
    {
        work.Delete(recursive: true);
    }
}
