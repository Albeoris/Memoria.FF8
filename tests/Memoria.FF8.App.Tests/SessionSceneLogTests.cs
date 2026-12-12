using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class SessionSceneLogTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void RepeatedTicksDoNotFormatOrWriteIdenticalSceneMessagesAndReplacementStartsANewLifetime()
    {
        List<string> messages = [];
        SessionSceneLog log = new(messages.Add);
        object owner = new();
        GameState state = new() { Scene = SceneKind.Field, FieldId = 1, FieldName = "field", MovieIndex = 0 };
        log.Write(owner, state);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int tick = 0; tick < 100000; tick++)
        {
            log.Write(owner, state);
        }
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1024);
        Assert.Equal("scene=Field field=1:field movie=0", Assert.Single(messages));
        log.Write(owner, state with { FieldId = 2 });
        log.Write(owner, state with { FieldId = 2, FieldName = "next" });
        log.Write(owner, state with { FieldId = 2, FieldName = "next", MovieIndex = 3 });
        log.Write(owner, state with { Scene = SceneKind.Movie, FieldId = 2, FieldName = "next", MovieIndex = 3 });
        log.Write(new object(), state with { Scene = SceneKind.Movie, FieldId = 2, FieldName = "next", MovieIndex = 3 });
        Assert.Equal(6, messages.Count);
        Assert.Equal(messages[^2], messages[^1]);
    }
}
