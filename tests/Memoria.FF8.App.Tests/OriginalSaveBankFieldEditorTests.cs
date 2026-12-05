using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed partial class OriginalSaveBankTests
{
    [Fact]
    public void FieldEditorCatalogListsLoadableBankEntriesWithConcreteSavePaths()
    {
        PlayerSaveStore store = CreateStore();
        GameSession session = new(Defaults());
        store.Save(1, session);
        store.Save(0, session);
        string firstQuick = store.GetPath(0);
        store.Save(0, session);
        string secondQuick = store.GetPath(0);
        Assert.NotEqual(firstQuick, secondQuick);
        File.WriteAllText(store.GetPath(2), "unreadable save");
        byte[] field = NativePcSaveConverter.Export(session.State);
        File.WriteAllBytes(store.GetPath(101), field);
        NativePcSaveData world = NativePcSaveCodec.Decode(field);
        BinaryPrimitives.WriteUInt16LittleEndian(world.Block.AsSpan(NativePcSaveData.MainOffset + 3312), 2);
        File.WriteAllBytes(store.GetPath(131), NativePcSaveCodec.Encode(world));
        string[] originalPaths = Directory.GetFiles(store.OriginalDirectory!).Order().ToArray();

        using MemoryStream output = new();
        FieldEditorSaveCatalog.Write(output, store);
        using JsonDocument catalog = JsonDocument.Parse(output.ToArray());
        JsonElement[] banks = catalog.RootElement.EnumerateArray().ToArray();
        Assert.Equal(new[] { 0, 1, 2 }, banks.Select(bank => bank.GetProperty("number").GetInt32()));
        string?[] memoria = banks[0].GetProperty("entries").EnumerateArray().Select(entry => entry.GetProperty("path").GetString()).ToArray();
        Assert.Equal(new[] { firstQuick, secondQuick, store.GetPath(1) }.Order(), memoria.Order());
        JsonElement nativeField = Assert.Single(banks[1].GetProperty("entries").EnumerateArray());
        Assert.Equal(store.GetPath(101), nativeField.GetProperty("path").GetString());
        Assert.Equal(session.State.FieldId, nativeField.GetProperty("fieldId").GetInt32());
        JsonElement nativeWorld = Assert.Single(banks[2].GetProperty("entries").EnumerateArray());
        Assert.Equal(store.GetPath(131), nativeWorld.GetProperty("path").GetString());
        Assert.Equal(JsonValueKind.Null, nativeWorld.GetProperty("fieldId").ValueKind);
        Assert.Equal(originalPaths, Directory.GetFiles(store.OriginalDirectory!).Order());
        Assert.Equal(field, File.ReadAllBytes(store.GetPath(101)));
    }
}
