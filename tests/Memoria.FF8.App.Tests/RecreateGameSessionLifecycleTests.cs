using System.Reflection;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class RecreateGameSessionLifecycleTests
{
    [Fact]
    public void ReplacingPlayerSessionRebindsSessionOwnersWithoutMergingAbandonedReceipts()
    {
        NativeVibrationProcessState idle = NativeVibrationProcessState.FromColdProcess();
        NativeVibrationProcessState playing = idle with { Ports = idle.Ports.SetItem(0, new NativeVibrationPort(255, 255, true)) };
        GameSession abandoned = new(new GameState
        {
            VibrationProcess = playing,
            PendingAchievementObservations = [new(new("kills/1"), new("battle-results/abandoned"), 1, BattleOutcome.Victory, BattleRewardPolicy.NativeCombat, 0)],
            PendingOriginalAchievementObservations = [OriginalAchievementObservedEvent.Create(new() { MaximumGil = true }, null)],
            PendingOriginalAchievementActions = [new(new("card-entry"), new("abandoned"), OriginalAchievementActionKind.CardPlayed)]
        });
        using RecreateGame game = new(new LaunchOptions { MuteAudio = true, AchievementsLocalOnly = true }, abandoned);
        (ushort Low, ushort High) motors = (0, 0);
        ControllerFeedback feedback = new((low, high) =>
        {
            motors = (low, high);
            return true;
        });
        Set(game, "controllerFeedback", feedback);
        Assert.True(feedback.Update(playing, new()));
        Assert.Equal((ushort.MaxValue, ushort.MaxValue), motors);
        MovieClock previousMovieClock = Get<MovieClock>(game, "movieClock");
        previousMovieClock.AdvanceFrame = (_, _) => throw new InvalidOperationException("Abandoned callback must not be reused.");
        AchievementService achievements = Get<AchievementService>(game, "achievements");
        Assert.NotNull(abandoned.CaptureAchievementOwner);
        AutoPlayController autoPlay = new(abandoned, () => throw new InvalidOperationException("World loading is unnecessary for session replacement."), _ =>
        {
        }, Path.GetTempPath());
        Set(game, "autoPlay", autoPlay);
        GameState selectedState = new() { Scene = SceneKind.Field, FieldId = 180, FieldName = "bghoke_2" };
        GameSession selected = new(selectedState);
        GameState selectedBeforeReplacement = selected.State;

        Replace(game, selected);

        Assert.Equal(((ushort)0, (ushort)0), motors);
        Assert.Same(playing, abandoned.State.VibrationProcess);
        Assert.Same(selected, Get<GameSession>(game, "session"));
        Assert.Same(selectedBeforeReplacement, selected.State);
        Assert.Empty(selected.State.PendingAchievementObservations);
        Assert.Empty(selected.State.PendingOriginalAchievementObservations);
        Assert.Empty(selected.State.PendingOriginalAchievementActions);
        Assert.Single(abandoned.State.PendingAchievementObservations);
        Assert.Single(abandoned.State.PendingOriginalAchievementObservations);
        Assert.Single(abandoned.State.PendingOriginalAchievementActions);
        Assert.Null(abandoned.CaptureAchievementOwner);
        Assert.NotNull(selected.CaptureAchievementOwner);
        Assert.Same(achievements, selected.CaptureAchievementOwner!.Target);
        Assert.Same(achievements, Get<AchievementService>(game, "achievements"));
        MovieClock replacementMovieClock = Get<MovieClock>(game, "movieClock");
        Assert.NotSame(previousMovieClock, replacementMovieClock);
        Assert.Same(selected, Get<GameSession>(replacementMovieClock, "session"));
        Assert.Null(replacementMovieClock.AdvanceFrame);
        Assert.Same(selected, Get<GameSession>(autoPlay, "session"));
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void AchievementPollingStartsImmediatelyForEachLoadedSession()
    {
        DateTime now = DateTime.UnixEpoch;
        GameSession previous = new(AcknowledgedSave());
        previous.PollOriginalAchievements(now, force: false, nativeLanguage12: false);
        OriginalAchievementObservedEvent receipt = Assert.Single(previous.State.PendingOriginalAchievementObservations);
        previous.AcknowledgeOriginalAchievementObservations([receipt]);
        GameSession selected = new(previous.State);
        selected.PollOriginalAchievements(now, force: false, nativeLanguage12: false);
        Assert.True(Assert.Single(selected.State.PendingOriginalAchievementObservations).Progress.ObelLake);
        Assert.Empty(previous.State.PendingOriginalAchievementObservations);

        selected.Restore(previous.State);
        selected.PollOriginalAchievements(now, force: false, nativeLanguage12: false);
        Assert.Equal(receipt, Assert.Single(selected.State.PendingOriginalAchievementObservations));
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void AchievementPollingRespectsTheIntervalAndForcedUpdates()
    {
        GameSession session = new(AcknowledgedSave());
        int observations = 0;
        session.CaptureAchievementOwner = () =>
        {
            observations++;
            return null;
        };
        DateTime now = DateTime.UnixEpoch;
        session.PollOriginalAchievements(now, force: false);
        session.PollOriginalAchievements(now.AddMilliseconds(999), force: false);
        Assert.Equal(1, observations);
        session.PollOriginalAchievements(now.AddSeconds(1), force: false);
        Assert.Equal(2, observations);
        session.PollOriginalAchievements(now.AddSeconds(1), force: true);
        Assert.Equal(3, observations);
    }

    private static GameState AcknowledgedSave()
    {
        NativeSavedWorldState world = NativeSavedWorldState.CreateNewGame() with { WorldEventFlags116 = new NativeWorldEventFlags(3UL << 32, ulong.MaxValue) };
        GameSession selected = new(new GameState { Scene = SceneKind.Field, SavedWorld = world, WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame() });
        selected.ObserveOriginalAchievements(nativeLanguage12: false);
        selected.AcknowledgeOriginalAchievementObservations(selected.State.PendingOriginalAchievementObservations);
        return selected.State;
    }

    [Fact]
    public void ReplacingPlayerSessionSamplesTheSelectedSaveOnTheFirstAchievementUpdate()
    {
        GameSession previous = GameSession.CreateColdProcess();
        using RecreateGame game = new(new LaunchOptions { MuteAudio = true, AchievementsLocalOnly = true }, previous);
        previous.PollOriginalAchievements(DateTime.UtcNow.AddMinutes(1), force: false, nativeLanguage12: false);
        Set(game, "nextAchievementWrite", DateTime.MaxValue);

        Replace(game, new GameSession(AcknowledgedSave()));
        typeof(RecreateGame).GetMethod("UpdateAchievements", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, [false]);

        GameSession active = Get<GameSession>(game, "session");
        Assert.True(Assert.Single(active.State.PendingOriginalAchievementObservations).Progress.ObelLake);
    }

    [Fact]
    public void ReplacingPlayerSessionResetsHostTimingInputAndPauseWhilePreservingGlobalPreferences()
    {
        using RecreateGame game = new(new LaunchOptions { MuteAudio = true, AchievementsLocalOnly = true }, GameSession.CreateColdProcess());
        GameplayClock previousClock = Get<GameplayClock>(game, "gameplayClock");
        previousClock.ToggleSpeed();
        previousClock.Advance(TimeSpan.FromSeconds(2), SceneKind.Field);
        KeyboardInput previousKeyboard = Get<KeyboardInput>(game, "keyboard");
        ControlsProfile controls = previousKeyboard.Profile.WithControllerSettings(0.35f, 0.3f, 0.7f, vibrationEnabled: false, vibrationIntensityPercent: 35);
        previousKeyboard.Profile = controls;
        previousKeyboard.ControllerGeneration = 7;
        UiPreferences preferences = Get<UiPreferences>(game, "uiPreferences") with { MusicVolume = 31, ShowFps = true };
        Set(game, "uiPreferences", preferences);
        Set(game, "userPaused", true);
        Set(game, "capturingControls", true);

        Replace(game, new GameSession(new GameState()));

        GameplayClock replacementClock = Get<GameplayClock>(game, "gameplayClock");
        Assert.NotSame(previousClock, replacementClock);
        Assert.Equal(1, replacementClock.SpeedMultiplier);
        Assert.Equal(TimeSpan.Zero, replacementClock.Total);
        KeyboardInput replacementKeyboard = Get<KeyboardInput>(game, "keyboard");
        Assert.NotSame(previousKeyboard, replacementKeyboard);
        Assert.Same(controls, replacementKeyboard.Profile);
        Assert.Equal(0, replacementKeyboard.ControllerGeneration);
        Assert.Same(preferences, Get<UiPreferences>(game, "uiPreferences"));
        Assert.False(Get<bool>(game, "userPaused"));
        Assert.False(Get<bool>(game, "capturingControls"));
    }

    private static void Replace(RecreateGame game, GameSession replacement)
    {
        typeof(RecreateGame).GetMethod("ReplacePlayerSession", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, [replacement, null, null, false]);
    }

    private static T Get<T>(object owner, string name)
    {
        return (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;
    }

    private static void Set(RecreateGame game, string name, object value)
    {
        typeof(RecreateGame).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(game, value);
    }
}
