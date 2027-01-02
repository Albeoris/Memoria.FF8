using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class FieldSectionBoundaryTests
{
    [Fact]
    public void LooseSectionsFollowMemberSelectionAndKeepOtherFieldPayloadsIntact()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string directory = Directory.CreateDirectory(Path.Combine(temp.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(directory, "char.lgp"), []);
            byte[] original = KernelTextResourceTests.LiteralFrame(Container());
            using (BinaryWriter archive = new(File.Create(Path.Combine(directory, "gflevel.lgp"))))
            {
                byte[] name = new byte[20];
                "room"u8.CopyTo(name);
                archive.Write((ushort)0);
                archive.Write("SQUARESOFT"u8);
                archive.Write(1);
                archive.Write(name);
                archive.Write(16 + 27 + 3602);
                archive.Write(new byte[3 + 3602]);
                archive.Write(name);
                archive.Write(original.Length);
                archive.Write(original);
            }
            string field = Path.Combine(temp.FullName, "field");
            string script = Path.Combine(temp.FullName, "script");
            string background = Path.Combine(temp.FullName, "background");
            byte[] decoded = Container();
            decoded[54] = 0xFE;
            File.WriteAllBytes(field, KernelTextResourceTests.LiteralFrame(decoded));
            File.WriteAllBytes(script, [1, 2, 3, 4, 5, 6, 7, 8]);
            File.WriteAllBytes(background, [9]);
            Ff7Installation installation = Ff7Installation.Discover(temp.FullName, "de").WithReplacements(new Dictionary<string, string>
            {
                ["flevel/ROOM"] = field,
                [@"flevel.lgp\room.chunk.1"] = script,
                ["data/field/gflevel.lgp/room.chunk.9"] = background
            });
            using LgpArchive fields = installation.OpenArchive(Ff7ResourceRole.FieldArchive);
            using LgpArchive reader = fields.ForkReader();
            LgpEntry member = Assert.Single(reader.Entries);
            PcFieldFile selected = PcFieldFile.Read(reader, member);
            Assert.Equal(File.ReadAllBytes(script), selected.GetSection(PcFieldSectionKind.ScriptAndText).ToArray());
            Assert.Equal(new byte[] { 0xFE, 1, 1, 1 }, selected.GetSection(PcFieldSectionKind.Camera).ToArray());
            Assert.Equal(new byte[] { 2, 2, 2, 2 }, selected.GetSection(PcFieldSectionKind.Models).ToArray());
            Assert.Equal(new byte[] { 9 }, selected.GetSection(PcFieldSectionKind.Background).ToArray());
            Assert.Equal(decoded.Length + 1, selected.DecodedLength);
            Assert.Throws<InvalidDataException>(() => PcFieldFile.Read(reader, member, maximumOutputBytes: decoded.Length));
            using Stream? section = installation.OpenOriginal("flevel/room.chunk.1");
            Assert.Equal(new byte[4], Assert.IsType<MemoryStream>(section).ToArray());
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    public void DirectoryBoundsStaleLengthsWithoutIncludingFollowingSectionHeaders(int section)
    {
        byte[] source = Container();
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(42 + section * 8), 8);
        PcFieldFile field = PcFieldFile.ReadDecoded(source);
        Assert.Equal(4, field.Sections[section].Length);
        Assert.Equal(Enumerable.Repeat((byte)section, 4), field.GetSection((PcFieldSectionKind)section).ToArray());
        Assert.Equal(Enumerable.Repeat((byte)(section + 1), 4), field.GetSection((PcFieldSectionKind)(section + 1)).ToArray());
    }

    [Fact]
    public void ShorterDeclaredPayloadsPreserveExistingBytesAndExcludePadding()
    {
        byte[] source = Container();
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(42), 1);
        PcFieldFile field = PcFieldFile.ReadDecoded(source);
        Assert.Equal(new byte[] { 0 }, field.GetSection(PcFieldSectionKind.ScriptAndText).ToArray());
        Assert.Equal(1, field.Sections[0].Length);
    }

    [Theory]
    [InlineData(0, uint.MaxValue)]
    [InlineData(8, 5)]
    public void DeclaredPayloadOutsideMemberRemainsCorrupt(int section, uint length)
    {
        byte[] source = Container();
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(42 + section * 8), length);
        Assert.Throws<InvalidDataException>(() => PcFieldFile.ReadDecoded(source));
    }

    [Theory]
    [InlineData(41)]
    [InlineData(42)]
    [InlineData(45)]
    [InlineData(111)]
    public void InvalidOrOverlappingSectionHeadersRemainCorrupt(uint cameraOffset)
    {
        byte[] source = Container();
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(10), cameraOffset);
        Assert.Throws<InvalidDataException>(() => PcFieldFile.ReadDecoded(source));
    }

    [Theory]
    [InlineData("fship_4")]
    [InlineData("blackbgb")]
    [InlineData("las0_8")]
    [InlineData("itown_w")]
    [InlineData("itown_i")]
    public void InstalledHistoricalSectionBoundariesReachAllFieldConsumers(string name)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrEmpty(root), "Select installed FFVII resources for historical section boundary checks.");
        string[] languages = Ff7Installation.AvailableLanguages(root!).Where(language => language is "en" or "fr").ToArray();
        Assert.SkipWhen(languages.Length == 0, "The historical section boundary checks require installed English or French resources.");
        foreach (string language in languages)
        {
            Ff7Installation installation = Ff7Installation.Discover(root!, language);
            Ff7FieldResources field = Ff7FieldResources.Load(installation, name);
            Assert.Equal(name, field.Name);
            Assert.Equal(9, field.Container.Sections.Count);
            Assert.NotEmpty(field.Scripts.Entities);
        }
    }

    private static byte[] Container()
    {
        byte[] source = new byte[42 + 9 * 8];
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(2), 9);
        for (int section = 0; section < 9; section++)
        {
            int offset = 42 + section * 8;
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(6 + section * 4), (uint)offset);
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(offset), 4);
            source.AsSpan(offset + 4, 4).Fill((byte)section);
        }
        return source;
    }
}
