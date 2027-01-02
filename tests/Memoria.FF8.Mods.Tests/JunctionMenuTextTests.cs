using System.Buffers.Binary;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods.Tests;

public sealed class JunctionMenuTextTests
{
    [Theory]
    [InlineData(GameDataEdition.Classic, "fr", false)]
    [InlineData(GameDataEdition.Remastered, "it", true)]
    [InlineData(GameDataEdition.Remastered, "en", false)]
    public void OverlayFollowsPointersAndPreservesGameplayRecords(GameDataEdition edition, string language, bool overridden)
    {
        using InMemoryResourceSource source = new(new("fixture", edition, [], language));
        Dictionary<int, byte[]> slots = new()
        {
            [1] = [1, 0, 4, 0, 1, 0, 4, 0, 65, 0],
            [87] = [1, 0, 4, 0, 66, 0],
            [96] = [1, 0, 4, 0, 1, 65, 0],
            [127] = [1, 0, 0, 0, 0, 0, 0, 0],
            [128] = [1, 0, 2, 0, 3, 0, 12, 0, 65, 0, 65, 0],
            [160] = [3, 0, 8, 0, 10, 0, 12, 0, 65, 0, 66, 0, 67, 68, 0],
            [177] = [65, .. new byte[16 * 68 - 1]],
            [188] = [0, 0, 7, 6, 5, 4, 3, 2, .. new byte[8], 2, 0, 1, 2, 3, 4, 5, 6],
            [196] = [65, 0, 67, 68, 0]
        };
        byte[] header = new byte[2048];
        using MemoryStream data = new();
        foreach ((int slot, byte[] bytes) in slots)
        {
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(slot * 8), (int)data.Length + 1);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(slot * 8 + 4), bytes.Length);
            data.Write(bytes);
            if (data.Length % 2 != 0)
            {
                data.WriteByte(0);
            }
        }
        source.Set(new("menu/mngrphd.bin"), header, "bin");
        source.Set(new("menu/mngrp.bin"), data.ToArray(), "bin");
        string[] names = ["001", "087", "096", "information", "160", "177", "196"];
        ModCatalogSnapshot catalog = new(0, [], names.Select(name => new ModFile("fixture", ModFormat.Junction, $"direct/text/mngrp/{name}.msd", 0, () => [8, 0, 0, 0, 10, 0, 0, 0, 65, 0, 67, 68, 0])));
        Dictionary<ResourceKey, EncodedResource> resources = [];
        if (overridden)
        {
            ResourceKey key = new("menu/mngrp.bin");
            resources[key] = new(key, "bin", 0, "other", data.ToArray());
        }
        List<ModDiagnostic> diagnostics = [];
        JunctionMenuText.Apply(catalog, source, resources, diagnostics);
        Assert.Empty(diagnostics);
        byte[] index = JunctionTextLayer.Read(source, resources, new("menu/mngrphd.bin"))!;
        byte[] body = JunctionTextLayer.Read(source, resources, new("menu/mngrp.bin"))!;
        AssertSlot(1, [1, 0, 4, 0, 1, 0, 4, 0, 67, 68, 0]);
        AssertSlot(87, overridden || language == "en" ? slots[87] : [1, 0, 4, 0, 67, 68, 0]);
        AssertSlot(96, [1, 0, 4, 0, 1, 67, 68, 0]);
        AssertSlot(128, [1, 0, 2, 0, 3, 0, 13, 0, 67, 68, 0, 65, 0]);
        AssertSlot(160, [3, 0, 8, 0, 11, 0, 13, 0, 67, 68, 0, 66, 0, 67, 68, 0]);
        AssertSlot(177, [67, 68, 0]);
        AssertSlot(188, [0, 0, 7, 6, 5, 4, 3, 2, .. new byte[8], 3, 0, 1, 2, 3, 4, 5, 6]);
        AssertSlot(196, [67, 68, 0, 67, 68, 0]);

        void AssertSlot(int slot, byte[] expected)
        {
            int offset = BinaryPrimitives.ReadInt32LittleEndian(index.AsSpan(slot * 8)) - 1;
            Assert.Equal(expected, body.AsSpan(offset, expected.Length).ToArray());
        }
    }

    [Fact]
    public void MagazinePagesPreserveChangesFromHigherPriorityResources()
    {
        using InMemoryResourceSource source = new(new("fixture", GameDataEdition.Classic, []));
        ResourceKey key = new("menu/mmag.bin");
        byte[] selected = new byte[136];
        selected[68] = 45;
        Dictionary<ResourceKey, EncodedResource> resources = new() { [key] = new(key, "bin", 1, "other", selected) };
        byte[] pages = new byte[272];
        pages.AsSpan(136).Fill(72);
        source.Set(new("menu/mmag2.bin"), selected, "bin");
        ModCatalogSnapshot catalog = new(0, [], [new("fixture", ModFormat.Junction, "direct/text/mmag.bin", 0, () => pages), new("fixture", ModFormat.Junction, "direct/text/mmag2.bin", 0, () => pages)]);
        JunctionMenuText.Apply(catalog, source, resources, []);
        Assert.Equal(key, Assert.Single(resources).Key);
        byte[] translated = JunctionTextLayer.Read(source, resources, key)!;
        Assert.Equal(pages[136..204], translated[..68]);
        Assert.Equal(selected[68..], translated[68..]);
    }
}
