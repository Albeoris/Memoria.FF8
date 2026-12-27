using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[CollectionDefinition("World handoff environment", DisableParallelization = true)]
public sealed class WorldHandoffEnvironmentCollection;

[Collection("World handoff environment")]
public sealed class WorldProcessHandoffTests
{
    [Fact]
    public async Task Source_requires_versioned_readiness_and_visible_cover_before_shutting_down()
    {
        using PipePair pipes = await PipePair.ConnectAsync();
        WorldHandoffProtocol source = new(pipes.Server, Task.CompletedTask, pipes.Cancellation.Token);
        Task ready = source.WaitForReadyAsync();
        int shutdowns = 0;

        Assert.Throws<InvalidOperationException>(source.RequestCover);
        Assert.Throws<InvalidOperationException>(() => source.Commit(() => shutdowns++));
        Assert.False(source.Committed);
        Assert.False(ready.IsCompleted);
        pipes.Client.WriteByte(WorldHandoffProtocol.ReadyMarker);
        await ready.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        source.RequestCover();
        Assert.Equal(WorldHandoffProtocol.RequestCoverMarker, await ReadMarkerAsync(pipes.Client, pipes));
        Assert.Throws<InvalidOperationException>(() => source.Commit(() => shutdowns++));
        Assert.Equal(0, shutdowns);
        pipes.Client.WriteByte(WorldHandoffProtocol.CoveredMarker);
        await WaitUntilAsync(() => source.IsCovered);

        byte[] commit = new byte[1];
        Task read = pipes.Client.ReadExactlyAsync(commit, pipes.Cancellation.Token).AsTask();
        source.Commit(() =>
        {
            Assert.False(read.IsCompleted);
            shutdowns++;
        });
        await read.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(WorldHandoffProtocol.CommitMarker, commit[0]);
        Assert.True(source.Committed);
        Assert.Throws<InvalidOperationException>(() => source.Commit(() => shutdowns++));
        Assert.Equal(1, shutdowns);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(WorldHandoffProtocol.RequestCoverMarker)]
    [InlineData(WorldHandoffProtocol.CoveredMarker)]
    public async Task Unversioned_or_unexpected_readiness_cannot_prepare_source(int marker)
    {
        using PipePair pipes = await PipePair.ConnectAsync();
        WorldHandoffProtocol source = new(pipes.Server, Task.CompletedTask, pipes.Cancellation.Token);
        Task ready = source.WaitForReadyAsync();
        pipes.Client.WriteByte((byte)marker);

        await Assert.ThrowsAsync<IOException>(() => ready.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Throws<IOException>(source.ThrowIfFailed);
        Assert.False(source.DestinationReady);
        Assert.Throws<InvalidOperationException>(source.RequestCover);
        Assert.False(source.Committed);
    }

    [Fact]
    public async Task Destination_disconnect_before_readiness_reports_the_failed_phase()
    {
        using PipePair pipes = await PipePair.ConnectAsync();
        WorldHandoffProtocol source = new(pipes.Server, Task.CompletedTask, pipes.Cancellation.Token);
        Task ready = source.WaitForReadyAsync();
        pipes.Client.Dispose();

        EndOfStreamException failure = await Assert.ThrowsAsync<EndOfStreamException>(() => ready.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Contains("did not acknowledge readiness", failure.Message);
        Assert.False(source.DestinationReady);
        Assert.False(source.Committed);
    }

    [Fact]
    public async Task Destination_reveal_failure_keeps_source_uncommitted()
    {
        using PipePair pipes = await PipePair.ConnectAsync();
        WorldHandoffProtocol source = new(pipes.Server, Task.CompletedTask, pipes.Cancellation.Token);
        Task ready = source.WaitForReadyAsync();
        pipes.Client.WriteByte(WorldHandoffProtocol.ReadyMarker);
        await ready.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        source.RequestCover();
        Assert.Equal(WorldHandoffProtocol.RequestCoverMarker, await ReadMarkerAsync(pipes.Client, pipes));
        pipes.Client.Dispose();

        Assert.IsType<EndOfStreamException>(await WaitForFailureAsync(source));
        Assert.False(source.IsCovered);
        Assert.False(source.Committed);
        Assert.Throws<InvalidOperationException>(() => source.Commit(() => throw new Exception("The source must keep its platform session.")));
    }

    [Fact]
    public async Task Failure_after_cover_leaves_source_uncommitted_and_destination_cannot_activate()
    {
        using PipePair pipes = await PipePair.ConnectAsync();
        TaskCompletionSource peerExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WorldHandoffProtocol source = new(pipes.Server, Task.CompletedTask, pipes.Cancellation.Token);
        WorldHandoffProtocol destination = new(pipes.Client, peerExited.Task, pipes.Cancellation.Token);
        Task ready = source.WaitForReadyAsync();
        destination.AcknowledgeReady();
        await ready.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        source.RequestCover();
        await WaitUntilAsync(() => destination.CoverRequestReceived);
        destination.AcknowledgeCover();
        await WaitUntilAsync(() => source.IsCovered);
        InvalidOperationException failure = new("Cancelled before final commit");

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => source.Commit(() => throw failure)));
        Assert.False(source.Committed);
        pipes.Server.Dispose();
        peerExited.SetResult();
        Assert.IsType<EndOfStreamException>(await WaitForFailureAsync(destination));
        Assert.False(destination.CanActivate);
    }

    [Fact]
    public async Task Destination_needs_cover_commit_and_predecessor_exit_before_activation()
    {
        using PipePair pipes = await PipePair.ConnectAsync();
        TaskCompletionSource peerExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WorldHandoffProtocol destination = new(pipes.Client, peerExited.Task, pipes.Cancellation.Token);
        destination.AcknowledgeReady();
        destination.AcknowledgeReady();
        Assert.Equal(WorldHandoffProtocol.ReadyMarker, await ReadMarkerAsync(pipes.Server, pipes));
        Assert.False(destination.CanActivate);
        Assert.Throws<InvalidOperationException>(destination.AcknowledgeCover);

        pipes.Server.WriteByte(WorldHandoffProtocol.RequestCoverMarker);
        await WaitUntilAsync(() => destination.CoverRequestReceived);
        destination.AcknowledgeCover();
        destination.AcknowledgeCover();
        Assert.Equal(WorldHandoffProtocol.CoveredMarker, await ReadMarkerAsync(pipes.Server, pipes));
        Assert.False(destination.CanActivate);
        pipes.Server.WriteByte(WorldHandoffProtocol.CommitMarker);
        Assert.False(destination.CanActivate);
        destination.ThrowIfFailed();

        peerExited.SetResult();
        await WaitUntilAsync(() => destination.CanActivate);
        destination.ThrowIfFailed();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(WorldHandoffProtocol.ReadyMarker)]
    [InlineData(WorldHandoffProtocol.CommitMarker)]
    public async Task Unexpected_cover_request_never_unblocks_destination(int marker)
    {
        using PipePair pipes = await PipePair.ConnectAsync();
        WorldHandoffProtocol destination = new(pipes.Client, Task.CompletedTask, pipes.Cancellation.Token);
        destination.AcknowledgeReady();
        _ = await ReadMarkerAsync(pipes.Server, pipes);
        pipes.Server.WriteByte((byte)marker);

        Assert.IsType<IOException>(await WaitForFailureAsync(destination));
        Assert.False(destination.CoverRequestReceived);
        Assert.False(destination.CanActivate);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(WorldHandoffProtocol.ReadyMarker)]
    [InlineData(WorldHandoffProtocol.CommitMarker)]
    public async Task Unexpected_cover_acknowledgement_keeps_source_reversible(int marker)
    {
        using PipePair pipes = await PipePair.ConnectAsync();
        WorldHandoffProtocol source = new(pipes.Server, Task.CompletedTask, pipes.Cancellation.Token);
        Task ready = source.WaitForReadyAsync();
        pipes.Client.WriteByte(WorldHandoffProtocol.ReadyMarker);
        await ready.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        source.RequestCover();
        _ = await ReadMarkerAsync(pipes.Client, pipes);
        pipes.Client.WriteByte((byte)marker);

        Assert.IsType<IOException>(await WaitForFailureAsync(source));
        Assert.False(source.Committed);
        Assert.False(source.IsCovered);
    }

    [Fact]
    public async Task Cancellation_interrupts_wait_for_predecessor_exit()
    {
        using PipePair pipes = await PipePair.ConnectAsync();
        TaskCompletionSource peerExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WorldHandoffProtocol destination = new(pipes.Client, peerExited.Task, pipes.Cancellation.Token);
        destination.AcknowledgeReady();
        _ = await ReadMarkerAsync(pipes.Server, pipes);
        pipes.Server.WriteByte(WorldHandoffProtocol.RequestCoverMarker);
        await WaitUntilAsync(() => destination.CoverRequestReceived);
        destination.AcknowledgeCover();
        _ = await ReadMarkerAsync(pipes.Server, pipes);
        pipes.Server.WriteByte(WorldHandoffProtocol.CommitMarker);

        pipes.Cancellation.Cancel();

        Assert.IsAssignableFrom<OperationCanceledException>(await WaitForFailureAsync(destination));
        Assert.False(destination.CanActivate);
    }

    private static async Task<byte> ReadMarkerAsync(PipeStream pipe, PipePair pair)
    {
        byte[] message = new byte[1];
        await pipe.ReadExactlyAsync(message, pair.Cancellation.Token);
        return message[0];
    }

    [Fact]
    public void ReturningToFf9KeepsTheOriginalOutputAndProtectsTheResumeFile()
    {
        Ff9Command command = Ff9Command.Parse(["--game-dir", ".", "--resume", "source.ffsave", "--output", "next.ffsave", "--achievements-local-only"], false);
        CombinedSessionSave saved = new() { ActiveGame = SessionGame.Ff7, Ff7 = CrossoverSaveAdapterTests.Ff7Fixture(), Ff9Payload = [9] };
        LaunchOptions seventh = Prepare(command.Options, saved);
        LaunchOptions returned = Prepare(seventh, saved with { ActiveGame = SessionGame.Ff9 });
        Assert.True(returned.AchievementsLocalOnly);
        Assert.Equal(Path.GetFullPath("source.ffsave"), returned.Ff9ResumePath);
        using Ff9GameStart start = Ff9Command.CreateStart(returned);
        Assert.Equal(Path.GetFullPath("next.ffsave"), start.SavePath);
        Assert.Throws<ArgumentException>(() => Ff9Command.CreateStart(returned with { Ff9SavePath = Path.GetFullPath("source.ffsave") }));

        static LaunchOptions Prepare(LaunchOptions options, CombinedSessionSave target)
        {
            LaunchOptions? next = null;
            Assert.Throws<OperationCanceledException>(() => WorldProcessHandoff.Start(options, target, WindowState(), process =>
            {
                next = WorldProcessHandoff.ReadLaunchSpecification(process.ArgumentList[^1]).Options;
                throw new OperationCanceledException();
            }));
            return Assert.IsType<LaunchOptions>(next);
        }
    }

    [Fact]
    public void Launch_specification_roundtrip_preserves_options_defaults_and_window_placement()
    {
        LaunchOptions options = new()
        {
            GameDirectory = Path.Combine(Path.GetTempPath(), "game resources"),
            Ff7GameDirectory = Path.Combine(Path.GetTempPath(), "other game resources"),
            StatePath = Path.Combine(Path.GetTempPath(), "world transfer", "destination.ffsave"),
            CrossoverStatePath = Path.Combine(Path.GetTempPath(), "world transfer", "destination.ffsave"),
            SettingsDirectory = Path.Combine(Path.GetTempPath(), "shared settings"),
            MuteAudio = true,
            AchievementsLocalOnly = true,
            RequestedGraphicsBackend = GraphicsBackend.Vulkan,
            Width = 1600,
            Height = 900,
            ResolutionSpecified = true
        };
        WindowTransferRectangle bounds = new(-1600, 40, 1600, 900);
        WindowTransferPlacement placement = new(new(-1400, 80, 1280, 720), true, 2, 3, 4, 5, 6);
        WindowTransferState window = new(true, bounds, placement, placement with { Maximized = false }, 1600, 900, 1600, 900);
        WorldLaunchSpecification specification = new(WorldLaunchSpecification.CurrentVersion, "unique-transfer-pipe", 1234, 5678, options, window);

        string json = JsonSerializer.Serialize(specification);
        WorldLaunchSpecification restored = JsonSerializer.Deserialize<WorldLaunchSpecification>(json)!;

        Assert.Equal(specification.Version, restored.Version);
        Assert.Equal(specification.Pipe, restored.Pipe);
        Assert.Equal(specification.ParentProcess, restored.ParentProcess);
        Assert.Equal(specification.ParentStarted, restored.ParentStarted);
        Assert.Equal(window, restored.Window);
        Assert.Equal(JsonSerializer.Serialize(options), JsonSerializer.Serialize(restored.Options));
        Assert.Equal(options.RequestedGraphicsBackend, restored.Options.RequestedGraphicsBackend);
        Assert.Equal(new GlobalSettingsPaths(isolatedDirectory: options.SettingsDirectory).UiPreferencesPath, new GlobalSettingsPaths(isolatedDirectory: restored.Options.SettingsDirectory).UiPreferencesPath);
        Assert.True(restored.Options.ResolutionSpecified);
        Assert.Equal((1600, 900), (restored.Options.Width, restored.Options.Height));
        Assert.Equal(options.InitialState.Scene, restored.Options.InitialState.Scene);
        Assert.Equal(options.InitialState.FieldId, restored.Options.InitialState.FieldId);
    }

    [Fact]
    public void Launch_arguments_preserve_literal_specification_and_clear_predecessor_environment()
    {
        string[] cleared = ["SteamAppId", "SteamGameId", "SteamOverlayGameId", "MEMORIA_FF8_HOST_FAILURE_FILE", "MEMORIA_FF8_HOST_READY_FILE"];
        const string inherited = "MEMORIA_WORLD_HANDOFF_TEST_PRESERVED";
        Dictionary<string, string?> previous = cleared.Append(inherited).ToDictionary(key => key, Environment.GetEnvironmentVariable);
        string specification = Path.Combine(Path.GetTempPath(), "world transfer", "quoted \" specification.json");
        try
        {
            foreach (string key in cleared)
            {
                Environment.SetEnvironmentVariable(key, "previous host");
            }
            Environment.SetEnvironmentVariable(inherited, "preserved value");

            ProcessStartInfo start = WorldProcessHandoff.CreateStartInfo(specification);

            Assert.False(start.UseShellExecute);
            Assert.Equal(Environment.ProcessPath, start.FileName);
            Assert.Equal(AppContext.BaseDirectory, start.WorkingDirectory);
            Assert.Equal("--world-handoff", start.ArgumentList[^2]);
            Assert.Equal(specification, start.ArgumentList[^1]);
            Assert.All(cleared, key => Assert.False(start.Environment.ContainsKey(key)));
            Assert.Equal("preserved value", start.Environment[inherited]);
        }
        finally
        {
            foreach ((string key, string? value) in previous)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    [Fact]
    public void Missing_destination_host_is_reported_as_a_recoverable_transfer_error()
    {
        string missingHost = Path.Combine(Path.GetTempPath(), "memoria-missing-host-" + Guid.NewGuid().ToString("N"), "Memoria.FF8.exe");
        ProcessStartInfo start = new(missingHost) { UseShellExecute = false };
        IOException error = Assert.Throws<IOException>(() => WorldProcessHandoff.StartDestinationProcess(start));
        Assert.IsType<System.ComponentModel.Win32Exception>(error.InnerException);
        Assert.StartsWith("Could not start the destination game host.", error.Message);
    }

    [Fact]
    public void Incompatible_launch_specification_is_rejected_before_opening_its_pipe()
    {
        string path = Path.GetTempFileName();
        try
        {
            WorldLaunchSpecification old = new(1, "unused", -1, 0, new(), WindowState());
            File.WriteAllText(path, JsonSerializer.Serialize(old));
            Assert.Throws<NotSupportedException>(() => WorldProcessHandoff.Connect(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Failure_after_writing_the_destination_removes_the_prepared_package(bool openFf8Title)
    {
        string? stagedDirectory = null;
        CombinedSessionSave destination = new() { ActiveGame = SessionGame.Ff7, Ff7 = CrossoverSaveAdapterTests.Ff7Fixture() };
        IOException expected = new("Injected failure after preparing the destination");
        IOException error = Assert.Throws<IOException>(() => WorldProcessHandoff.Start(new(), destination, WindowState(), start =>
        {
            string specificationPath = start.ArgumentList[^1];
            stagedDirectory = Path.GetDirectoryName(specificationPath)!;
            WorldLaunchSpecification specification = WorldProcessHandoff.ReadLaunchSpecification(specificationPath);
            Assert.Equal(openFf8Title, specification.OpenFf8Title);
            Assert.True(File.Exists(specification.Options.StatePath));
            Assert.True(Directory.Exists(stagedDirectory));
            throw expected;
        }, openFf8Title: openFf8Title));

        Assert.Same(expected, error);
        Assert.NotNull(stagedDirectory);
        Assert.False(Directory.Exists(stagedDirectory));
    }

    private static WindowTransferState WindowState()
    {
        WindowTransferRectangle bounds = new(0, 0, 960, 720);
        WindowTransferPlacement placement = new(bounds, false, 0, 0, 0, 0, 0);
        return new(false, bounds, placement, null, 960, 720, 960, 720);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private static async Task<Exception> WaitForFailureAsync(WorldHandoffProtocol protocol)
    {
        Exception? failure = null;
        await WaitUntilAsync(() => (failure = Record.Exception(protocol.ThrowIfFailed)) is not null);
        return failure!;
    }

    private sealed class PipePair : IDisposable
    {
        internal CancellationTokenSource Cancellation { get; } = new(TimeSpan.FromSeconds(10));
        internal NamedPipeServerStream Server { get; }
        internal NamedPipeClientStream Client { get; }

        private PipePair()
        {
            string name = "Memoria-handoff-test-" + Guid.NewGuid().ToString("N");
            Server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 4096, 4096);
            Client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        }

        internal static async Task<PipePair> ConnectAsync()
        {
            PipePair pair = new();
            try
            {
                Task connected = pair.Server.WaitForConnectionAsync(pair.Cancellation.Token);
                await pair.Client.ConnectAsync(pair.Cancellation.Token);
                await connected;
                return pair;
            }
            catch
            {
                pair.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            Cancellation.Cancel();
            Client.Dispose();
            Server.Dispose();
            Cancellation.Dispose();
        }
    }
}
