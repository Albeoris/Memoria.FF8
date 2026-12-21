using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace Memoria.FF8.Platform.FieldEditing;

/// <summary>Owns one disposable, isolated game process and its latest presented frames.</summary>
public sealed class FieldEditorPlayHost : IAsyncDisposable
{
    private readonly string directory;
    private readonly FieldEditorFrames frames;
    private readonly Process process;
    private readonly NamedPipeClientStream pipe;
    private readonly StreamWriter writer;
    private readonly StreamReader reader;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim sending = new(1, 1);
    private readonly object frameGate = new();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<FieldEditorResponse>> pending = new();
    private readonly Channel<FieldEditorRequest> controls = Channel.CreateBounded<FieldEditorRequest>(new BoundedChannelOptions(128) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly Task receive;
    private readonly Task pushControls;
    private long nextRequest;
    private int disposing;

    private FieldEditorPlayHost(string directory, FieldEditorFrames frames, Process process, NamedPipeClientStream pipe)
    {
        this.directory = directory;
        this.frames = frames;
        this.process = process;
        this.pipe = pipe;
        writer = new(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        reader = new(pipe, Encoding.UTF8, leaveOpen: true);
        receive = ReceiveAsync();
        pushControls = SendControlsAsync();
    }

    public static Task<FieldEditorPlayHost> StartAsync(FieldEditorPlayStart start, CancellationToken token = default)
    {
        return StartAsync(start, null, token);
    }

    public static async Task<FieldEditorPlayHost> StartAsync(FieldEditorPlayStart start, IProgress<FieldEditorLoadStage>? progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(start);
        string directory = Directory.CreateTempSubdirectory("memoria-field-editor-").FullName;
        string pipeName = "memoria-field-editor-" + Guid.NewGuid().ToString("N");
        string lastError = "";
        FieldEditorSaveException? saveFailure = null;
        FieldEditorFrames? frames = null;
        NamedPipeClientStream? pipe = null;
        Process? process = null;
        try
        {
            ProcessStartInfo launch = PrepareStart(start, directory, pipeName);
            frames = new(directory, create: true);
            pipe = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            progress?.Report(FieldEditorLoadStage.StartingHost);
            process = Process.Start(launch) ?? throw new InvalidOperationException("Could not start the game viewport.");
            process.OutputDataReceived += (_, line) =>
            {
                if (start.SourceStatePath is not null && FieldEditorWire.DecodeSaveFailure(pipeName, line.Data) is { } failure)
                {
                    Volatile.Write(ref saveFailure, failure);
                }
                if (progress is not null && FieldEditorWire.TryDecodeLoadStage(line.Data, out FieldEditorLoadStage stage))
                {
                    progress.Report(stage);
                }
            };
            process.ErrorDataReceived += (_, line) =>
            {
                if (!string.IsNullOrWhiteSpace(line.Data))
                {
                    Volatile.Write(ref lastError, line.Data);
                }
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using CancellationTokenSource startup = CancellationTokenSource.CreateLinkedTokenSource(token);
            startup.CancelAfter(TimeSpan.FromSeconds(45));
            Task connection = pipe.ConnectAsync(startup.Token);
            Task exit = process.WaitForExitAsync(startup.Token);
            if (await Task.WhenAny(connection, exit).ConfigureAwait(false) == exit && process.HasExited)
            {
                await exit.ConfigureAwait(false);
                startup.Cancel();
                if (Volatile.Read(ref saveFailure) is { } failure)
                {
                    throw failure;
                }
                throw new InvalidOperationException($"The game viewport exited while starting ({process.ExitCode}). {Volatile.Read(ref lastError)}");
            }
            await connection.ConfigureAwait(false);
            return new(directory, frames, process, pipe);
        }
        catch
        {
            pipe?.Dispose();
            if (process is not null)
            {
                await StopProcessAsync(process).ConfigureAwait(false);
                process.Dispose();
            }
            frames?.Dispose();
            RemoveSession(directory);
            throw;
        }
    }

    internal static ProcessStartInfo PrepareStart(FieldEditorPlayStart start, string directory, string pipeName)
    {
        string engine = Path.GetFullPath(start.EnginePath);
        string installation = Path.GetFullPath(start.GameDirectory);
        if (!File.Exists(engine) || !Directory.Exists(installation) || start.FieldId is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentException("Select an installed FF8 folder, a packaged game host and a valid field ID.");
        }
        if (start.FieldId is null && start.SourceStatePath is null)
        {
            throw new ArgumentException("Select a field or a standalone save.");
        }
        ProcessStartInfo launch = new(engine)
        {
            WorkingDirectory = start.WorkingDirectory is null ? Path.GetDirectoryName(engine)! : Path.GetFullPath(start.WorkingDirectory),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        Add(start.IsAuthoringPreview ? FieldEditorWire.PreviewSwitch : FieldEditorWire.PlaySwitch, directory);
        Add("--field-editor-pipe", pipeName);
        if (start.SaveMode == FieldEditorSaveMode.FreshFieldEntry)
        {
            launch.ArgumentList.Add("--field-editor-fresh-entry");
        }
        Add("--game-dir", installation);
        string settings = Path.Combine(directory, "settings");
        Directory.CreateDirectory(settings);
        string preferences = Path.Combine(ApplicationPaths.Current.Configuration, "ui-settings.json");
        if (File.Exists(preferences))
        {
            File.Copy(preferences, Path.Combine(settings, "ui-settings.json"));
        }
        Add("--settings-dir", settings);
        Add("--save-state", Path.Combine(directory, "checkpoint.ff8save"));
        Add("--resource-language", start.ResourceLanguage);
        Add("--field-editor-content-language", start.ContentLanguage);
        Add("--model-source-dir", FullPath(start.ModelSourceDirectory));
        Add("--media-tools", FullPath(start.MediaToolsDirectory));
        Add("--graphics-backend", start.GraphicsBackend?.ToString());
        Add("--mods-dir", FullPath(start.ModsDirectory));
        if (start.ModsDirectory is not null)
        {
            launch.ArgumentList.Add("--isolated-mods");
        }
        Add("--field", start.FieldId?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (start.SourceStatePath is { } source)
        {
            string original = Path.GetFullPath(source);
            string baseline = Directory.CreateDirectory(Path.Combine(directory, FieldEditorWire.BaselineDirectoryName)).FullName;
            string copy = Path.Combine(baseline, Path.GetFileName(original));
            try
            {
                File.Copy(original, copy);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new FieldEditorSaveException($"Could not copy the selected save. {exception.Message}", exception);
            }
            Add("--state", copy);
        }
        if (start.TestState is { } state)
        {
            File.WriteAllText(Path.Combine(directory, FieldEditorWire.StartStateName), JsonSerializer.Serialize(state, FieldEditorWire.Json));
        }
        return launch;

        static string? FullPath(string? path) => path is null ? null : Path.GetFullPath(path);

        void Add(string option, string? value)
        {
            if (value is not null)
            {
                launch.ArgumentList.Add(option);
                launch.ArgumentList.Add(value);
            }
        }
    }

    public FieldEditorFrame? ReadFrame(long afterSequence = 0)
    {
        lock (frameGate)
        {
            return Volatile.Read(ref disposing) == 0 ? frames.Read(afterSequence) : null;
        }
    }

    public void SetInput(FieldEditorInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        SendControl("input", input);
    }

    public void SetViewport(int width, int height) => SendControl("viewport", FieldEditorViewport.Fit(width, height));

    /// <summary>Freezes the simulation and captures the scene in the same game-thread update.</summary>
    public async Task<FieldEditorScene> PauseAndInspectAsync(CancellationToken token = default)
    {
        return await RequestAsync<FieldEditorScene>(FieldEditorWire.PauseAndInspect, null, token).ConfigureAwait(false) ?? throw new InvalidDataException("The viewport did not return the paused scene.");
    }

    public Task ResumeAsync(CancellationToken token = default)
    {
        return RequestAsync<bool>(FieldEditorWire.Resume, null, token);
    }

    public async Task<FieldEditorPlayStatus> GetStatusAsync(CancellationToken token = default) => await RequestAsync<FieldEditorPlayStatus>("status", null, token).ConfigureAwait(false) ?? throw new InvalidDataException("The viewport did not return status.");

    public Task<FieldEditorScene?> InspectAsync(CancellationToken token = default) => RequestAsync<FieldEditorScene>("inspect", null, token);

    public Task<FieldEditorPick?> PickAsync(int x, int y, CancellationToken token = default) => RequestAsync<FieldEditorPick>("pick", new FieldEditorPixel(x, y), token);

    public Task<FieldEditorScreenPoint?> ProjectAsync(FieldEditorPoint position, CancellationToken token = default) => RequestAsync<FieldEditorScreenPoint?>("project", position, token);

    public Task<FieldEditorScreenPoint?[]?> ProjectBatchAsync(FieldEditorPoint[] positions, CancellationToken token = default) => RequestAsync<FieldEditorScreenPoint?[]>("project-batch", positions, token);

    /// <summary>Starts again from the isolated baseline and selected test state using the viewport's accepted resources.</summary>
    public Task RestartAsync(FieldEditorTestState? testState = null, CancellationToken token = default) => RequestAsync<bool>("restart", testState, token);

    public Task ApplyPreviewAsync(FieldEditorActorPreview preview, CancellationToken token = default) => RequestAsync<bool>("preview", preview, token);

    public Task PreviewDecorationAsync(FieldEditorDecorationPreview? preview, CancellationToken token = default) => RequestAsync<bool>("preview-decoration", preview, token);

    public Task ClearPreviewAsync(CancellationToken token = default) => RequestAsync<bool>("clear-preview", null, token);

    private void SendControl<T>(string command, T argument)
    {
        if (Volatile.Read(ref disposing) == 0)
        {
            controls.Writer.TryWrite(new(0, command, FieldEditorWire.Encode(argument)));
        }
    }

    private async Task<T?> RequestAsync<T>(string command, object? argument, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposing) != 0, this);
        using CancellationTokenSource requestLifetime = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        requestLifetime.CancelAfter(TimeSpan.FromSeconds(30));
        long id = Interlocked.Increment(ref nextRequest);
        TaskCompletionSource<FieldEditorResponse> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pending.TryAdd(id, reply);
        try
        {
            await SendAsync(new(id, command, FieldEditorWire.Encode(argument)), requestLifetime.Token).ConfigureAwait(false);
            FieldEditorResponse response = await reply.Task.WaitAsync(requestLifetime.Token).ConfigureAwait(false);
            if (response.Error is { } error)
            {
                throw new InvalidOperationException(error);
            }
            return FieldEditorWire.Decode<T>(response.Result);
        }
        finally
        {
            pending.TryRemove(id, out _);
        }
    }

    private async Task SendAsync(FieldEditorRequest request, CancellationToken token)
    {
        await sending.WaitAsync(token).ConfigureAwait(false);
        try
        {
            string message = JsonSerializer.Serialize(request, FieldEditorWire.Json);
            await writer.WriteLineAsync(message.AsMemory(), token).ConfigureAwait(false);
        }
        finally
        {
            sending.Release();
        }
    }

    private async Task SendControlsAsync()
    {
        try
        {
            await foreach (FieldEditorRequest request in controls.Reader.ReadAllAsync(lifetime.Token).ConfigureAwait(false))
            {
                await SendAsync(request, lifetime.Token).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
        {
            lifetime.Cancel();
        }
    }

    private async Task ReceiveAsync()
    {
        try
        {
            while (await reader.ReadLineAsync(lifetime.Token).ConfigureAwait(false) is { } line)
            {
                FieldEditorResponse response = JsonSerializer.Deserialize<FieldEditorResponse>(line, FieldEditorWire.Json) ?? throw new InvalidDataException("Empty viewport response.");
                if (pending.TryGetValue(response.Id, out TaskCompletionSource<FieldEditorResponse>? reply))
                {
                    reply.TrySetResult(response);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException or JsonException)
        {
            foreach (TaskCompletionSource<FieldEditorResponse> reply in pending.Values)
            {
                reply.TrySetException(exception);
            }
        }
        finally
        {
            lifetime.Cancel();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposing, 1) != 0)
        {
            return;
        }
        controls.Writer.TryComplete();
        try
        {
            using CancellationTokenSource grace = new(TimeSpan.FromSeconds(2));
            if (pipe.IsConnected && !lifetime.IsCancellationRequested)
            {
                await SendAsync(new(0, "exit", FieldEditorWire.Encode<object?>(null)), grace.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(grace.Token).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            lifetime.Cancel();
            pipe.Dispose();
            await Task.WhenAll(receive, pushControls).ConfigureAwait(false);
            await StopProcessAsync(process).ConfigureAwait(false);
            process.Dispose();
            reader.Dispose();
            try
            {
                writer.Dispose();
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
            }
            lock (frameGate)
            {
                frames.Dispose();
            }
            RemoveSession(directory);
        }
    }

    internal static async Task StopProcessAsync(Process process)
    {
        if (!process.HasExited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
            }
        }
        await process.WaitForExitAsync().ConfigureAwait(false);
    }

    internal static void RemoveSession(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // The OS or an antivirus may still have the mapping open for a moment.
        }
    }
}
