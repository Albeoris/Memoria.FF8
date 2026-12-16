using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleTextureProvenanceGraphTests
{
    [Fact]
    public void Json_alias_restore_preserves_projected_file_descriptors_and_independent_authorities()
    {
        BattleSession session = Fixture();
        NativeBattleRetainedMemory captured = session.CaptureRetainedBattleMemory(session.Capture(), null);
        string json = JsonSerializer.Serialize(captured);
        NativeBattleRetainedMemory first = NativeBattleStorageSnapshots.Restore(JsonSerializer.Deserialize<NativeBattleRetainedMemory>(json)!);
        NativeBattleRetainedMemory second = NativeBattleStorageSnapshots.Restore(JsonSerializer.Deserialize<NativeBattleRetainedMemory>(json)!);
        NativeBattleNodeSource source = first.EffectMemory!.Recover93!.Nodes.Data!;
        NativeBattleTextureFileSource file = Assert.Single(source.Arena.TextureFiles!.Value);
        Assert.Equal(16, file.Offset);
        Assert.Equal(4, file.Length);
        Assert.Equal("source.tim", file.Identity.Name);
        Assert.Equal(32, file.Identity.SourceOffset);
        Assert.Equal("container.bin", file.Identity.SourceOwner);
        Assert.Equal(new string('A', 64), file.Sha256);
        NativeBattleTextureFileSource absolute = Assert.Single(source.Arena.Working.TextureFiles!.Value);
        Assert.Equal(80, absolute.Offset);
        Assert.Same(first.EffectMemory!.Arena!.Working, source.Arena.Working);
        source.Arena.RememberTextureFile(16, [1, 2, 3, 4], new("next.tim", NativeBattleTextureDomain.Magic));
        Assert.Equal("next.tim", Assert.Single(source.Arena.TextureFiles!.Value).Identity.Name);
        Assert.Equal("source.tim", Assert.Single(second.EffectMemory!.Recover93!.Nodes.Data!.Arena.TextureFiles!.Value).Identity.Name);
        Assert.Equal(json, JsonSerializer.Serialize(captured));
    }

    [Fact]
    public void Conflicting_view_file_receipt_is_rejected_instead_of_dropping_provenance()
    {
        BattleSession session = Fixture();
        JsonObject saved = JsonSerializer.SerializeToNode(session.CaptureRetainedBattleMemory(session.Capture(), null))!.AsObject();
        saved["EffectMemory"]!["Recover93"]!["Nodes"]!["Data"]!["TextureFiles"]![0]!["Sha256"] = new string('B', 64);
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => NativeBattleStorageSnapshots.Restore(saved.Deserialize<NativeBattleRetainedMemory>()!));
        Assert.Contains("texture files disagree", failure.Message, StringComparison.Ordinal);
    }

    private static BattleSession Fixture()
    {
        BattleSession session = NativeBattleLogicalHostFixture.CreateHosted(new BattleDefinition
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        NativeBattleEffectMemory memory = session.Presentation!.Memory.BeginLoad(0);
        NativeBattleEffectArena arena = memory.Arena!;
        arena.Write(80, [1, 2, 3, 4]);
        arena.Working.SetTextureFiles([new(80, 4, new("source.tim", NativeBattleTextureDomain.Battle) { SourceOwner = "container.bin", SourceOffset = 32 }, new string('A', 64))]);
        NativeBattleNodeSource source = NativeBattleNodeSource.Borrow(arena, 64, 64);
        NativeBattleRecover93NodeState nodes = NativeBattleRecover93NodeState.FromColdProcess() with { Data = source };
        memory = memory with { Recover93 = new(null, [], null, null, null, 0, 0, nodes) };
        typeof(BattlePresentationProcess).GetProperty(nameof(BattlePresentationProcess.NativeEffectMemory))!.SetValue(session.Presentation!, memory);
        return session;
    }
}
