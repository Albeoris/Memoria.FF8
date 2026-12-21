using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class FieldEditorSessionProtocolTests
{
    [Fact]
    public async Task DelayedFreezeReturnsTheStoppedActorsFrameAcrossViewportChanges()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-editor-protocol-");
        try
        {
            using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(10));
            CancellationToken token = deadline.Token;
            string pipe = "memoria-field-editor-" + Guid.NewGuid().ToString("N");
            using FieldEditorFrames frames = new(directory.FullName, create: true);
            using FieldEditorBridge bridge = new(new(directory.FullName, pipe, null, false, 1, true));
            bridge.Publish(1, 1, [0, 0, 0, 255]);
            using NamedPipeClientStream connection = new(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await connection.ConnectAsync(token);
            using StreamWriter writer = new(connection, new UTF8Encoding(false), leaveOpen: true);
            using StreamReader reader = new(connection, Encoding.UTF8, leaveOpen: true);
            int frame = 0;
            bool inspectable = false;
            Send(1, FieldEditorWire.PauseAndInspect);
            Assert.NotNull((await ReadReply(1)).Error);
            Assert.False(bridge.Paused);

            inspectable = true;
            int initial = frame;
            for (int i = 0; i < 16; i++)
            {
                Send(0, "status");
            }
            Send(2, FieldEditorWire.PauseAndInspect);
            for (int i = 1; i <= 512; i++)
            {
                Send(0, "viewport", new FieldEditorViewport(i, 480));
            }
            Send(3, "inspect");
            FieldEditorScene frozen = ReadScene(await ReadReply(2));
            Assert.True(bridge.Paused);
            Assert.True(frozen.Frame >= initial + 2);
            Assert.Equal(frame, frozen.Frame);
            Assert.Equal(frame, Assert.Single(frozen.Actors).Position.X);
            FieldEditorScene next = ReadScene(await ReadReply(3));
            Tick();
            Assert.Equal(new FieldEditorViewport(512, 480), bridge.Viewport);
            Assert.Equal(frozen.Frame, next.Frame);
            Assert.Equal(frozen.Actors, next.Actors);
            Send(4, FieldEditorWire.Resume);
            Assert.Null((await ReadReply(4)).Error);
            Assert.False(bridge.Paused);
            Assert.True(frame > frozen.Frame);

            void Tick()
            {
                bridge.BeginInputFrame(request =>
                {
                    if (request.Command == "status")
                    {
                        return frame;
                    }
                    Assert.Equal("inspect", request.Command);
                    Assert.True(bridge.Paused);
                    FieldEditorActor actor = new(0, 0, 0, 0, new(frame, 0, 0), 0, 0, true, true);
                    return inspectable ? new FieldEditorScene(1, "field", frame, [actor], [], []) : null;
                });
                if (!bridge.Paused)
                {
                    frame++;
                }
            }

            void Send(long id, string command, object? argument = null)
            {
                FieldEditorRequest request = new(id, command, FieldEditorWire.Encode(argument));
                writer.WriteLine(JsonSerializer.Serialize(request, FieldEditorWire.Json));
            }

            async Task<FieldEditorResponse> ReadReply(long id)
            {
                await writer.FlushAsync(token);
                Task<string?> pending = reader.ReadLineAsync(token).AsTask();
                while (!pending.IsCompleted)
                {
                    Tick();
                    await Task.Delay(1, token);
                }
                FieldEditorResponse response = JsonSerializer.Deserialize<FieldEditorResponse>((await pending)!, FieldEditorWire.Json)!;
                Assert.Equal(id, response.Id);
                return response;
            }

            static FieldEditorScene ReadScene(FieldEditorResponse response)
            {
                Assert.Null(response.Error);
                return Assert.IsType<FieldEditorScene>(FieldEditorWire.Decode<FieldEditorScene>(response.Result));
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void OnlyAnIncompatibleContinuationCarriesTheFreshEntryHint()
    {
        GameState save = new() { Scene = SceneKind.Field, FieldId = 12 };
        FieldEditorStartup.ValidateExactContinuation(save, 12, null);
        FieldEditorContinuationException mismatch = Assert.Throws<FieldEditorContinuationException>(() => FieldEditorStartup.ValidateExactContinuation(save with { FieldId = 13 }, 12, null));
        Assert.Throws<FieldEditorContinuationException>(() => FieldEditorStartup.ValidateExactContinuation(save with { Scene = SceneKind.WorldMap }, 12, null));
        Assert.Throws<FieldEditorContinuationException>(() => FieldEditorStartup.ValidateExactContinuation(save, 12, new(Story: 1)));
        string line = FieldEditorWire.EncodeSaveFailure("session", mismatch);
        Assert.Equal(mismatch.Message, Assert.IsType<FieldEditorContinuationException>(FieldEditorWire.DecodeSaveFailure("session", line)).Message);
        Assert.Null(FieldEditorWire.DecodeSaveFailure("another-session", line));
        Assert.Null(FieldEditorWire.DecodeSaveFailure("session", line + "invalid"));
        Assert.Null(FieldEditorWire.DecodeSaveFailure("session", mismatch.Message));

        LaunchOptions missing = new() { StatePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), FieldEditorTargetField = 12 };
        FieldEditorSaveException readFailure = Assert.Throws<FieldEditorSaveException>(() => FieldEditorStartup.CreateSession(missing, null, out _));
        Assert.IsType<FileNotFoundException>(readFailure.InnerException);
        string failureLine = FieldEditorWire.EncodeSaveFailure("session", readFailure);
        Assert.IsType<FieldEditorSaveException>(FieldEditorWire.DecodeSaveFailure("session", failureLine));
    }
}
