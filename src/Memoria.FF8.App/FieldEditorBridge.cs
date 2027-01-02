using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Platform.FieldEditing;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed class FieldEditorBridge : IDisposable
{
    private readonly string pipeName;
    private readonly FieldEditorFrames frames;
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentQueue<FieldEditorRequest> requests = new();
    private readonly ConcurrentQueue<FieldEditorResponse> responses = new();
    private readonly SemaphoreSlim replyAvailable = new(0);
    private readonly LinkedList<FieldEditorInput> inputs = new();
    private readonly object inputLock = new();
    private NamedPipeServerStream? pipe;
    private Task? worker;
    private FieldEditorInput input = FieldEditorInput.Unfocused;
    private KeyboardState keyboard;
    private MouseState mouse;
    private FieldEditorViewport viewport;
    private bool issuedViewport;
    private volatile bool disconnected;
    private FieldEditorLoadStage loadStage;

    internal FieldEditorBridge(FieldEditorStartup startup)
    {
        pipeName = startup.PipeName;
        Directory = startup.Directory;
        TestState = startup.TestState;
        IsAuthoringPreview = startup.IsAuthoringPreview;
        ContentLanguage = startup.ContentLanguage;
        frames = new(Directory, create: false);
    }

    internal string Directory { get; }
    internal bool IsAuthoringPreview { get; }
    internal string? ContentLanguage { get; }
    internal FieldEditorTestState? TestState { get; set; }
    internal SceneEventState? StartupScene { get; set; }
    internal bool Focused => input.Focused && !Paused;
    internal bool Paused { get; private set; }
    internal bool ShouldExit { get; private set; }
    internal FieldEditorViewport Viewport { get; private set; } = new(1024, 768);
    internal KeyboardState ReadKeyboard() => keyboard;
    internal MouseState ReadMouse() => mouse;

    internal void ReportLoadStage(FieldEditorLoadStage stage)
    {
        if (stage > loadStage)
        {
            loadStage = stage;
            Console.WriteLine(FieldEditorWire.EncodeLoadStage(stage));
        }
    }

    internal string? BeginInputFrame(Func<FieldEditorRequest, object?> command)
    {
        lock (inputLock)
        {
            if (issuedViewport)
            {
                Viewport = viewport;
            }
            if (inputs.First is { } first)
            {
                input = first.Value;
                inputs.RemoveFirst();
                keyboard = new KeyboardState(input.Keys.Select(ParseKey).Where(key => key != Keys.None).Distinct().ToArray());
                mouse = new MouseState(input.MouseX, input.MouseY, input.Wheel, Pressed(input.LeftButton), Pressed(input.MiddleButton), Pressed(input.RightButton), ButtonState.Released, ButtonState.Released);
            }
        }
        ShouldExit |= disconnected;
        for (int count = 0; count < 8 && requests.TryDequeue(out FieldEditorRequest? request); count++)
        {
            if (request.Command == "exit")
            {
                ShouldExit = true;
                continue;
            }
            try
            {
                object? result = Dispatch(request, command);
                Complete(new(request.Id, FieldEditorWire.Encode(result)));
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException or InvalidOperationException or NotSupportedException or JsonException)
            {
                Complete(new(request.Id, FieldEditorWire.Encode<object?>(null), exception.Message));
            }
        }
        string? text = Focused ? input.Text : null;
        if (input.Text is not null)
        {
            input = input with { Text = null };
        }
        return text;
    }

    private object? Dispatch(FieldEditorRequest request, Func<FieldEditorRequest, object?> command)
    {
        switch (request.Command)
        {
            case FieldEditorWire.PauseAndInspect:
                bool previous = Paused;
                Paused = true;
                try
                {
                    return command(request with { Command = "inspect" }) as FieldEditorScene ?? throw new InvalidOperationException("The field is no longer available for inspection.");
                }
                catch
                {
                    Paused = previous;
                    throw;
                }
            case FieldEditorWire.Resume:
                Paused = false;
                return true;
            default:
                return command(request);
        }
    }

    internal void Publish(int width, int height, byte[] rgba)
    {
        frames.Publish(width, height, rgba);
        if (worker is null)
        {
            pipe = new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            worker = ServeAsync(pipe, stop.Token);
        }
    }

    private static Keys ParseKey(string key) => Enum.TryParse(key, ignoreCase: true, out Keys parsed) && Enum.IsDefined(parsed) ? parsed : Keys.None;

    private static ButtonState Pressed(bool value) => value ? ButtonState.Pressed : ButtonState.Released;

    private static bool SameHeldButtons(FieldEditorInput left, FieldEditorInput right) => left.Text is null && right.Text is null && left.Focused == right.Focused && left.Keys.AsSpan().SequenceEqual(right.Keys) && left.Wheel == right.Wheel && left.LeftButton == right.LeftButton && left.RightButton == right.RightButton && left.MiddleButton == right.MiddleButton;

    private void Receive(FieldEditorRequest request)
    {
        lock (inputLock)
        {
            switch (request.Command)
            {
                case "input":
                    FieldEditorInput next = FieldEditorWire.Decode<FieldEditorInput>(request.Argument) ?? FieldEditorInput.Unfocused;
                    if (next.Keys is null || next.Keys.Length > 64 || next.Text?.Length > 256)
                    {
                        throw new InvalidDataException("Invalid editor input sample.");
                    }
                    if (inputs.Last is { } last && SameHeldButtons(last.Value, next))
                    {
                        last.Value = next;
                    }
                    else
                    {
                        if (inputs.Count >= 64 || !next.Focused)
                        {
                            inputs.Clear();
                        }
                        inputs.AddLast(next);
                    }
                    break;
                case "viewport":
                    FieldEditorViewport size = FieldEditorWire.Decode<FieldEditorViewport>(request.Argument);
                    viewport = FieldEditorViewport.Fit(size.Width, size.Height);
                    issuedViewport = true;
                    break;
                default:
                    if (requests.Count >= 64)
                    {
                        Complete(new(request.Id, FieldEditorWire.Encode<object?>(null), "Too many concurrent editor commands."));
                    }
                    else
                    {
                        requests.Enqueue(request);
                    }
                    break;
            }
        }
    }

    private void Complete(FieldEditorResponse response)
    {
        if (response.Id != 0)
        {
            responses.Enqueue(response);
            replyAvailable.Release();
        }
    }

    private async Task ServeAsync(NamedPipeServerStream connection, CancellationToken token)
    {
        try
        {
            await connection.WaitForConnectionAsync(token).ConfigureAwait(false);
            using StreamReader reader = new(connection, Encoding.UTF8, leaveOpen: true);
            using StreamWriter writer = new(connection, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using CancellationTokenSource connected = CancellationTokenSource.CreateLinkedTokenSource(token);
            Task write = WriteResponsesAsync(writer, connected.Token);
            try
            {
                while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
                {
                    FieldEditorRequest request = JsonSerializer.Deserialize<FieldEditorRequest>(line, FieldEditorWire.Json) ?? throw new InvalidDataException("Empty field editor request.");
                    Receive(request);
                }
            }
            finally
            {
                connected.Cancel();
                await write.ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException or JsonException)
        {
            if (!token.IsCancellationRequested && exception is not OperationCanceledException)
            {
                Console.Error.WriteLine(exception.Message);
            }
        }
        finally
        {
            disconnected = true;
        }
    }

    private async Task WriteResponsesAsync(StreamWriter writer, CancellationToken token)
    {
        while (true)
        {
            await replyAvailable.WaitAsync(token).ConfigureAwait(false);
            while (responses.TryDequeue(out FieldEditorResponse? response))
            {
                string message = JsonSerializer.Serialize(response, FieldEditorWire.Json);
                await writer.WriteLineAsync(message.AsMemory(), token).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        pipe?.Dispose();
        worker?.GetAwaiter().GetResult();
        replyAvailable.Dispose();
        frames.Dispose();
        stop.Dispose();
    }
}
