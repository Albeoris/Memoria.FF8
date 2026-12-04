using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class HistoricalOpenDialogueTests
{
    [Fact]
    public void HistoricalOpenQuestionLoadsAndWaitsForPlayerInput()
    {
        string path = TestResources.FixturePath("historical-field-question");
        byte[] source = File.ReadAllBytes(path);
        using JsonDocument document = JsonDocument.Parse(source);
        JsonElement original = document.RootElement.GetProperty("EventState");
        JsonElement originalPrompt = Assert.Single(original.GetProperty("Dialogues").EnumerateArray());
        int channel = originalPrompt.GetProperty("Channel").GetInt32();
        int operation = originalPrompt.GetProperty("Operation").GetInt32();
        Assert.False(originalPrompt.TryGetProperty("NativeWindow", out _));
        Assert.Equal(8, originalPrompt.GetProperty("LastChoice").GetInt32() - originalPrompt.GetProperty("FirstChoice").GetInt32() + 1);

        GameSession session = new(GameSession.Load(path));
        using GameWorld world = new(session, TestResources.GameDirectory);
        world.EnsureField();
        Assert.Equal(762, world.Events.Frame);
        AssertOpenPrompt();
        JsonElement restored = world.Events.Capture();
        Assert.True(JsonElement.DeepEquals(original.GetProperty("EventRandom"), restored.GetProperty("EventRandom")));
        var oldFibers = original.GetProperty("Fibers").EnumerateArray().ToDictionary(fiber => fiber.GetProperty("Sequence").GetInt64());
        foreach (JsonElement fiber in restored.GetProperty("Fibers").EnumerateArray())
        {
            JsonElement old = oldFibers[fiber.GetProperty("Sequence").GetInt64()];
            int position = old.GetProperty("Position").GetInt32();
            if (old.GetProperty("DialogueChannel").GetInt32() == channel && old.GetProperty("WaitReason").GetString() == "Dialogue")
            {
                Assert.Equal(operation + 1, position);
                position = operation;
            }
            Assert.Equal(position, fiber.GetProperty("Position").GetInt32());
        }

        world.Events.Step();
        Assert.Equal(763, world.Events.Frame);
        Assert.Null(world.Events.LastFault);
        Assert.Empty(world.Events.DialogueOutcomes);
        AssertOpenPrompt();
        JsonElement held = Assert.Single(world.Events.Capture().GetProperty("Fibers").EnumerateArray(), fiber => fiber.GetProperty("DialogueChannel").GetInt32() == channel);
        Assert.Equal(operation, held.GetProperty("Position").GetInt32());
        Assert.False(held.GetProperty("NativeDialogueConsumer").GetProperty("ConfirmationReceived").GetBoolean());
        Assert.Equal(source, File.ReadAllBytes(path));

        void AssertOpenPrompt()
        {
            DialogueState current = Assert.Single(world.Events.Dialogues);
            Assert.Equal(channel, world.Events.CurrentDialogue?.Channel);
            Assert.Equal(originalPrompt.GetProperty("Text").GetString(), current.Text);
            Assert.Equal(originalPrompt.GetProperty("FirstChoice").GetInt32(), current.FirstChoice);
            Assert.Equal(originalPrompt.GetProperty("LastChoice").GetInt32(), current.LastChoice);
            Assert.Equal(originalPrompt.GetProperty("InitialChoice").GetInt32(), current.InitialChoice);
            Assert.Equal(originalPrompt.GetProperty("CancelChoice").GetInt32(), current.CancelChoice);
            Assert.True(current.CanConfirm);
            Assert.True(world.Events.CanReceiveDialogueInput(current));
        }
    }
}
