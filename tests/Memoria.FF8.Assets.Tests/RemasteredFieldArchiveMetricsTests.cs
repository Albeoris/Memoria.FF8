using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class RemasteredFieldArchiveMetricsTests
{
    [Theory]
    [InlineData(5, 28, false, false, 12)]
    [InlineData(12, 28, false, false, 12)]
    [InlineData(5, 29, false, false, 5)]
    [InlineData(5, 28, true, false, 5)]
    [InlineData(5, 28, false, true, 5)]
    public void RepairsOnlyUnoccupiedColorSlotAfterInsertedLocalizedMessages(uint originalOffset, uint mapOffset, bool occupied, bool unknownColors, uint expectedOffset)
    {
        string[] names = ["room.mrt", "room_fr.msd", "room_en.msd", "room.pcb", "room.pmd", "room.extra"];
        byte[] listing = Encoding.ASCII.GetBytes(string.Join("\r\n", names));
        byte[] metrics = new byte[names.Length * 12];
        SetEntry(0, 8, 0);
        SetEntry(1, 0, 5);
        SetEntry(2, 4, 8);
        SetEntry(3, 16, originalOffset);
        SetEntry(4, 4, mapOffset);
        SetEntry(5, occupied ? 1u : 0u, occupied ? 24u : 36u);
        byte[] content = new byte[36];
        if (!unknownColors)
        {
            "def\0\0"u8.CopyTo(content.AsSpan(12));
        }
        byte[] expected = metrics.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(expected.AsSpan(40), expectedOffset);

        RemasteredFieldArchiveMetrics.RepairRelocatedColors("room", listing, metrics, content);

        Assert.Equal(expected, metrics);

        void SetEntry(int index, uint length, uint offset)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(metrics.AsSpan(index * 12), length);
            BinaryPrimitives.WriteUInt32LittleEndian(metrics.AsSpan(index * 12 + 4), offset);
        }
    }

    [Fact]
    public void InstalledPanelColorPrefixAndFullFieldUseTheSameOriginalBytes()
    {
        string gameDirectory = TestResources.GameDirectory;
        using IResourceSource selected = GameDataSourceFactory.Open(gameDirectory);
        Assert.SkipUnless(selected.Descriptor.Edition == GameDataEdition.Remastered, "The archive regression requires a Remastered installation.");
        using RemasteredGameDataSource source = new(gameDirectory);
        ResourcePrefix prefix = Assert.IsType<ResourcePrefix>(source.ReadPrefix(new("field/ewpanel1/ewpanel1.pcb"), 8));
        Assert.Equal(16, prefix.Length);

        using GameAssets assets = new(gameDirectory);
        byte[] colors = assets.LoadField(554).NativeRegistration!.Loader!.Colors!.Data.ToArray();
        Assert.Equal(colors[..8], prefix.Bytes);
        Assert.Equal("4B36BD1EA98A619532313BBDDB1DE976CCA8006ECCE60F803C48E7DAFFF0297C", Convert.ToHexString(SHA256.HashData(colors)));
    }
}
