using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class GameplaySaveChocoboWorldTests
{
    [Fact]
    public void Journey_and_auto_battle_are_durable_collection_owners()
    {
        GameplaySaveRootMemberOwnership expected = new("Progression.Collections", GameplaySavePersistenceRequirement.Durable);
        Assert.Equal(expected, GameplaySaveRootOwnership.Members[nameof(GameState.ChocoboWorldJourney)]);
        Assert.Equal(expected, GameplaySaveRootOwnership.Members[nameof(GameState.ChocoboWorldAutoBattle)]);
    }

    [Fact]
    public void Compact_game_session_saves_and_loads_the_active_journey_and_its_owners()
    {
        GameState source = Source();
        DirectoryInfo directory = Directory.CreateTempSubdirectory("ff8-chocobo-component-");
        string path = Path.Combine(directory.FullName, "journey.ff8save");
        try
        {
            GameSession session = new(source);
            session.Save(path, compact: true);
            GameState restored = GameSession.Load(path);
            AssertJourney(source.ChocoboWorldJourney!, restored.ChocoboWorldJourney);
            Assert.True(restored.ChocoboWorldAutoBattle);
            AssertBokoAndRewards(source, restored);
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    [Fact]
    public void Component_capture_codec_and_restore_preserve_journey_and_auto_battle()
    {
        GameState source = Source();
        GameplaySaveComponentDocument captured = Capture(source);
        GameplaySaveCollections owner = captured.Progression!.Collections;
        AssertJourney(source.ChocoboWorldJourney!, owner.ChocoboWorldJourney);
        Assert.True(owner.ChocoboWorldAutoBattle);

        using MemoryStream stream = new();
        GameplaySaveCodec.Write(stream, captured);
        stream.Position = 0;
        GameplaySaveComponentDocument loaded = GameplaySaveCodec.Read(stream);
        GameState restored = GameplaySaveStateRestoration.Restore(loaded, Initialized());
        AssertJourney(source.ChocoboWorldJourney!, restored.ChocoboWorldJourney);
        Assert.True(restored.ChocoboWorldAutoBattle);
        AssertBokoAndRewards(source, restored);
    }

    [Fact]
    public void Component_without_journey_fields_restores_existing_pocket_station_and_reward_history()
    {
        const int headerSize = 48;
        GameState source = Source();
        using MemoryStream stream = new();
        GameplaySaveCodec.Write(stream, Capture(source));
        byte[] current = stream.ToArray();
        JsonObject payload = JsonNode.Parse(current.AsSpan(headerSize))!.AsObject();
        JsonObject collections = payload["Progression"]!["Collections"]!.AsObject();
        Assert.True(collections.Remove(nameof(GameplaySaveCollections.ChocoboWorldJourney)));
        Assert.True(collections.Remove(nameof(GameplaySaveCollections.ChocoboWorldAutoBattle)));

        byte[] legacyPayload = JsonSerializer.SerializeToUtf8Bytes(payload);
        byte[] legacyContainer = new byte[headerSize + legacyPayload.Length];
        current.AsSpan(0, 12).CopyTo(legacyContainer);
        BinaryPrimitives.WriteInt32LittleEndian(legacyContainer.AsSpan(12), legacyPayload.Length);
        SHA256.HashData(legacyPayload).AsSpan().CopyTo(legacyContainer.AsSpan(16));
        legacyPayload.CopyTo(legacyContainer.AsSpan(headerSize));
        using MemoryStream legacy = new(legacyContainer);
        GameplaySaveComponentDocument loaded = GameplaySaveCodec.Read(legacy);
        GameState restored = GameplaySaveStateRestoration.Restore(loaded, Initialized());
        Assert.Null(restored.ChocoboWorldJourney);
        Assert.False(restored.ChocoboWorldAutoBattle);
        AssertBokoAndRewards(source, restored);
    }

    [Fact]
    public void Journey_from_before_the_display_fields_keeps_its_progress()
    {
        ChocoboWorldPlayState play = Source().ChocoboWorldJourney!.Play;
        JsonObject saved = JsonSerializer.SerializeToNode(play)!.AsObject();
        saved.Remove(nameof(play.ScrollingGround));
        saved.Remove(nameof(play.GroundScrollParity));
        saved.Remove(nameof(play.DamageDisplayAge));
        ChocoboWorldPlayState restored = saved.Deserialize<ChocoboWorldPlayState>()!;
        restored.Validate();
        Assert.Equal(play.World.ToArray(), restored.World.ToArray());
        Assert.Equal(play with { World = restored.World, ScrollingGround = null, GroundScrollParity = 0, DamageDisplayAge = byte.MaxValue }, restored);
    }

    private static GameplaySaveComponentDocument Capture(GameState source) => GameplaySaveComponentDocument.CaptureProgression(source, new(1, GameplaySaveResumeKind.Field, 106, 105, new(10, 20, 7, 192), null));

    private static GameState Initialized()
    {
        NativeCharacterVitals characters = MagicSystemFixture.Create();
        string originalHash = NativeInputConfiguration.OriginalInitHash;
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        return session.State with
        {
            CharacterVitals = characters,
            Economy = new()
            {
                Version = 1,
                Rule = NativeEconomy.InitializationRule,
                InitOutSha256 = characters.InitOutSha256,
                Items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray(),
                Gil = 321,
                PastGil = 0,
                EventBankGil72 = 0,
                EventBankPastGil76 = 0
            },
            LimitProgress = new(characters.InitOutSha256, 0, 0, 0, 0, ImmutableArray.CreateRange(new byte[8])),
            PocketStation = new(originalHash, ImmutableArray.CreateRange(new byte[64])),
            SavedBattleFlags = new(originalHash, 0)
        };
    }

    private static GameState Source()
    {
        GameState initialized = Initialized();
        byte[] homeBytes = new byte[64];
        homeBytes[0] = 1;
        homeBytes[1] = 7;
        homeBytes[2] = 0x12;
        homeBytes[3] = 0x18;
        BinaryPrimitives.WriteUInt32LittleEndian(homeBytes.AsSpan(40), 0x12345678);
        NativePocketStationState home = initialized.PocketStation! with { Raw = ImmutableArray.CreateRange(homeBytes) };
        homeBytes[0] |= 2;
        NativePocketStationState mirror = home with { Raw = ImmutableArray.CreateRange(homeBytes) };
        byte[] world = new byte[512];
        homeBytes.CopyTo(world, 0);
        world[20] = 0x25;
        world[47] = 1;
        world[511] = 234;
        ChocoboWorldPlayState play = new() { World = ImmutableArray.CreateRange(world), RandomSeed = 0xDEADBEEF, AnimationTicks = 19, IdleTicks = 37, ScrollingGround = [17, 26, 34, 45, 50, 67, 75, 88], GroundScrollParity = 1, DamageDisplayAge = 3 };
        return initialized with
        {
            FieldId = 106,
            PreviousFieldId = 105,
            FieldLoadContext = null,
            PocketStation = mirror,
            ChocoboWorldJourney = new(play, home, true, mirror.Raw),
            ChocoboWorldAutoBattle = true,
            GameplayPreferences = initialized.GameplayPreferences with { ChocoboWorldMode = ChocoboWorldMode.Memoria },
            ChocoboRewards = new() { AcquiredUniqueRewardIds = ImmutableHashSet.Create("ribbon") },
            GameplaySceneFacts = new(GameplaySaveSceneFactsOrigin.Field, 106, [], [], [0, 255, 255], 0, true, true, false, 0, null, null, null) { PersistentBattleMode = 0, ActiveBattleMode = 0 }
        };
    }

    private static void AssertJourney(ChocoboWorldJourney expected, ChocoboWorldJourney? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.IsAway, actual.IsAway);
        Assert.Equal(expected.AssociatedMirror.ToArray(), actual.AssociatedMirror.ToArray());
        Assert.Equal(expected.NativeWorld.ToArray(), actual.NativeWorld.ToArray());
        Assert.Equal(expected.Play.ScrollingGround!.Value.ToArray(), actual.Play.ScrollingGround!.Value.ToArray());
        Assert.Equal(expected.Play with { World = actual.Play.World, ScrollingGround = actual.Play.ScrollingGround }, actual.Play);
        Assert.Equal(expected.Home!.Raw.ToArray(), actual.Home!.Raw.ToArray());
    }

    private static void AssertBokoAndRewards(GameState expected, GameState actual)
    {
        Assert.Equal(expected.PocketStation!.Raw.ToArray(), actual.PocketStation!.Raw.ToArray());
        Assert.Equal(expected.Economy!.Gil, actual.Economy!.Gil);
        Assert.Equal(expected.GameplayPreferences.ChocoboWorldMode, actual.GameplayPreferences.ChocoboWorldMode);
        Assert.Equal(expected.ChocoboRewards.AcquiredUniqueRewardIds.Order(), actual.ChocoboRewards.AcquiredUniqueRewardIds.Order());
    }
}
