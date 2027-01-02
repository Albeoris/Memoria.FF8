using System.Diagnostics;
using System.Text.Json;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FF8.Bootstrap;

public static class GraphicsDispatcher
{
    public static string HostExecutable(string dataDirectory, GraphicsBackend backend)
    {
        string name = backend switch
        {
            GraphicsBackend.Direct3D12 => "dx12",
            GraphicsBackend.Vulkan => "vulkan",
            _ => throw new PlatformNotSupportedException($"No game host for {backend}. Try Auto.")
        };
        return Path.Combine(dataDirectory, "Game", name, OperatingSystem.IsWindows() ? "Memoria.FF8.exe" : "Memoria.FF8");
    }

    public static GraphicsBackend RequestedBackend(string[] args)
    {
        string? commandLine = Option(args, "--graphics-backend");
        if (commandLine is not null)
        {
            return GraphicsBackendSelection.Parse(commandLine);
        }
        string? settings = Option(args, "--settings-dir");
        string path = settings is null ? GraphicsBackendPreferences.DefaultPath : Path.Combine(settings, "ui-settings.json");
        return GraphicsBackendPreferences.Read(path);
    }

    public static string? Option(string[] args, string key)
    {
        string? value = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != key)
            {
                continue;
            }
            if (++i == args.Length)
            {
                throw new ArgumentException($"Missing value for {key}.");
            }
            value = args[i];
        }
        return value;
    }

    public static ProcessStartInfo CreateStartInfo(string dataDirectory, GraphicsBackend backend, string[] args)
    {
        ProcessStartInfo start = new(HostExecutable(dataDirectory, backend))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Environment.CurrentDirectory
        };
        foreach (string argument in args)
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment[ApplicationInstallation.DirectoryVariable] = Path.GetFullPath(dataDirectory);
        return start;
    }

    public static async Task<int> RunAsync(string dataDirectory, string[] args, TextWriter output, TextWriter error, CancellationToken token, Func<GraphicsBackend, ProcessStartInfo>? createStart = null, TimeSpan? initializationTimeout = null, Action<BootstrapFailure>? captureFailure = null)
    {
        output = TextWriter.Synchronized(output);
        error = TextWriter.Synchronized(error);
        string launchId = Environment.GetEnvironmentVariable("MEMORIA_FF8_REPORT_LAUNCH_ID") ?? Guid.NewGuid().ToString("N");
        List<GraphicsAttemptEvidence> attempts = [];
        string requestedBackend = "Unavailable: backend selection failed or was not reached.";
        void Report(string summary, Exception? exception = null)
        {
            try
            {
                BootstrapFailure failure = new(launchId, requestedBackend, summary, exception, Array.AsReadOnly(attempts.ToArray()));
                (captureFailure ?? BootstrapFailure.TryPersist)(failure);
            }
            catch
            {
                // Evidence collection must preserve the original host result and exception.
            }
        }
        try
        {
            return await RunDispatchAsync(dataDirectory, args, output, error, token, createStart, initializationTimeout, launchId, attempts, Report, backend => requestedBackend = backend);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Report("Game launch failed: " + exception.Message, exception);
            throw;
        }
    }

    private static async Task<int> RunDispatchAsync(string dataDirectory, string[] args, TextWriter output, TextWriter error, CancellationToken token, Func<GraphicsBackend, ProcessStartInfo>? createStart, TimeSpan? initializationTimeout, string launchId, List<GraphicsAttemptEvidence> attempts, Action<string, Exception?> report, Action<string> selectedBackend)
    {
        string[] current = args;
        while (true)
        {
            DispatchResult result = await RunSessionAsync(dataDirectory, current, output, error, token, createStart, initializationTimeout, launchId, attempts, report, selectedBackend);
            if (result.RestartArguments is null)
            {
                return result.ExitCode;
            }
            string statePath = Option(result.RestartArguments, "--state")!;
            using (FileStream state = File.OpenRead(statePath))
            {
                string sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(state)).ToLowerInvariant();
                await output.WriteLineAsync("Graphics restart recovery: " + JsonSerializer.Serialize(new { statePath, sha256 }));
            }
            await output.WriteLineAsync("Graphics restart: resuming the preserved standalone game in a new host.");
            current = result.RestartArguments;
        }
    }

    private static async Task<DispatchResult> RunSessionAsync(string dataDirectory, string[] args, TextWriter output, TextWriter error, CancellationToken token, Func<GraphicsBackend, ProcessStartInfo>? createStart, TimeSpan? initializationTimeout, string launchId, List<GraphicsAttemptEvidence> attempts, Action<string, Exception?> report, Action<string> selectedBackend)
    {
        GraphicsBackend requested = RequestedBackend(args);
        selectedBackend(requested.ToString());
        IReadOnlyList<GraphicsBackend> order = GraphicsBackendSelection.InitializationOrder(requested, HostPlatforms.Current);
        ApplicationPaths paths = ApplicationPaths.Current;
        string diagnostics = Environment.GetEnvironmentVariable("MEMORIA_FF8_HOST_DIAGNOSTICS_DIRECTORY") ?? (paths.RecompLauncherData is not null ? paths.Logs : Path.Combine(paths.Logs, "graphics", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(diagnostics);
        bool graphical = !args.Contains("--validate", StringComparer.Ordinal) && !(args.FirstOrDefault() is "--probe-steam-achievements" or "--import-save" or "--export-save" or "--headless-play" or "--headless-control" or "--auto-play" or "--menu-preview" or "--battle-preview" or FieldEditorWire.SaveCatalogSwitch);
        Exception? lastException = null;
        foreach (GraphicsBackend backend in order)
        {
            token.ThrowIfCancellationRequested();
            string attempt = Path.Combine(diagnostics, backend + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(attempt);
            string readyPath = Path.Combine(attempt, "ready.json");
            string failurePath = Path.Combine(attempt, "failure.json");
            string restartPath = Path.Combine(attempt, "restart.json");
            string restartToken = Guid.NewGuid().ToString("N");
            string successorDirectory = Path.Combine(attempt, "successors");
            Directory.CreateDirectory(successorDirectory);
            string successorToken = Guid.NewGuid().ToString("N");
            ProcessStartInfo start = createStart?.Invoke(backend) ?? CreateStartInfo(dataDirectory, backend, args);
            start.Environment[ApplicationInstallation.DirectoryVariable] = Path.GetFullPath(dataDirectory);
            start.Environment["MEMORIA_FF8_REPORT_LAUNCH_ID"] = launchId;
            start.Environment["MEMORIA_FF8_HOST_READY_FILE"] = readyPath;
            start.Environment["MEMORIA_FF8_HOST_FAILURE_FILE"] = failurePath;
            start.Environment["MEMORIA_FF8_REQUESTED_GRAPHICS_BACKEND"] = requested.ToString();
            start.Environment["MEMORIA_GRAPHICS_RESTART_REQUEST"] = restartPath;
            start.Environment["MEMORIA_GRAPHICS_RESTART_TOKEN"] = restartToken;
            start.Environment[GraphicsHostSuccessor.DirectoryVariable] = successorDirectory;
            start.Environment[GraphicsHostSuccessor.TokenVariable] = successorToken;
            bool unixSession = !OperatingSystem.IsWindows() && createStart is null;
            if (unixSession)
            {
                start = UnixHostProcess.Wrap(start);
            }
            await error.WriteLineAsync($"Graphics initialization: requested={requested} attempt={backend}; diagnostics={attempt}");
            bool ready = false;
            bool initializationFailure = false;
            bool setupHandled = false;
            bool cancelled = false;
            int exitCode = 1;
            int finalProcessId = 0;
            string? failure = null;
            Exception? originalException = null;
            using TextWriter stdout = TextWriter.Synchronized(new StreamWriter(Path.Combine(attempt, "stdout.log")) { AutoFlush = true });
            using TextWriter stderr = TextWriter.Synchronized(new StreamWriter(Path.Combine(attempt, "stderr.log")) { AutoFlush = true });
            using Process process = new() { StartInfo = start };
            Task? outputPump = null;
            Task? errorPump = null;
            IDisposable? owner = null;
            bool started = false;
            try
            {
                if (!process.Start())
                {
                    throw new IOException("The game host did not start.");
                }
                started = true;
                owner = OwnedChildProcess.Attach(process, unixSession);
                outputPump = CopyAsync(process.StandardOutput, stdout, output);
                errorPump = CopyAsync(process.StandardError, stderr, error);
                Task exited = process.WaitForExitAsync(CancellationToken.None);
                Stopwatch timer = Stopwatch.StartNew();
                while (graphical && !ready && !exited.IsCompleted)
                {
                    token.ThrowIfCancellationRequested();
                    ready = ReadReady(readyPath, process.Id, backend);
                    if (ready)
                    {
                        break;
                    }
                    if (timer.Elapsed > (initializationTimeout ?? TimeSpan.FromSeconds(90)))
                    {
                        throw new TimeoutException($"{backend} did not complete graphics initialization and first presentation.");
                    }
                    await Task.Delay(50, token);
                }
                ready |= graphical && ReadReady(readyPath, process.Id, backend);
                if (ready)
                {
                    await output.WriteLineAsync($"Graphics ready: requested={requested} actual={backend}");
                    // After readiness this is a running game. Its exit must never trigger a fallback/restart.
                }
                GraphicsHostSuccessor.HostExit completed = await GraphicsHostSuccessor.WaitAsync(process, successorDirectory, successorToken, stdout, stderr, output, error, token);
                finalProcessId = completed.ProcessId;
                exitCode = completed.ExitCode;
                if (graphical && !ready)
                {
                    (initializationFailure, setupHandled) = ReadStartupFailure(failurePath, process.Id, backend);
                    setupHandled = setupHandled && exitCode == 0 && !initializationFailure;
                    if (!setupHandled)
                    {
                        failure = $"{backend} exited before graphics readiness (exit {exitCode}).";
                        if (exitCode == 0)
                        {
                            exitCode = 1;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                exitCode = 130;
                failure = "Game launch cancelled.";
            }
            catch (Exception exception)
            {
                failure = exception.Message;
                originalException = exception;
                lastException = exception;
                initializationFailure = !started;
            }
            finally
            {
                owner?.Dispose();
                if (started && !process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                }
                if (outputPump is not null && errorPump is not null)
                {
                    await Task.WhenAll(outputPump, errorPump).WaitAsync(TimeSpan.FromSeconds(10));
                }
            }
            await File.WriteAllTextAsync(Path.Combine(attempt, "result.json"), JsonSerializer.Serialize(new { schemaVersion = 1, requested = requested.ToString(), actual = backend.ToString(), ready, exitCode, finalProcessId, initializationFailure, cancelled, failure }, new JsonSerializerOptions { WriteIndented = true }));
            if (cancelled)
            {
                throw new OperationCanceledException(token);
            }
            attempts.Add(new(backend.ToString(), ready, exitCode, initializationFailure, failure, originalException is null ? null : ErrorIncident.Capture(originalException, "Graphics host attempt").Exception, ReadReceipt(readyPath), ReadReceipt(failurePath), Array.AsReadOnly(new[] { Path.Combine(attempt, "stdout.log"), Path.Combine(attempt, "stderr.log"), Path.Combine(attempt, "result.json"), readyPath, failurePath }.Where(File.Exists).ToArray())));
            if (ready || !graphical || setupHandled)
            {
                string[]? restartArguments = ready && exitCode == 0 ? GraphicsRestart.ReadArguments(restartPath, restartToken, finalProcessId, args) : null;
                if (graphical && exitCode != 0)
                {
                    report($"{backend} host terminated after graphics readiness (exit {exitCode}).", originalException);
                }
                return new DispatchResult(exitCode, restartArguments);
            }
            await error.WriteLineAsync($"Host startup failed: {failure} Diagnostics: {attempt}");
            if (requested != GraphicsBackend.Auto || !initializationFailure)
            {
                if (initializationFailure)
                {
                    await error.WriteLineAsync("Try Auto to let the next launch choose a supported backend.");
                }
                report(failure ?? "Graphics host startup failed.", originalException);
                return new DispatchResult(exitCode, null);
            }
        }
        await error.WriteLineAsync("No graphics host initialized. Update your GPU driver or inspect the recorded diagnostics.");
        report("No graphics host initialized.", lastException);
        return new DispatchResult(1, null);
    }

    private static StreamReader OpenReceipt(string path)
    {
        // On Windows a renamed receipt is visible before the publisher closes its rename handle.
        return new StreamReader(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete));
    }

    private static string? ReadReceipt(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }
            using StreamReader reader = OpenReceipt(path);
            char[] buffer = new char[16385];
            int length = reader.ReadBlock(buffer, 0, buffer.Length);
            return length > 16384 ? new string(buffer, 0, 16384) + "\n[Receipt truncated at 16384 characters.]" : new string(buffer, 0, length);
        }
        catch (Exception exception)
        {
            return "Receipt unavailable: " + exception.GetType().Name;
        }
    }

    private sealed record DispatchResult(int ExitCode, string[]? RestartArguments);

    private static bool ReadReady(string path, int processId, GraphicsBackend backend)
    {
        if (!File.Exists(path))
        {
            return false;
        }
        using StreamReader reader = OpenReceipt(path);
        using JsonDocument document = JsonDocument.Parse(reader.ReadToEnd());
        JsonElement root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1 || root.GetProperty("processId").GetInt32() != processId || root.GetProperty("backend").GetString() != backend.ToString())
        {
            throw new InvalidDataException("Game host returned a readiness receipt for the wrong process or backend.");
        }
        return true;
    }

    private static (bool GraphicsInitialization, bool SetupHandled) ReadStartupFailure(string path, int processId, GraphicsBackend backend)
    {
        if (!File.Exists(path))
        {
            return default;
        }
        using StreamReader reader = OpenReceipt(path);
        using JsonDocument document = JsonDocument.Parse(reader.ReadToEnd());
        JsonElement root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1 || root.GetProperty("processId").GetInt32() != processId || root.GetProperty("backend").GetString() != backend.ToString())
        {
            return default;
        }
        return (root.GetProperty("graphicsInitialization").GetBoolean(), root.TryGetProperty("setupHandled", out JsonElement handled) && handled.ValueKind == JsonValueKind.True);
    }

    private static async Task CopyAsync(StreamReader source, TextWriter log, TextWriter console)
    {
        while (await source.ReadLineAsync() is string line)
        {
            await log.WriteLineAsync(line);
            await console.WriteLineAsync(line);
        }
    }
}
