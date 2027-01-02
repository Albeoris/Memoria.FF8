using Memoria.FF8.Resources;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Memoria.FF8.Mods.Tests;

public sealed class JunctionFieldTextTests
{
    private static readonly ResourceKey Messages = new("field/test/test.msd");
    private static readonly ResourceKey Script = new("field/test/test.jsm");

    [Theory]
    [InlineData("en", 80, 90)]
    [InlineData("fr", 81, 90)]
    public void TranslatesMatchingMessagesAndRepeatedWindowsInInstructionOrder(string language, byte source, byte expected)
    {
        byte[] script = [0, 0, 0, 0, 0, 0, 8, 0, 5, 0, 0, 7, 0x46, 0, 0, 0, 5, 0, 0, 7, 0x46, 0, 0, 0, 6, 0, 0, 7, 0x46, 0, 0, 0];
        using Installed installed = new(language, new() { [Messages] = [4, 0, 0, 0, source, 0], [Script] = script });
        byte[] windows = new byte[72];
        for (int i = 0; i < 2; i++)
        {
            windows[i * 36] = 0x46;
            windows[i * 36 + 2] = 1;
            windows[i * 36 + 4] = 5;
            WriteInt16LittleEndian(windows.AsSpan(i * 36 + 20), (short)(i == 0 ? -1 : 42));
        }
        ModCatalogSnapshot catalog = new(0, [], [File("field/test.msd", Pair(80, 90)), File("field/test.win", windows)]);
        Dictionary<ResourceKey, EncodedResource> selected = [];
        JunctionFieldText.Apply(catalog, installed, selected, []);
        Assert.Equal(expected, JunctionTextLayer.Read(installed, selected, Messages)![4]);
        byte[] translated = JunctionTextLayer.Read(installed, selected, Script)!;
        Assert.Equal(0x07FFFFFF, ReadInt32LittleEndian(translated.AsSpan(8)));
        Assert.Equal(0x0700002A, ReadInt32LittleEndian(translated.AsSpan(16)));
        Assert.Equal(0x07000006, ReadInt32LittleEndian(translated.AsSpan(24)));
        Assert.Equal(5, script[8]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacesWholeRoomOnlyWhenBothSelectedMembersMatch(bool overridden)
    {
        using Installed installed = new("fr", new() { [Messages] = [4, 0, 0, 0, 80, 0], [Script] = new byte[8] });
        ModFile original = File("room/test.org", [197, 57, 26, 40, 50, 248, 199, 168, 9, 240, 96, 114, 46, 140, 46, 102]);
        ModCatalogSnapshot catalog = new(0, [], [original, File("room/test.jsm", [0, 0, 0, 0, 0, 0, 8, 0]), File("room/test.msd", [4, 0, 0, 0, 88, 0]), File("field/test.msd", Pair(80, 90))]);
        Dictionary<ResourceKey, EncodedResource> selected = [];
        if (overridden)
        {
            selected[Messages] = new(Messages, "msd", 1, "other", [4, 0, 0, 0, 87, 0]);
        }
        JunctionFieldText.Apply(catalog, installed, selected, []);
        Assert.Equal(overridden ? 87 : 88, JunctionTextLayer.Read(installed, selected, Messages)![4]);
        Assert.Equal(!overridden, selected.ContainsKey(Script));
    }

    [Fact]
    public void RebuildsBothWorldTablesAndPreservesDownstreamSections()
    {
        ResourceKey world = new("world/wmsetus.obj");
        byte[] data = new byte[217];
        for (int i = 0; i < 48; i++)
        {
            WriteInt32LittleEndian(data.AsSpan(i * 4), i <= 13 ? 192 : i <= 31 ? 204 : 216);
        }
        data[192] = data[204] = 8;
        data[200] = data[212] = 80;
        data[216] = 42;
        using Installed installed = new("en", new() { [world] = data });
        ModCatalogSnapshot catalog = new(0, [], [File("worldmap.msd", Pair(80, 90, 91, 92, 93)), File("world_places.msd", Pair(80, 94))]);
        Dictionary<ResourceKey, EncodedResource> selected = [];
        JunctionFieldText.Apply(catalog, installed, selected, []);
        byte[] translated = JunctionTextLayer.Read(installed, selected, world)!;
        Assert.Equal(208, ReadInt32LittleEndian(translated.AsSpan(31 * 4)));
        Assert.Equal(220, ReadInt32LittleEndian(translated.AsSpan(32 * 4)));
        Assert.Equal(90, translated[200]);
        Assert.Equal(94, translated[216]);
        Assert.Equal(42, translated[220]);
    }

    private static byte[] Pair(byte original, params byte[] replacement) => [8, 0, 0, 0, 10, 0, 0, 0, original, 0, .. replacement, 0];

    private static ModFile File(string path, byte[] bytes) => new("translations", ModFormat.Junction, "direct/text/" + path, 1, () => bytes);

    private sealed class Installed(string language, Dictionary<ResourceKey, byte[]> files) : IResourceSource
    {
        public ResourceSourceDescriptor Descriptor { get; } = new("fixture", GameDataEdition.Remastered, [], language);
        public ResourceContent? Find(ResourceKey key) => files.TryGetValue(key, out byte[]? bytes) ? new(key, Path.GetExtension(key.Path), 0, "fixture", () => new MemoryStream(bytes, false)) : null;
        public void Dispose()
        {
        }
    }
}
