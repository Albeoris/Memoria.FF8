using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record ControlRequest(string Id, string Command, PlayerAction? Action = null, int Frames = 900, string? Path = null, string? Name = null, int? Selection = null, DebugSceneCommand? Debug = null, bool Compact = false, UiControlCommand? Ui = null, BattleControlCommand? Battle = null, DateTimeOffset? ExpiresAt = null);

/// <summary>A local opt-in queue. Producers atomically rename each unique request from .tmp to .json.</summary>
internal sealed class ControlQueue
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, IncludeFields = true, Converters = { new JsonStringEnumConverter() } };
    private readonly string root;
    private readonly Func<ControlRequest, object> dispatch;
    private readonly Dictionary<string, (string Id, Task<object> Completion)> pendingResponses = new(StringComparer.OrdinalIgnoreCase);

    public ControlQueue(string directory, Func<ControlRequest, object> dispatch)
    {
        root = Path.GetFullPath(directory);
        this.dispatch = dispatch;
        foreach (string child in new[] { "requests", "responses", "processed", "captures" })
        {
            Directory.CreateDirectory(Path.Combine(root, child));
        }
        Console.WriteLine($"control-queue={root}");
    }

    public void Poll(Func<ControlRequest, bool>? allowDispatch = null)
    {
        FlushCompletedResponses();

        string? path = Directory.EnumerateFiles(Path.Combine(root, "requests"), "*.json").OrderBy(File.GetLastWriteTimeUtc).ThenBy(path => path, StringComparer.Ordinal).FirstOrDefault();
        if (path is null)
        {
            return;
        }
        string name = Path.GetFileName(path);
        string output = Path.Combine(root, "responses", name);
        if (!File.Exists(output) && !pendingResponses.ContainsKey(output))
        {
            string payload;
            try
            {
                payload = File.ReadAllText(path);
            }
            catch (FileNotFoundException)
            {
                // A producer may withdraw a timed-out request after enumeration.
                return;
            }
            catch (IOException exception) when ((exception.HResult & 0xFFFF) is 32 or 33)
            {
                // The published request remains pending; nothing has been dispatched.
                return;
            }
            string id = Path.GetFileNameWithoutExtension(path);
            object response;
            try
            {
                ControlRequest request = JsonSerializer.Deserialize<ControlRequest>(payload, Options) ?? throw new InvalidDataException("Empty command request.");
                id = request.Id;
                if (request.ExpiresAt is { } expiresAt && expiresAt <= DateTimeOffset.UtcNow)
                {
                    throw new TimeoutException("The control request expired before it could be dispatched.");
                }
                if (allowDispatch?.Invoke(request) == false)
                {
                    throw new InvalidOperationException("A modal operation owns the game. Only observation and recovery controls are available until it finishes.");
                }
                object result = dispatch(request);
                if (result is Task<object> deferred)
                {
                    pendingResponses.Add(output, (id, deferred));
                    ArchiveRequest(path, name);
                    return;
                }
                response = new { Id = id, Ok = true, Result = result };
            }
            catch (Exception exception)
            {
                response = FailureResponse(id, exception);
            }
            PublishResponse(output, response);
        }
        ArchiveRequest(path, name);
    }

    internal void FlushCompletedResponses()
    {
        if (pendingResponses.Count == 0)
        {
            return;
        }

        foreach (var pending in pendingResponses.Where(entry => entry.Value.Completion.IsCompleted).ToArray())
        {
            string pendingOutput = pending.Key;
            var (pendingId, completion) = pending.Value;
            object completedResponse;
            try
            {
                completedResponse = new { Id = pendingId, Ok = true, Result = completion.GetAwaiter().GetResult() };
            }
            catch (Exception exception)
            {
                completedResponse = FailureResponse(pendingId, exception);
            }
            PublishResponse(pendingOutput, completedResponse);
            pendingResponses.Remove(pendingOutput);
        }
    }

    private static object FailureResponse(string id, Exception exception)
    {
        Console.Error.WriteLine(exception);
        return new { Id = id, Ok = false, Error = exception.Message, Type = exception.GetType().Name };
    }

    private static void PublishResponse(string output, object response)
    {
        string temporary = output + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(response, Options));
        File.Move(temporary, output);
    }

    private void ArchiveRequest(string path, string name)
    {
        string archive = Path.Combine(root, "processed", name);
        if (File.Exists(archive))
        {
            archive += ".duplicate-" + Guid.NewGuid().ToString("N");
        }
        try
        {
            File.Move(path, archive);
        }
        catch (FileNotFoundException)
        {
            // A producer may withdraw a timed-out request while its response is being published.
        }
    }
}
