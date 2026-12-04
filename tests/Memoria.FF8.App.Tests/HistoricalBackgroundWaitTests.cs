using System.Text.Json;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class HistoricalBackgroundWaitTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Field201ContinuesOriginalBackgroundWaitsFromTheirElapsedDeadlines(bool invalidDeadline)
    {
        string path = TestResources.FixturePath("historical-field-countdown");
        byte[] source = File.ReadAllBytes(path);
        string installation = TestResources.GameDirectory;
        GameState saved = GameSession.Load(path);
        Assert.Equal(201, saved.FieldId);
        using GameAssets assets = new(installation);
        JsmProgram program = JsmProgram.Read(assets.ReadFieldProgram(201));
        (int Object, int Script, int Wait, int Deadline)[] waits = [(9, 37, 295, 6), (10, 39, 315, 10), (11, 41, 335, 14)];
        foreach ((int objectId, int scriptId, int wait, int deadline) in waits)
        {
            JsonElement fiber = FindFiber(saved.EventState!.Value, objectId, scriptId);
            Assert.Equal(wait + 1, fiber.GetProperty("Position").GetInt32());
            Assert.Equal(deadline, fiber.GetProperty("WaitUntil").GetInt32());
            Assert.Equal("Frames", fiber.GetProperty("WaitReason").GetString());
            Assert.Equal(0, fiber.GetProperty("Stack").GetArrayLength());
            Assert.DoesNotContain(objectId, program.NativeActorObjects);
            Assert.Equal(Jsm.Opcode.PSHN_L, program.Operations[wait - 1].Opcode);
            Assert.Equal(Jsm.Opcode.WAIT, program.Operations[wait].Opcode);
        }
        if (invalidDeadline)
        {
            JsonObject changed = JsonObject.Create(saved.EventState!.Value)!;
            JsonObject fiber = changed["Fibers"]!.AsArray().OfType<JsonObject>().Single(row => row["ObjectId"]!.GetValue<int>() == 9 && row["ScriptId"]!.GetValue<int>() == 37);
            fiber["WaitUntil"] = 1000;
            saved = saved with { EventState = JsonSerializer.SerializeToElement(changed) };
        }

        GameSession session = new(saved);
        using GameWorld world = new(session, installation, sharedAssets: assets);
        if (invalidDeadline)
        {
            InvalidDataException failure = Assert.Throws<InvalidDataException>(() =>
            {
                world.EnsureField();
            });
            Assert.Contains("Legacy WAIT has an invalid elapsed deadline", failure.Message);
        }
        else
        {
            world.EnsureField();
            Assert.Equal(4, world.Events.Frame);
            AssertCountdowns(world.Events.Capture(), afterCallback: false);
            Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
            Assert.Equal(5, world.Events.Frame);
            AssertCountdowns(world.Events.Capture(), afterCallback: true);
        }
        Assert.Equal(source, File.ReadAllBytes(path));

        void AssertCountdowns(JsonElement snapshot, bool afterCallback)
        {
            foreach ((int objectId, int scriptId, int wait, int deadline) in waits)
            {
                JsonElement fiber = FindFiber(snapshot, objectId, scriptId);
                int remaining = deadline - snapshot.GetProperty("Frame").GetInt32() - 1;
                Assert.Equal(remaining == 0 ? wait + 1 : wait, fiber.GetProperty("Position").GetInt32());
                Assert.Equal("None", fiber.GetProperty("WaitReason").GetString());
                Assert.Equal(0, fiber.GetProperty("WaitUntil").GetInt64());
                JsonElement stack = fiber.GetProperty("Stack");
                if (afterCallback && remaining == 0)
                {
                    Assert.Empty(stack.EnumerateArray());
                }
                else
                {
                    Assert.Equal(remaining, Assert.Single(stack.EnumerateArray()).GetInt32());
                }
            }
        }
    }

    private static JsonElement FindFiber(JsonElement state, int objectId, int scriptId)
    {
        return state.GetProperty("Fibers").EnumerateArray().Single(fiber => fiber.GetProperty("ObjectId").GetInt32() == objectId && fiber.GetProperty("ScriptId").GetInt32() == scriptId && !fiber.GetProperty("Complete").GetBoolean());
    }
}
