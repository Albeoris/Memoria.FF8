using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class FieldSectionBoundaryTests
{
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
