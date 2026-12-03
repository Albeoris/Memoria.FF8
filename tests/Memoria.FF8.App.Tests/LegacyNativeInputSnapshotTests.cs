using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class LegacyNativeInputSnapshotTests
{
    [Theory]
    [InlineData("App.Tests.LegacyNativeInputSnapshotTests.1", 201, 4)]
    [InlineData("App.Tests.LegacyNativeInputSnapshotTests.2", 253, 762)]
    public void Historical_field_load_retains_input_sample_random_and_instruction_positions(string fixture, int field, long tick)
    {
        string path = TestResources.FixturePath(fixture);
        using JsonDocument original = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement oldField = original.RootElement.GetProperty("EventState");
        JsonElement oldInput = oldField.GetProperty("InputConfiguration");
        Assert.True(JsonElement.DeepEquals(oldInput, original.RootElement.GetProperty("InputConfiguration")));
        Assert.False(oldInput.TryGetProperty("NativeBattleSpeedByte", out _));
        Assert.False(oldInput.TryGetProperty("BattleMessageSpeed", out _));
        GameState restored = GameSession.Load(path);
        Assert.Equal(field, restored.FieldId);
        NativeInputConfiguration input = Assert.IsType<NativeInputConfiguration>(restored.InputConfiguration);
        Assert.Equal(oldInput.GetProperty("Options").GetUInt32(), input.Options);
        Assert.Equal(oldInput.GetProperty("ButtonMap").EnumerateArray().Select(value => value.GetByte()), input.ButtonMap);
        Assert.Null(input.NativeBattleSpeedByte);
        Assert.Null(input.BattleMessageSpeed);
        JsonElement current = restored.EventState!.Value;
        Assert.Equal(tick, current.GetProperty("Frame").GetInt64());
        Assert.True(JsonElement.DeepEquals(oldField.GetProperty("FieldButtonInput"), current.GetProperty("FieldButtonInput")));
        Assert.True(JsonElement.DeepEquals(oldField.GetProperty("EventRandom"), current.GetProperty("EventRandom")));
        Assert.Equal(ReadPositions(oldField), ReadPositions(current));

        static IEnumerable<(int Object, int Script, int Position)> ReadPositions(JsonElement vm) => vm.GetProperty("Fibers").EnumerateArray().Select(fiber => (fiber.GetProperty("ObjectId").GetInt32(), fiber.GetProperty("ScriptId").GetInt32(), fiber.GetProperty("Position").GetInt32()));
    }
}
