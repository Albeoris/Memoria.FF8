using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class FieldTextBoundaryTests
{
    private sealed class Translation : IFf7TextLocalizer
    {
        public string? Text { get; set; }

        public string? LastKey { get; private set; }

        public string? Find(string key)
        {
            LastKey = key;
            return Text;
        }
    }

    [Fact]
    public void RepeatedReadsShareTokensOnlyForTheCurrentTextAndTranslation()
    {
        Translation translation = new();
        PcFieldScripts scripts = PcFieldScripts.ReadLocalized(MakeSection(), false, "example", translation);
        IReadOnlyList<FieldTextToken> original = scripts.ReadText(0);
        string? key = translation.LastKey;
        Assert.Equal(Ff7TextKeys.Field("example", 0), key);
        Assert.Same(original, scripts.ReadText(0));
        Assert.Same(key, translation.LastKey);
        translation.Text = "New";
        IReadOnlyList<FieldTextToken> replacement = scripts.ReadText(0);
        Assert.Equal("New", Ff7DialogueText.Export(replacement));
        Assert.Same(replacement, scripts.ReadText(0));
        translation.Text = null;
        Assert.Equal(original, scripts.ReadText(0));
        Assert.NotSame(replacement, scripts.ReadText(0));

        Ff7DialogueTextTable world = new(scripts.Texts, false, translation);
        Assert.Equal(original, world.Read(0));
        string? worldKey = translation.LastKey;
        Assert.Equal(Ff7TextKeys.World(0), worldKey);
        translation.Text = "World";
        Assert.Equal("World", world.Translation(0));
        Assert.Equal("World", Ff7DialogueText.Export(world.Read(0)));
        Assert.Same(worldKey, translation.LastKey);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void LargeTextDirectoriesDeferBodyReadsWithoutAllocatingAnObjectPerEntry()
    {
        const ushort count = 2048;
        byte[] source = MakeSection();
        int directory = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(4));
        ushort first = 2 + 2 * count;
        Array.Resize(ref source, directory + first + 2);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(directory), count);
        for (int index = 0; index < count; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(directory + 2 + 2 * index), index == count - 1 ? (ushort)(first + 1) : first);
        }
        source[^2] = 0xFF;
        source[^1] = 0x21;
        PcFieldScripts.Read(source);
        long start = GC.GetAllocatedBytesForCurrentThread();
        PcFieldScripts scripts = PcFieldScripts.Read(source);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.True(allocated < 32 * count, $"Reading {count} text offsets allocated {allocated} bytes.");
        Assert.Equal(count, scripts.Texts.Count);
        Assert.True(scripts.Texts[0].IsEmpty);
        Assert.True(scripts.Texts[^2].IsEmpty);
        Assert.True(scripts.Texts.Take(2).All(text => text.IsEmpty));
        Assert.Throws<InvalidDataException>(() => scripts.Texts[^1]);
    }

    [Fact]
    public void NativeTextTerminatorCanFollowAnAudioBlockBoundary()
    {
        byte[] source = MakeSection();
        PcFieldScripts scripts = PcFieldScripts.Read(source);
        Assert.Equal(new byte[] { 0x21, 0x41, 0x4B, 0x41, 0x4F }, scripts.Texts[0].ToArray());
        source[^1] = 0;
        Assert.Throws<InvalidDataException>(() => PcFieldScripts.Read(source).Texts[0]);
    }

    [Fact]
    public void OptionalInstalledBasementRetainsTheOriginalFinalTextBytes()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Set MEMORIA_FF7_GAME_DIR for original field text checks.");
        Ff7Installation installation = Ff7Installation.Discover(root);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.FieldArchive).Path);
        PcFieldFile field = PcFieldFile.ReadCompressed(archive.ReadEntry(Assert.Single(archive.Find("mds7pb_2"))));
        ReadOnlySpan<byte> source = field.GetSection(PcFieldSectionKind.ScriptAndText).Span;
        PcFieldScripts scripts = PcFieldScripts.Read(source);
        int start = scripts.TextOffset + BinaryPrimitives.ReadUInt16LittleEndian(source[(scripts.TextOffset + 2 + 49 * 2)..]);
        int terminator = source[start..].IndexOf((byte)0xFF);
        Assert.True(start < scripts.AkaoOffsets.Min());
        Assert.True(start + terminator > scripts.AkaoOffsets.Min());
        Assert.Equal(source.Slice(start, terminator).ToArray(), scripts.Texts[49].ToArray());
    }

    private static byte[] MakeSection()
    {
        const int code = 108;
        const int text = code + 1;
        const int body = text + 4;
        byte[] source = new byte[body + 6];
        BinaryPrimitives.WriteUInt16LittleEndian(source, 0x0502);
        source[2] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(4), text);
        BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(8), 512);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(6), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(40), body + 1);
        for (int index = 0; index < 32; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(44 + index * 2), code);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(text), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(text + 2), 4);
        new byte[] { 0x21, 0x41, 0x4B, 0x41, 0x4F, 0xFF }.CopyTo(source, body);
        return source;
    }
}
