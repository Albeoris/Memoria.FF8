using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Memoria.FF8.Mods.Tests;

public sealed class JunctionEnemyTextTests
{
    private static readonly ResourceKey Enemy = new("battle/c0m042.dat");

    [Theory]
    [InlineData(11, "en")]
    [InlineData(11, "fr")]
    [InlineData(2, "en")]
    public void RebuildsOnlyNameAndMessageBankWhilePreservingCallbacksAndFollowingSections(int sections, string language)
    {
        using InMemoryResourceSource source = new(new("fixture", GameDataEdition.Classic, [], language));
        byte[] original = EnemyData(sections);
        source.Set(Enemy, original, "dat");
        byte prefix = language == "en" ? (byte)64 : (byte)71;
        ModFile text = Table([prefix], [80, 81], [prefix], [90, 91, 92, 93, 94], [65], [95], [], []);
        Dictionary<ResourceKey, EncodedResource> resources = [];
        List<ModDiagnostic> diagnostics = [];
        JunctionEnemyText.Apply(new(1, [], [text]), source, resources, diagnostics);
        Assert.Empty(diagnostics);
        Assert.Single(resources);
        byte[] result = JunctionTextLayer.Read(source, resources, Enemy)!;
        int info = NativeBattleDatDirectory.Section(original, sections == 11 ? 6 : 0);
        int scripts = NativeBattleDatDirectory.Section(original, sections == 11 ? 7 : 1);
        Assert.Equal([80, 81, 0], result[info..(info + 3)]);
        Assert.Equal(original[(info + 24)..(scripts + 36)], result[(info + 24)..(scripts + 36)]);
        Assert.Equal([0, 0, 6, 0, 255, 255, 0, 0], result[(scripts + 36)..(scripts + 44)]);
        Assert.Equal([90, 91, 92, 93, 94, 0, 95, 0], result[(scripts + 44)..(scripts + 52)]);
        Assert.Equal(original[(scripts + 48)..], result[(scripts + 52)..]);
        Assert.Equal(result.Length, ReadInt32LittleEndian(result.AsSpan((sections + 1) * 4)));
        if (sections == 11)
        {
            Assert.Equal(scripts + 52, NativeBattleDatDirectory.Section(result, 8));
        }
    }

    [Fact]
    public void SelectedGameplayChangesSurviveTranslationAndInvalidBanksAreNotPublished()
    {
        using InMemoryResourceSource source = new(new("fixture", GameDataEdition.Remastered, [], "fr"));
        byte[] original = EnemyData(11);
        byte[] selected = original.ToArray();
        int info = NativeBattleDatDirectory.Section(selected, 6);
        int scripts = NativeBattleDatDirectory.Section(selected, 7);
        selected[info] = 77;
        selected[info + 30] = 78;
        source.Set(Enemy, original, "dat");
        ModFile text = Table([64], [80], [64], [90], [65], [95]);
        Dictionary<ResourceKey, EncodedResource> resources = new() { [Enemy] = new(Enemy, "dat", 1, "gameplay", selected) };
        List<ModDiagnostic> diagnostics = [];
        JunctionEnemyText.Apply(new(1, [], [text]), source, resources, diagnostics);
        Assert.Empty(diagnostics);
        byte[] result = JunctionTextLayer.Read(source, resources, Enemy)!;
        Assert.Equal(77, result[info]);
        Assert.Equal(78, result[info + 30]);
        Assert.Equal(90, result[scripts + 44]);
        selected[scripts + 38] = 100;
        EncodedResource invalid = new(Enemy, "dat", 2, "broken", selected);
        resources[Enemy] = invalid;
        JunctionEnemyText.Apply(new(2, [], [text]), source, resources, diagnostics);
        Assert.Same(invalid, resources[Enemy]);
        Assert.Equal(text.RelativePath, Assert.Single(diagnostics).RelativePath);
    }

    private static ModFile Table(params byte[][] texts)
    {
        using MemoryStream data = new();
        using BinaryWriter writer = new(data);
        int offset = texts.Length * 4;
        foreach (byte[] text in texts)
        {
            writer.Write(offset);
            offset += text.Length + 1;
        }
        foreach (byte[] text in texts)
        {
            writer.Write(text);
            writer.Write((byte)0);
        }
        byte[] bytes = data.ToArray();
        return new("language", ModFormat.Junction, "direct/text/battle/c0m042.msd", 1, () => bytes);
    }

    private static byte[] EnemyData(int count)
    {
        byte[] info = new byte[256];
        info[0] = 64;
        info[30] = 66;
        byte[] scripts = new byte[48];
        WriteInt32LittleEndian(scripts, 3);
        WriteInt32LittleEndian(scripts.AsSpan(4), 16);
        WriteInt32LittleEndian(scripts.AsSpan(8), 36);
        WriteInt32LittleEndian(scripts.AsSpan(12), 44);
        for (int position = 16; position < 36; position += 4)
        {
            WriteInt32LittleEndian(scripts.AsSpan(position), 20);
        }
        scripts[38] = 2;
        scripts[40] = 255;
        scripts[41] = 255;
        scripts[44] = 64;
        scripts[46] = 65;
        byte[][] sections = count == 11 ? [[1], [2], [3], [4], [5], [6], info, scripts, [9], [10], [11]] : [info, scripts];
        return JunctionBattleDatChunkTests.Dat(sections);
    }
}
