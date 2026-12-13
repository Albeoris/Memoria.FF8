using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class UpdatePauseControlTests : IDisposable
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string directory = Path.Combine(Path.GetTempPath(), "memoria-update-control-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Normal_control_queue_can_cancel_a_successful_update_pause_without_a_launcher_queue()
    {
        using RecreateGame game = CreateGame();
        UpdateSaveHandoff handoff = new(() => { }, path => File.WriteAllText(path, "fixture"));
        Set(game, "updateSave", handoff);
        ControlQueue queue = new(Path.Combine(directory, "control"), request => Invoke(game, "DispatchControl", request)!);
        Set(game, "controls", queue);
        Assert.Null(typeof(RecreateGame).GetField("updateControls", Members)!.GetValue(game));
        handoff.Save(Path.Combine(directory, "continuation.save"), DateTimeOffset.UtcNow.AddMinutes(1));
        WriteRequest("001", "action");
        WriteRequest("002", "cancel-update");

        Assert.True(Poll(game));
        Assert.True(handoff.Paused);
        Assert.False(Response("001").GetProperty("Ok").GetBoolean());
        Assert.True(Poll(game));
        Assert.False(handoff.Paused);
        JsonElement cancellation = Response("002");
        Assert.True(cancellation.GetProperty("Ok").GetBoolean());
        Assert.True(cancellation.GetProperty("Result").GetProperty("Resumed").GetBoolean());
        Assert.False(Poll(game));
        Assert.Equal("fixture", File.ReadAllText(Path.Combine(directory, "continuation.save")));
    }

    [Fact]
    public void Unpaused_host_does_not_dispatch_queued_gameplay_through_the_modal_pump()
    {
        using RecreateGame game = CreateGame();
        ControlQueue queue = new(Path.Combine(directory, "control"), _ => throw new InvalidOperationException("Must not dispatch"));
        Set(game, "controls", queue);
        WriteRequest("001", "action");

        Assert.False(Poll(game));
        Assert.True(File.Exists(Path.Combine(directory, "control", "requests", "001.json")));
        Assert.False(File.Exists(Path.Combine(directory, "control", "responses", "001.json")));
    }

    private RecreateGame CreateGame()
    {
        Directory.CreateDirectory(directory);
        return new RecreateGame(new LaunchOptions { MuteAudio = true, SettingsDirectory = directory, GameDirectory = directory, ControlExclusive = true }, new GameSession(new GameState()));
    }

    private void WriteRequest(string id, string command)
    {
        File.WriteAllText(Path.Combine(directory, "control", "requests", id + ".json"), JsonSerializer.Serialize(new ControlRequest(id, command)));
    }

    private JsonElement Response(string id)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "control", "responses", id + ".json")));
        return document.RootElement.Clone();
    }

    private static bool Poll(RecreateGame game)
    {
        MethodInfo method = typeof(RecreateGame).GetMethod("PollPausedUpdateControls", Members) ?? throw new InvalidOperationException("The paused host must poll its normal recovery queue.");
        return (bool)method.Invoke(game, null)!;
    }

    private static object? Invoke(RecreateGame game, string method, params object[] arguments) => typeof(RecreateGame).GetMethod(method, Members)!.Invoke(game, arguments);
    private static void Set(RecreateGame game, string field, object value) => typeof(RecreateGame).GetField(field, Members)!.SetValue(game, value);

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
