using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class AchievementLifetimeTests
{
    [Fact]
    public void InWindowDiagnosticsSwitchToASeparateLocalProfileAfterFlushingPlayerReceipts()
    {
        GameSession session = new(new GameState
        {
            PendingAchievementObservations = [new(new("kills/1"), new("battle-results/diagnostic-switch"), 1, BattleOutcome.Victory, BattleRewardPolicy.NativeCombat, 0)],
            PendingOriginalAchievementObservations = [OriginalAchievementObservedEvent.Create(new() { MaximumGil = true }, null)],
            PendingOriginalAchievementActions = [new(new("card-entry"), new("diagnostic-switch"), OriginalAchievementActionKind.CardPlayed)]
        });
        using RecreateGame game = new(new LaunchOptions { MuteAudio = true, AchievementsLocalOnly = true }, session);
        AchievementService playerService = Get<AchievementService>(game, "achievements");
        string playerDirectory = Get<string>(game, "isolatedAchievementDirectory");
        // Model a player host while retaining this test's original isolated storage and explicit no-SDK setting.
        Set(game, "achievementToolSession", false);

        typeof(RecreateGame).GetMethod("EnterAchievementToolSession", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, null);

        Assert.Empty(session.State.PendingAchievementObservations);
        Assert.Empty(session.State.PendingOriginalAchievementObservations);
        Assert.Empty(session.State.PendingOriginalAchievementActions);
        Assert.True(Get<bool>(game, "achievementToolSession"));
        Assert.NotEqual(playerDirectory, Get<string>(game, "isolatedAchievementDirectory"));
        Assert.NotSame(playerService, Get<AchievementService>(game, "achievements"));
        Assert.Equal(AchievementBackendState.LocalOnly, Get<AchievementService>(game, "achievements").BackendState);
    }

    [Fact]
    public void PausedHostPumpsCallbacksEvenWhileProfileWritesAreRetrying()
    {
        GameSession session = new(new GameState
        {
            PendingAchievementObservations = [new(new("kills/1"), new("battle-results/lifetime"), 1, BattleOutcome.Victory, BattleRewardPolicy.NativeCombat, 0)],
            PendingOriginalAchievementObservations = [OriginalAchievementObservedEvent.Create(new() { MaximumGil = true }, null)],
            PendingOriginalAchievementActions = [new(new("card-entry"), new("lifetime"), OriginalAchievementActionKind.CardPlayed)]
        });
        BattleEncounterOccurrence encounter = new("lifetime", 0, new string('A', 64), SceneKind.Field, 74, 0, new string('B', 64), null);
        session.SetPendingBattleEncounter(encounter);
        session.AcceptBattleAchievementFacts([new(0, 1, BattleDefeatCredit.Character, 0, null, false, -1) { AllocationId = "enemy" }]);
        using RecreateGame game = new(new LaunchOptions { MuteAudio = true }, session);
        Get<AchievementService>(game, "achievements").Dispose();
        CountingBackend backend = new();
        AchievementRegistry registry = new();
        registry.Register<EnemyDefeatedEvent>(new(AchievementRegistry.EnemiesDefeated100, "Test", "Test", 100, AchievementScope.LocalProfile), _ => 1);
        AchievementService service = new(registry, new FailingRepository(), backend);
        Set(game, "achievements", service);
        game.SetWindowActive(false);

        Update(game);
        Update(game);

        Assert.Equal(2, backend.Pumps);
        Assert.Single(session.State.PendingAchievementFacts);
        Assert.Single(session.State.PendingAchievementObservations);
        Assert.Single(session.State.PendingOriginalAchievementObservations);
        Assert.Single(session.State.PendingOriginalAchievementActions);
        session.Restore(new GameState());
        Assert.Same(service, Get<AchievementService>(game, "achievements"));
        Assert.Empty(session.State.PendingAchievementFacts);
        Assert.Empty(session.State.PendingAchievementObservations);
        Assert.Empty(session.State.PendingOriginalAchievementObservations);
        Assert.Empty(session.State.PendingOriginalAchievementActions);
    }

    [Fact]
    public void CorruptProfileKeepsGameplayUsableAndRetainsTheOutbox()
    {
        GameSession session = new(new GameState());
        using RecreateGame game = new(new LaunchOptions { MuteAudio = true }, session);
        Get<AchievementService>(game, "achievements").Dispose();
        Set(game, "achievements", null);
        string directory = Get<string>(game, "isolatedAchievementDirectory");
        foreach (string writerLock in Directory.EnumerateFiles(directory, "*.json.lock"))
        {
            File.WriteAllText(writerLock[..^5], "{\"SchemaVersion\":999}");
        }
        typeof(RecreateGame).GetMethod("UpdateAchievements", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, [true]);
        Assert.Null(Get<object?>(game, "achievements"));
        Assert.Contains("Unsupported or invalid", Get<string>(game, "achievementFailure"));
    }

    [Fact]
    public void DelayedStockDrawWriteLeavesTheGameAndPlatformRunningUntilTheReceiptIsDurable()
    {
        GameSession session = new(new GameState());
        using RecreateGame game = new(new LaunchOptions { MuteAudio = true, AchievementsLocalOnly = true }, session);
        DelayedRepository repository = new();
        CountingBackend backend = new();
        AchievementService service = InstallDrawService(game, repository, backend);
        List<AchievementChange> notifications = [];
        int ownerThread = Environment.CurrentManagedThreadId;
        service.Committed += change =>
        {
            Assert.Equal(ownerThread, Environment.CurrentManagedThreadId);
            notifications.Add(change);
        };
        AddDraw(session, 1);
        try
        {
            Update(game);
            Assert.True(repository.Started.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.NotEqual(ownerThread, repository.FirstWriter);
            Assert.Equal(0, service.Get(DrawAchievement).Counter);
            Assert.Empty(notifications);

            // A save captured with an unfinished write still carries the replayable gameplay receipt.
            GameState saved = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!;
            OriginalAchievementActionEvent first = Assert.Single(saved.PendingOriginalAchievementActions);
            AddDraw(session, 2);
            BattleKillTotalObservedEvent victory = new(new("kills/100"), new("battle-results/draw-encounter"), 100, BattleOutcome.Victory, BattleRewardPolicy.NativeCombat, 0);
            session.Restore(session.State with { PendingAchievementObservations = [victory] });
            Update(game);
            Update(game);
            Assert.Equal(3, backend.Pumps);
            Assert.Equal(2, session.State.PendingOriginalAchievementActions.Length);
            Assert.Single(session.State.PendingAchievementObservations);
            Assert.Empty(repository.Writes);

            repository.Release.Set();
            // Player replacement drains old-session writes before switching the profile's gameplay source.
            GameSession replacement = new(saved);
            typeof(RecreateGame).GetMethod("ReplacePlayerSession", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, [replacement, null, null, false]);
            Assert.Empty(session.State.PendingOriginalAchievementActions);
            Assert.Empty(session.State.PendingAchievementObservations);
            Assert.Equal(first, Assert.Single(replacement.State.PendingOriginalAchievementActions));
            ForceUpdate(game);
            Assert.Empty(replacement.State.PendingOriginalAchievementActions);
            Assert.Equal(2, repository.Writes.Count);
            Assert.Equal(new[] { 1L, 2L }, repository.Writes.Select(profile => profile.Revision));
            Assert.True(repository.Writes[0].Receipts[first.ContextId.Value].SetEquals([first.EventId.Value]));
            Assert.Contains(victory.EventId.Value, repository.Writes[1].Receipts[victory.ContextId.Value]);
            Assert.Equal(2, repository.Writes[1].Receipts[first.ContextId.Value].Count);
            Assert.Equal(2, service.Get(DrawAchievement).Counter);
            Assert.Single(notifications, change => change.Current.Id == DrawAchievement && change.NewlyUnlocked);
        }
        finally
        {
            repository.Release.Set();
        }
    }

    [Fact]
    public void BattleEntryKeepsItsSuspendedStateUntilThePreviousVictoryCanBeAcknowledged()
    {
        BattleKillTotalObservedEvent victory = new(new("kills/3"), new("battle-results/previous-encounter"), 3, BattleOutcome.Victory, BattleRewardPolicy.NativeCombat, 0);
        GameSession session = new(new GameState { PendingAchievementObservations = [victory] });
        using RecreateGame game = new(new LaunchOptions { MuteAudio = true, AchievementsLocalOnly = true }, session);
        DelayedRepository repository = new();
        CountingBackend backend = new();
        AchievementService service = InstallDrawService(game, repository, backend);
        try
        {
            Update(game);
            Assert.True(repository.Started.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            BattleEncounterOccurrence nextEncounter = new("next-encounter", 0, new string('A', 64), SceneKind.WorldMap, 512, 0, new string('B', 64), null);
            session.SetPendingBattleEncounter(nextEncounter);
            GameState suspended = session.State;
            NativeBattleEntryTransitionConstants constants = new(0.5f, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            Set(game, "battleEntryTransition", new NativeBattleEntryTransition(new([512], constants), 512, 1, 2));

            repository.Release.Set();
            ForceUpdate(game);

            Assert.Same(suspended, session.State);
            Assert.Equal(victory, Assert.Single(session.State.PendingAchievementObservations));
            Assert.True(service.HasPendingProfileWrite);
            Assert.Equal(2, backend.Pumps);

            Set(game, "battleEntryTransition", null);
            ForceUpdate(game);

            Assert.Same(nextEncounter, session.State.PendingBattleEncounter);
            Assert.Empty(session.State.PendingAchievementObservations);
            Assert.False(service.HasPendingProfileWrite);
            Assert.Equal(3, service.Get(AchievementRegistry.EnemiesDefeated100).Counter);
            AchievementProfile written = Assert.Single(repository.Writes);
            Assert.Contains(victory.EventId.Value, written.Receipts[victory.ContextId.Value]);
        }
        finally
        {
            Set(game, "battleEntryTransition", null);
            repository.Release.Set();
        }
    }

    [Fact]
    public void FailedStockDrawWriteKeepsTheReceiptAndRetriesOnceBeforeProfileSwitch()
    {
        GameSession session = new(new GameState());
        using RecreateGame game = new(new LaunchOptions { MuteAudio = true, AchievementsLocalOnly = true }, session);
        DelayedRepository repository = new(failFirst: true);
        AchievementService service = InstallDrawService(game, repository, new CountingBackend());
        AddDraw(session, 1);
        try
        {
            Update(game);
            Assert.True(repository.Started.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.Single(session.State.PendingOriginalAchievementActions);
            repository.Release.Set();
            Assert.True(SpinWait.SpinUntil(() =>
            {
                Update(game);
                return Get<string?>(game, "achievementFailure") is not null;
            }, TimeSpan.FromSeconds(5)));
            Assert.Empty(repository.Writes);
            Assert.Single(session.State.PendingOriginalAchievementActions);
            Assert.Equal(0, service.Get(DrawAchievement).Counter);
            Set(game, "nextAchievementRetry", DateTime.MinValue);
            Update(game);
            Set(game, "achievementToolSession", false);
            typeof(RecreateGame).GetMethod("EnterAchievementToolSession", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, null);
            Assert.Empty(session.State.PendingOriginalAchievementActions);
            Assert.Equal(2, repository.Attempts);
            Assert.Equal(1, Assert.Single(repository.Writes).Revision);
            Assert.Equal(1, repository.Writes[0].Counters[DrawAchievement.Value]);
        }
        finally
        {
            if (ReferenceEquals(service, Get<AchievementService>(game, "achievements")))
            {
                repository.Release.Set();
            }
        }
    }

    private static readonly AchievementId DrawAchievement = new("test.achievement.draw");

    private static AchievementService InstallDrawService(RecreateGame game, DelayedRepository repository, CountingBackend backend)
    {
        Get<AchievementService>(game, "achievements").Dispose();
        AchievementRegistry registry = AchievementRegistry.CreateCombatRegistry(remastered: true);
        registry.Register<OriginalAchievementActionEvent>(new(DrawAchievement, "Test Draw", "", 2, AchievementScope.LocalProfile), fact => fact.Kind == OriginalAchievementActionKind.StockDraw ? 1 : null);
        AchievementService service = new(registry, repository, backend);
        Set(game, "achievements", service);
        Get<GameSession>(game, "session").CaptureAchievementOwner = service.CaptureOwner;
        game.SetWindowActive(false);
        return service;
    }

    private static void AddDraw(GameSession session, int ordinal) => session.AcceptOriginalAchievementAction(OriginalAchievementActionKind.StockDraw, $"stock-draw/{ordinal}", "draw-encounter", stockDraw: new(1, 5, 5, false));

    private static void Update(RecreateGame game) => typeof(RecreateGame).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, [new GameTime(TimeSpan.Zero, TimeSpan.FromMilliseconds(16))]);
    private static void ForceUpdate(RecreateGame game) => typeof(RecreateGame).GetMethod("UpdateAchievements", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, [true]);
    private static T Get<T>(RecreateGame game, string name) => (T)typeof(RecreateGame).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;
    private static void Set(RecreateGame game, string name, object? value) => typeof(RecreateGame).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(game, value);

    private sealed class FailingRepository : IAchievementRepository
    {
        public AchievementProfile Load() => new();
        public void Save(AchievementProfile profile) => throw new IOException("Profile is temporarily unwritable.");
        public void Dispose()
        {
        }
    }

    private sealed class DelayedRepository(bool failFirst = false) : IAchievementRepository
    {
        public readonly ManualResetEventSlim Started = new();
        public readonly ManualResetEventSlim Release = new();
        public readonly List<AchievementProfile> Writes = [];
        public int Attempts { get; private set; }
        public int FirstWriter { get; private set; }
        public AchievementProfile Load() => new();

        public void Save(AchievementProfile profile)
        {
            if (++Attempts == 1)
            {
                FirstWriter = Environment.CurrentManagedThreadId;
                Started.Set();
                if (!Release.Wait(TimeSpan.FromSeconds(5)) || failFirst)
                {
                    throw new IOException("Delayed profile write failed.");
                }
            }
            Writes.Add(profile);
        }

        public void Dispose()
        {
            Started.Dispose();
            Release.Dispose();
        }
    }

    private sealed class CountingBackend : IAchievementBackend
    {
        private readonly int ownerThread = Environment.CurrentManagedThreadId;
        public int Pumps { get; private set; }
        public AchievementBackendState State => AchievementBackendState.LocalOnly;
        public AchievementOwner? Identity => null;
        public string? Diagnostic => null;
        public event Action<AchievementStoreCompletion>? StoreCompleted
        {
            add
            {
            }
            remove
            {
            }
        }
        public void Pump()
        {
            Assert.Equal(ownerThread, Environment.CurrentManagedThreadId);
            Pumps++;
        }
        public AchievementRemoteState? Read(IReadOnlyList<AchievementBinding> bindings) => null;
        public void Submit(AchievementDeliveryBatch batch, IReadOnlyList<AchievementBinding> bindings) => throw new InvalidOperationException();
        public void Dispose()
        {
        }
    }
}
