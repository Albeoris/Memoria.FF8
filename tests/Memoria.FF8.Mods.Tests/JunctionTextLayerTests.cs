using Memoria.FF8.Resources;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Memoria.FF8.Mods.Tests;

public sealed class JunctionTextLayerTests
{
    [Fact]
    public void SharedAndOutOfOrderStringsAreReadIndependently()
    {
        ModFile file = File("kernel", [16, 0, 0, 0, 18, 0, 0, 0, 18, 0, 0, 0, 16, 0, 0, 0, 80, 0, 81, 0]);
        var pairs = JunctionTextLayer.ReadPairs(file);
        Assert.Equal(pairs[0].Original, pairs[1].Translation);
        Assert.Equal(pairs[0].Translation, pairs[1].Original);
        Assert.Throws<InvalidDataException>(() => JunctionTextLayer.ReadPairs(File("kernel", [8, 0, 0, 0, 9, 0, 0, 0, 0, 80])));
    }

    [Fact]
    public void MatchingExpandsDictionaryWordsAndPackedLettersWithoutReplacingEditedStrings()
    {
        (byte[] Original, byte[] Translation)[] words = [([0x67, 0x6C], [])];
        (byte[] Original, byte[] Translation)[] pairs = [([0xE8], [0x69])];
        Assert.Equal(new byte[] { 0x69 }, JunctionTextLayer.Translate([14, 32, 32], pairs, 0, words));
        Assert.Equal(new byte[] { 0x67, 0x6C, 0x60 }, JunctionTextLayer.Translate([14, 32, 0x60], pairs, 0, words));
        Assert.Empty(JunctionTextLayer.Translate([], pairs, 0, words));
    }

    [Fact]
    public void PublishedKernelRebasesOffsetsWithoutChangingCommandData()
    {
        byte[] kernel = new byte[240];
        WriteInt32LittleEndian(kernel, 56);
        for (int section = 0; section < 56; section++)
        {
            WriteInt32LittleEndian(kernel.AsSpan(4 + section * 4), section == 0 ? 228 : section <= 31 ? 236 : 240);
        }
        kernel[230] = 2;
        kernel[233] = 19;
        kernel[236] = 80;
        kernel[238] = 81;
        using Installed source = new(kernel);
        ModCatalogSnapshot catalog = new(0, [], [File("namedic", [8, 0, 0, 0, 9, 0, 0, 0, 0, 0]),
            File("kernel", [16, 0, 0, 0, 18, 0, 0, 0, 21, 0, 0, 0, 23, 0, 0, 0, 80, 0, 82, 83, 0, 90, 0, 92, 0])]);
        Assert.True(JunctionEncodedResources.TryPrepare(catalog, source, "en", out var selected, out var diagnostics), string.Join(Environment.NewLine, diagnostics));
        using Stream stream = Assert.Single(selected).Content.OpenRead();
        byte[] changed = new byte[stream.Length];
        stream.ReadExactly(changed);
        Assert.Equal(19, changed[233]);
        Assert.Equal(3, ReadUInt16LittleEndian(changed.AsSpan(230)));
        Assert.Equal(new byte[] { 82, 83, 0, 81, 0 }, changed[236..]);
        Assert.Equal(changed.Length, ReadInt32LittleEndian(changed.AsSpan(132)));
    }

    private static ModFile File(string name, byte[] data) => new("translations", ModFormat.Junction, $"direct/text/{name}.msd", 1, () => data);

    private sealed class Installed(byte[] data) : IResourceSource
    {
        public ResourceSourceDescriptor Descriptor { get; } = new("fixture", GameDataEdition.Classic, [], "en");

        public ResourceContent? Find(ResourceKey key) => key.Path == "main/kernel.bin" ? new(key, "bin", 0, "fixture", () => new MemoryStream(data, false)) : null;

        public void Dispose()
        {
        }
    }
}
