using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private AchievementService? achievements;
    private bool achievementToolSession;
    private DateTime nextAchievementRetry;
    private DateTime nextAchievementWrite;
    private AchievementOutboxBatch? pendingAchievementWrite;
    private string? achievementFailure;
    private string? achievementBackendStatus;
    private string? isolatedAchievementDirectory;
    private bool observeOriginalAchievements;
    private DateTime nextOriginalAchievementObservation;
    private bool achievementsSuspended;
    private bool achievementsDisposed;
    private SteamPlatformSession? platformSession;
    private bool achievementWorldIsFf7;

    internal static SessionGame ReadAchievementGame(LaunchOptions options, CombinedSessionSave? initialCrossover)
    {
        CombinedSessionSave? saved = initialCrossover;
        string? path = options.CrossoverStatePath ?? options.StatePath;
        if (saved is null && path is not null)
        {
            saved = CrossoverSaveAdapter.ReadEnvelope(path);
        }
        return saved?.ActiveGame ?? (options.Ff7Debug ? SessionGame.Ff7 : SessionGame.Ff8);
    }

    private void InitializeAchievements()
    {
        if (achievementsSuspended || achievementsDisposed || achievements is not null || platformSession is not null)
        {
            return;
        }
        achievementWorldIsFf7 = ReadAchievementGame(options, initialCrossover) == SessionGame.Ff7;
        GamePlatformContext context = achievementWorldIsFf7
            ? GamePlatformContextResolver.ResolveFf7(options.Ff7GameDirectory ?? throw new InvalidOperationException("Select a FINAL FANTASY VII installation before initializing its platform session."), options.AchievementsLocalOnly || achievementToolSession)
            : GamePlatformContextResolver.Resolve(string.IsNullOrWhiteSpace(options.GameDirectory) ? Environment.CurrentDirectory : options.GameDirectory, options.AchievementsLocalOnly || achievementToolSession);
        Console.WriteLine($"achievements provider={context.Provider} product={context.ProductId ?? "unknown"} transport={context.Transport} diagnostic={context.Diagnostic}");
        if (achievementWorldIsFf7)
        {
            if (context.CanInitializeExternalBackend && context.Provider == GameDistributionProvider.Steam)
            {
                platformSession = new SteamPlatformSession(Path.Combine(Memoria.FF8.Platform.ApplicationInstallation.DataDirectory, "Steam", "steam_api64.dll"), context.ProductId!);
                Console.WriteLine($"platform product={context.ProductId} diagnostic={platformSession.Diagnostic}");
            }
            return;
        }
        string directory = Path.Combine(globalSettings.DirectoryPath, "achievements");
        if (achievementToolSession)
        {
            directory = isolatedAchievementDirectory ??= Path.Combine(Path.GetTempPath(), "Memoria.FF8", "achievements", Guid.NewGuid().ToString("N"));
        }
        // Storage follows the selected product; loose folders remain an explicitly unbound local profile.
        string profile = context.ProductId is "39150" or "1026680" or "1086370078" ? context.ProductId : "local";
        FileAchievementRepository? repository = null;
        try
        {
            repository = new FileAchievementRepository(Path.Combine(directory, profile + ".json"));
            observeOriginalAchievements = context.ResourceEdition != GameDataEdition.Remastered;
            AchievementRegistry registry = observeOriginalAchievements ? OriginalAchievementCatalog.CreateRegistry() : AchievementRegistry.CreateCombatRegistry(remastered: true);
            IAchievementBackend backend = context.CanInitializeExternalBackend && context.Provider == GameDistributionProvider.Steam
                ? new SteamAchievementBackend(Path.Combine(Memoria.FF8.Platform.ApplicationInstallation.DataDirectory, "Steam", "steam_api64.dll"), context.ProductId!, "default")
                : new NoAchievementBackend(context.Diagnostic);
            AchievementBinding[] bindings = SteamAchievementMappings.ForProduct(context.ProductId);
            achievements = new AchievementService(registry, repository, backend, bindings);
            achievements.Committed += PresentAchievementChange;
            session.CaptureAchievementOwner = achievements.CaptureOwner;
            achievementFailure = null;
            Console.WriteLine($"achievements state={achievements.BackendState} pending={achievements.PendingDeliveryCount}");
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            repository?.Dispose();
            ReportAchievementFailure(exception.Message);
        }
    }

    private void UpdateAchievements(bool force = false)
    {
        if (achievementsSuspended || achievementsDisposed)
        {
            return;
        }
        if (achievementWorldIsFf7)
        {
            platformSession?.Pump();
            return;
        }
        if (achievements is null)
        {
            if (!force && DateTime.UtcNow < nextAchievementRetry)
            {
                return;
            }
            InitializeAchievements();
        }
        if (achievements is null)
        {
            return;
        }
        try
        {
            // Battle preparation reads the suspended session until the game thread publishes it.
            // Keep pumping the platform while leaving gameplay receipts in the session.
            bool preparingBattleEntry = battleEntryTransition is not null || autoPlayBattleEntryPreparation is not null;
            bool writeComplete = !preparingBattleEntry && CompleteAchievementWrite(force);
            bool deliveryReady = achievements.PumpDelivery(deferWrites: preparingBattleEntry || !force);
            if (!preparingBattleEntry && observeOriginalAchievements && (force || DateTime.UtcNow >= nextOriginalAchievementObservation))
            {
                session.ObserveOriginalAchievements(nativeLanguage12: false);
                nextOriginalAchievementObservation = DateTime.UtcNow.AddSeconds(1);
            }
            string status = $"{achievements.BackendState}: {achievements.Diagnostic}";
            if (achievementBackendStatus != status)
            {
                Console.WriteLine($"achievements state={achievements.BackendState} pending={achievements.PendingDeliveryCount} diagnostic={achievements.Diagnostic}");
                achievementBackendStatus = status;
            }
            if (!writeComplete || !deliveryReady || !force && DateTime.UtcNow < nextAchievementRetry)
            {
                return;
            }
            GameState state = session.State;
            if (state.PendingAchievementObservations.IsEmpty && state.PendingOriginalAchievementObservations.IsEmpty && state.PendingOriginalAchievementActions.IsEmpty && !state.PendingAchievementFacts.Any(fact => fact.Facts.AcceptedOutcome is not null))
            {
                return;
            }
            if (!force && DateTime.UtcNow < nextAchievementWrite && !state.PendingAchievementObservations.Any(fact => fact.NativeKillTotal >= 100 && !achievements.Get(AchievementRegistry.EnemiesDefeated100).Unlocked))
            {
                return;
            }
            int limit = force ? int.MaxValue : 256;
            AchievementOutboxBatch batch = new(
                state.PendingAchievementObservations.Take(limit).ToArray(),
                state.PendingAchievementFacts.Where(fact => fact.Facts.AcceptedOutcome is not null).Take(limit).ToArray(),
                state.PendingOriginalAchievementObservations.Take(limit).ToArray(),
                state.PendingOriginalAchievementActions.Take(limit).ToArray());
            if (!achievements.TryRecordOutbox(batch, defer: !force))
            {
                pendingAchievementWrite = batch;
                return;
            }
            AcknowledgeAchievementWrite(batch);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ReportAchievementFailure(exception.Message);
        }
    }

    private bool CompleteAchievementWrite(bool force)
    {
        if (pendingAchievementWrite is not { } batch)
        {
            return true;
        }
        try
        {
            if (!achievements!.TryCompleteDeferredRecord(wait: force))
            {
                return false;
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            pendingAchievementWrite = null;
            ReportAchievementFailure(exception.Message);
            return force;
        }
        pendingAchievementWrite = null;
        AcknowledgeAchievementWrite(batch);
        return true;
    }

    private void AcknowledgeAchievementWrite(AchievementOutboxBatch batch)
    {
        if (batch.Observations.Count != 0)
        {
            session.AcknowledgeAchievementObservations(batch.Observations);
        }
        if (batch.Defeats.Count != 0)
        {
            session.AcknowledgeAchievementFacts(batch.Defeats);
        }
        if (batch.OriginalObservations.Count != 0)
        {
            session.AcknowledgeOriginalAchievementObservations(batch.OriginalObservations);
        }
        if (batch.OriginalActions.Count != 0)
        {
            session.AcknowledgeOriginalAchievementActions(batch.OriginalActions);
        }
        nextAchievementWrite = DateTime.UtcNow.AddSeconds(1);
        achievementFailure = null;
    }

    private void ReportAchievementFailure(string message)
    {
        nextAchievementRetry = DateTime.UtcNow.AddSeconds(5);
        if (achievementFailure != message)
        {
            Console.Error.WriteLine("achievements persistence unavailable; accepted facts remain pending: " + message);
            if (uiPreferences.AchievementNotifications != AchievementNotificationMode.Off)
            {
                ShowSaveNotice("Achievement progress pending: " + message);
            }
            achievementFailure = message;
        }
    }

    private void PresentAchievementChange(AchievementChange change)
    {
        AchievementNotificationMode mode = uiPreferences.AchievementNotifications;
        if (mode != AchievementNotificationMode.Off && change.NewlyUnlocked)
        {
            ShowSaveNotice("Achievement unlocked: " + change.Current.Name, 6);
        }
        else if (mode == AchievementNotificationMode.Progress && !change.Current.Unlocked && change.Current.ProgressKnown)
        {
            ShowSaveNotice($"{change.Current.Name}: {change.Current.DisplayProgress}/{change.Current.Target}", 3);
        }
        Console.WriteLine($"achievement={change.Current.Id.Value} progress={change.Current.DisplayProgress}/{change.Current.Target} unlocked={change.Current.Unlocked} state={achievements!.BackendState} pending={achievements.PendingDeliveryCount}");
    }

    private void DisposeAchievements()
    {
        if (achievementsDisposed)
        {
            return;
        }
        try
        {
            if (achievements is not null)
            {
                UpdateAchievements(force: true);
            }
        }
        finally
        {
            achievementsDisposed = true;
            session.CaptureAchievementOwner = null;
            DisposeBestiary();
            try
            {
                achievements?.Dispose();
            }
            finally
            {
                achievements = null;
                platformSession?.Dispose();
                platformSession = null;
            }
        }
    }

    private void EnterAchievementToolSession()
    {
        if (achievementToolSession)
        {
            return;
        }
        UpdateAchievements(force: true);
        if (session.State.PendingAchievementObservations.Length != 0 || session.State.PendingAchievementFacts.Any(fact => fact.Facts.AcceptedOutcome is not null) || session.State.PendingOriginalAchievementObservations.Length != 0 || session.State.PendingOriginalAchievementActions.Length != 0)
        {
            throw new IOException("Player achievement receipts must be saved before starting an isolated diagnostic session.");
        }
        DisposeAchievements();
        achievementsDisposed = false;
        achievementToolSession = true;
        isolatedAchievementDirectory = null;
        InitializeAchievements();
        ShowSaveNotice("Achievements use an isolated profile for this diagnostic session. Restart to return to the player profile.");
    }
}
