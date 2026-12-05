using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FF8.Platform.Tests;

public sealed class FieldEditorBridgeTests
{
    [Fact]
    public void LoadingStagesRoundTripWithoutTreatingGameOutputAsProgress()
    {
        foreach (FieldEditorLoadStage stage in Enum.GetValues<FieldEditorLoadStage>())
        {
            Assert.True(FieldEditorWire.TryDecodeLoadStage(FieldEditorWire.EncodeLoadStage(stage), out FieldEditorLoadStage decoded));
            Assert.Equal(stage, decoded);
        }
        Assert.False(FieldEditorWire.TryDecodeLoadStage("loaded=226:bgroad_3", out _));
        Assert.False(FieldEditorWire.TryDecodeLoadStage("memoria-field-editor-stage:1000", out _));
        Assert.False(FieldEditorWire.TryDecodeLoadStage(null, out _));
    }

    [Fact]
    public void ReadersSkipOldFramesAndObserveOnlyCompleteSlots()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-editor-frames-");
        try
        {
            using FieldEditorFrames producer = new(directory.FullName, create: true);
            using FieldEditorFrames reader = new(directory.FullName, create: false);
            Assert.Null(reader.Read(0));
            byte[] old = [0, 10, 20, 255, 31, 41, 51, 255];
            producer.Publish(2, 1, old);
            FieldEditorFrame first = Assert.IsType<FieldEditorFrame>(reader.Read(0));
            Assert.Equal(old, first.Rgba);
            Assert.Null(reader.Read(first.Sequence));
            producer.Publish(1, 1, [1, 2, 3, 255]);
            producer.Publish(1, 1, [100, 101, 102, 255]);
            FieldEditorFrame last = Assert.IsType<FieldEditorFrame>(reader.Read(first.Sequence));
            Assert.Equal(1, last.Width);
            Assert.Equal(new byte[] { 100, 101, 102, 255 }, last.Rgba);
            Assert.Equal(old, first.Rgba);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(3840, 2160, 1920, 1080)]
    [InlineData(1080, 1920, 608, 1080)]
    [InlineData(800, 600, 800, 600)]
    public void ViewportFitsTheBoundedTransport(int width, int height, int expectedWidth, int expectedHeight)
    {
        Assert.Equal(new FieldEditorViewport(expectedWidth, expectedHeight), FieldEditorViewport.Fit(width, height));
    }
}
