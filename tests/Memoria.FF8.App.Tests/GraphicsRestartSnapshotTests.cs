using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GraphicsRestartSnapshotTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "memoria-restart-title-" + Guid.NewGuid().ToString("N"));
    private string SavePath => Path.Combine(directory, "title.ff8state");

    [Fact]
    public void TitleSnapshotPreservesTheCurrentSessionAndValidatesItsSerializedState()
    {
        GameSession session = new(new GameState { Scene = SceneKind.Title, X = 17, Y = 29 });
        GameState original = session.State;
        UpdateSaveResult result = GraphicsRestartSnapshot.SaveTitle(session, SavePath, DateTimeOffset.UtcNow.AddMinutes(1));
        GameState resumed = GameSession.Load(result.Path);
        Assert.Same(original, session.State);
        Assert.Equal(SceneKind.Title, resumed.Scene);
        Assert.Equal(17, resumed.X);
        Assert.Equal(29, resumed.Y);
        Assert.Single(Directory.GetFiles(directory));
        Assert.Throws<IOException>(() => GraphicsRestartSnapshot.SaveTitle(session, SavePath, DateTimeOffset.UtcNow.AddMinutes(1)));
        Assert.Equal(17, GameSession.Load(SavePath).X);
    }

    [Fact]
    public void TitleExceptionDoesNotBypassGameplaySafetyOrExpiredRequests()
    {
        GameSession gameplay = new(new GameState { Scene = SceneKind.Field, FieldId = 180 });
        Assert.Throws<InvalidOperationException>(() => GraphicsRestartSnapshot.SaveTitle(gameplay, SavePath, DateTimeOffset.UtcNow.AddMinutes(1)));
        GameSession title = new(new GameState { Scene = SceneKind.Title });
        Assert.Throws<TimeoutException>(() => GraphicsRestartSnapshot.SaveTitle(title, SavePath, DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.False(File.Exists(SavePath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GraphicsRestartKeepsOnlyAContinuationWithAPublishedReceipt(bool receiptCollision)
    {
        Directory.CreateDirectory(directory);
        string receiptPath = Path.Combine(directory, "receipt.json");
        if (receiptCollision)
        {
            File.WriteAllText(receiptPath, "Existing dispatcher request");
        }
        GameSession title = new(new GameState { Scene = SceneKind.Title, X = 17 });
        string? stagedState = null;
        bool cancelled = false;
        bool exited = false;
        void Publish()
        {
            GraphicsRestartHandoff.Publish(GraphicsBackend.Vulkan, DateTimeOffset.UtcNow.AddMinutes(1), false, (path, deadline) =>
            {
                UpdateSaveResult saved = GraphicsRestartSnapshot.SaveTitle(title, path, deadline);
                stagedState = saved.Path;
                return saved;
            }, () => cancelled = true, () => exited = true, "Title", 0, receiptPath, "test-token");
        }
        if (receiptCollision)
        {
            Assert.Throws<IOException>(Publish);
            Assert.True(cancelled);
            Assert.False(exited);
            Assert.NotNull(stagedState);
            Assert.False(File.Exists(stagedState));
            Assert.Equal("Existing dispatcher request", File.ReadAllText(receiptPath));
            Assert.Equal(receiptPath, Assert.Single(Directory.GetFiles(directory)));
        }
        else
        {
            Publish();
            Assert.False(cancelled);
            Assert.True(exited);
            Assert.NotNull(stagedState);
            using JsonDocument receipt = JsonDocument.Parse(File.ReadAllBytes(receiptPath));
            Assert.Equal(stagedState, receipt.RootElement.GetProperty("statePath").GetString());
            using FileStream recovery = File.OpenRead(stagedState);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(recovery)).ToLowerInvariant(), receipt.RootElement.GetProperty("sha256").GetString());
            Assert.Equal(17, GameSession.Load(stagedState).X);
            Assert.Equal(2, Directory.GetFiles(directory).Length);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
