using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime.Tests;

public sealed class SnapshotNativeInputMigrationTests
{
    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Historical_matching_bindings_recover_nullable_settings_from_the_recorded_owner(bool departing)
    {
        JsonObject snapshot = CreateSnapshot(departing, out JsonObject root, out JsonObject field, out JsonObject mirror);
        root["NativeBattleSpeedByte"] = 67;
        mirror["FieldMessageSpeedByte"] = 33;
        JsonNode sample = field["FieldButtonInput"]!.DeepClone();
        JsonNode eventRandom = field["EventRandom"]!.DeepClone();
        JsonNode fibers = new JsonArray(new JsonObject { ["ScriptId"] = 2, ["Position"] = 4 });
        field["Fibers"] = fibers;

        GameState restored = Load(snapshot);
        NativeInputConfiguration input = Assert.IsType<NativeInputConfiguration>(restored.InputConfiguration);
        Assert.Equal(0x00020101u, input.Options);
        Assert.Equal(Enumerable.Range(1, 12).Select(value => (byte)value), input.ButtonMap);
        Assert.Null(input.BattleMessageSpeed);
        Assert.Equal<byte?>(67, input.NativeBattleSpeedByte);
        Assert.Equal<byte?>(33, input.FieldMessageSpeedByte);
        Assert.Null(input.SoundVolume);
        JsonElement current = GameSession.ReadCurrentFieldCheckpoint(restored)!.Value;
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(input, Options), current.GetProperty("InputConfiguration")));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(sample, Options), current.GetProperty("FieldButtonInput")));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(eventRandom, Options), current.GetProperty("EventRandom")));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(fibers, Options), current.GetProperty("Fibers")));
    }

    [Theory]
    [InlineData("Options", 0x00020001, 0x00020101)]
    [InlineData("NativeBattleSpeedByte", 67, 68)]
    [InlineData("NativeBattleSpeedByte", null, 68)]
    public void Historical_conflicting_recorded_values_are_rejected(string property, int? rootValue, int mirrorValue)
    {
        JsonObject snapshot = CreateSnapshot(departing: false, out JsonObject root, out _, out JsonObject mirror);
        root[property] = rootValue;
        mirror[property] = mirrorValue;
        Assert.Equal("Root and VM native input configurations disagree.", Assert.Throws<InvalidDataException>(() => Load(snapshot)).Message);
    }

    private static JsonObject CreateSnapshot(bool departing, out JsonObject root, out JsonObject field, out JsonObject mirror)
    {
        GameState state = GameSession.CreateColdProcess().State with { Scene = SceneKind.Field, InputConfiguration = new(NativeInputConfiguration.OriginalInitHash, 0x00020101, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]) };
        JsonObject snapshot = JsonSerializer.SerializeToNode(state, Options)!.AsObject();
        snapshot["SnapshotSchemaVersion"] = 9;
        field = JsonSerializer.SerializeToNode(state, Options)!.AsObject();
        field.Remove("Scene");
        field.Remove("EventState");
        field.Remove("DepartingFieldState");
        if (departing)
        {
            field["TransitionRequested"] = true;
            field["Scene"] = new JsonObject { ["WorldTransitionRequest"] = null };
        }
        snapshot[departing ? "DepartingFieldState" : "EventState"] = field;
        root = snapshot["InputConfiguration"]!.AsObject();
        mirror = field["InputConfiguration"]!.AsObject();
        foreach (JsonObject owner in new[] { root, mirror })
        {
            owner.Remove("BattleMessageSpeed");
            owner.Remove("NativeBattleSpeedByte");
        }
        return snapshot;
    }

    private static GameState Load(JsonObject snapshot)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(snapshot.ToJsonString(Options)));
        return GameSession.Load(stream);
    }
}
