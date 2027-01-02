using System.Buffers.Binary;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods.Tests;

public sealed class JunctionBattleDatChunkTests
{
    [Theory]
    [InlineData("c0m042", 11)]
    [InlineData("d0c000", 10)]
    [InlineData("d0w000", 4)]
    public void RebuildsOneCompletePackedDatFromSelectedSections(string model, int sectionCount)
    {
        ResourceKey key = new($"battle/{model}.dat");
        byte[][] sections = Enumerable.Range(1, sectionCount).Select(value => new[] { (byte)value }).ToArray();
        using InstalledDat source = new(key, Dat(sections));
        ModFile neutral = File("high", $"direct/{key}.chunk.2", [20]);
        ModFile localized = File("high", $"direct/lang-en/{key}.chunk.2", [21, 22, 23]);
        ModFile wrongLanguage = File("high", $"direct/lang-fr/{key}.chunk.3", [30]);
        ModFile fourth = File("low", $"{key}.chunk.4", [40, 41]);
        ModCatalogSnapshot catalog = Catalog(neutral, localized, wrongLanguage, fourth);

        Assert.True(JunctionEncodedResources.TryPrepare(catalog, source, "en", out IReadOnlyList<EncodedResource> files, out IReadOnlyList<ModDiagnostic> issues));
        Assert.Empty(issues);
        EncodedResource modelData = Assert.Single(files);
        Assert.Equal(key, modelData.Key);
        byte[] replacement = Read(modelData);
        Assert.Equal(sectionCount, BinaryPrimitives.ReadInt32LittleEndian(replacement));
        Assert.Equal(replacement.Length, BinaryPrimitives.ReadInt32LittleEndian(replacement.AsSpan((sectionCount + 1) * sizeof(int))));
        for (int section = 0; section < sectionCount; section++)
        {
            byte[] expected = section switch { 1 => [21, 22, 23], 3 => [40, 41], _ => sections[section] };
            Assert.Equal(expected, replacement[NativeBattleDatDirectory.Section(replacement, section)..NativeBattleDatDirectory.Section(replacement, section + 1)]);
        }
    }

    [Theory]
    [InlineData("de", 20, 33)]
    [InlineData("fr", 21, 33)]
    public void RemasteredUsesMatchingThenNeutralThenEnglishSections(string language, byte second, byte third)
    {
        ResourceKey key = new("battle/d0c000.dat");
        using InstalledDat source = new(key, Dat(Enumerable.Range(1, 10).Select(value => new[] { (byte)value }).ToArray()), GameDataEdition.Remastered);
        ModCatalogSnapshot catalog = Catalog(File("models", $"direct/lang-en/{key}.chunk.2", [22]), File("models", $"direct/{key}.chunk.2", [20]), File("models", $"direct/lang-fr/{key}.chunk.2", [21]), File("models", $"direct/lang-en/{key}.chunk.3", [33]));
        Assert.True(JunctionEncodedResources.TryPrepare(catalog, source, language, out var files, out var issues));
        Assert.Empty(issues);
        byte[] replacement = Read(Assert.Single(files));
        Assert.Equal(second, replacement[NativeBattleDatDirectory.Section(replacement, 1)]);
        Assert.Equal(third, replacement[NativeBattleDatDirectory.Section(replacement, 2)]);
    }

    [Theory]
    [InlineData("battle/d0c000.dat")]
    [InlineData("battle/d0w000.dat")]
    public void FullDatProvidesTheBaseAndBlocksLowerPriorityChunks(string path)
    {
        ResourceKey key = new(path);
        byte[] vanilla = Dat([[1], [2], [3], [4]]);
        byte[] full = Dat([[10], [11], [12], [13]]);
        using InstalledDat source = new(key, vanilla);
        ModCatalogSnapshot catalog = Catalog(File("high", $"{key}.chunk.2", [22]), File("medium", key.Path, full),
            File("medium", $"{key}.chunk.3", [23]), File("low", $"{key}.chunk.4", [24]));

        Assert.True(JunctionEncodedResources.TryPrepare(catalog, source, "en", out IReadOnlyList<EncodedResource> files, out _));
        Assert.Equal(Dat([[10], [22], [23], [13]]), Read(Assert.Single(files)));
        Assert.True(JunctionEncodedResources.TryPrepare(Catalog(File("high", key.Path, full), File("low", $"{key}.chunk.0", [99])),
            source, "en", out files, out IReadOnlyList<ModDiagnostic> issues));
        Assert.Empty(issues);
        Assert.Equal(full, Read(Assert.Single(files)));
    }

    [Fact]
    public void RejectsUnsupportedAndMalformedWinningChunksBeforePublishingAnyPartOfTheDat()
    {
        ResourceKey key = new("battle/c0m042.dat");
        byte[] stock = Dat(Enumerable.Range(1, 11).Select(value => new[] { (byte)value }).ToArray());
        using InstalledDat source = new(key, stock);
        ModFile invalid = File("high", $"{key}.chunk.12", [99]);
        Assert.False(JunctionEncodedResources.TryPrepare(Catalog(invalid, File("low", key.Path, stock)), source, "en",
            out IReadOnlyList<EncodedResource> files, out IReadOnlyList<ModDiagnostic> issues));
        Assert.Empty(files);
        Assert.Equal(invalid.RelativePath, Assert.Single(issues).RelativePath);

        byte[] malformed = stock.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(malformed.AsSpan(8), malformed.Length + 1);
        ModFile chunk = File("high", $"{key}.chunk.2", [40]);
        ModFile badBase = File("low", key.Path, malformed);
        Assert.False(JunctionEncodedResources.TryPrepare(Catalog(chunk, badBase), source, "en", out files, out issues));
        Assert.Empty(files);
        Assert.Equal(badBase.PackageId, Assert.Single(issues).PackageId);

        using InstalledDat twoSections = new(key, Dat([[1], [2]]));
        Assert.False(JunctionEncodedResources.TryPrepare(Catalog(chunk), twoSections, "en", out files, out issues));
        Assert.Empty(files);
        Assert.Contains("layout", Assert.Single(issues).Message);
    }

    private static ModCatalogSnapshot Catalog(params ModFile[] files) => new(1, [], files);

    private static ModFile File(string id, string path, byte[] bytes) => new(id, ModFormat.Junction, path, 1, () => bytes);

    internal static byte[] Dat(byte[][] sections)
    {
        int offset = (sections.Length + 2) * sizeof(int);
        using MemoryStream bytes = new();
        using BinaryWriter writer = new(bytes);
        writer.Write(sections.Length);
        foreach (byte[] section in sections)
        {
            writer.Write(offset);
            offset += section.Length;
        }
        writer.Write(offset);
        foreach (byte[] section in sections)
        {
            writer.Write(section);
        }
        return bytes.ToArray();
    }

    private static byte[] Read(EncodedResource resource)
    {
        using Stream input = resource.Content.OpenRead();
        using MemoryStream bytes = new();
        input.CopyTo(bytes);
        return bytes.ToArray();
    }

    private sealed class InstalledDat(ResourceKey key, byte[] bytes, GameDataEdition edition = GameDataEdition.Classic) : IResourceSource
    {
        public ResourceSourceDescriptor Descriptor { get; } = new("fixture", edition, []);
        public ResourceContent? Find(ResourceKey requested) => requested == key ? new(key, "dat", 0, "fixture", () => new MemoryStream(bytes, writable: false)) : null;
        public void Dispose()
        {
        }
    }
}
