using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private FileBestiaryRepository? bestiaryRepository;
    private BestiaryProfile bestiary = new();
    private bool bestiaryUnavailable;

    /// <summary>The player's Bestiary, shared by every save of this profile.</summary>
    internal BestiaryProfile Bestiary
    {
        get
        {
            InitializeBestiary();
            return bestiary;
        }
    }

    // Follows the achievement profile's lifetime: no writes while another process owns the session or after shutdown,
    // and diagnostic tool sessions write to an isolated temporary profile.
    private void InitializeBestiary()
    {
        if (bestiaryRepository is not null || bestiaryUnavailable || achievementsSuspended || achievementsDisposed)
        {
            return;
        }
        string directory = achievementToolSession
            ? Path.Combine(Path.GetTempPath(), "Memoria.FF8", "bestiary", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            : Path.Combine(globalSettings.DirectoryPath, "bestiary");
        FileBestiaryRepository? repository = null;
        try
        {
            repository = new FileBestiaryRepository(Path.Combine(directory, "bestiary.json"));
            bestiary = repository.Load();
            bestiaryRepository = repository;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            repository?.Dispose();
            bestiaryUnavailable = true;
            Console.Error.WriteLine($"bestiary unavailable: {exception.Message}");
        }
    }

    private void RecordBestiary(BestiaryBattleObservation observation)
    {
        InitializeBestiary();
        if (bestiaryRepository is not { } repository)
        {
            return;
        }
        BestiaryProfile next = bestiary.Copy();
        if (!next.Record(observation))
        {
            return;
        }
        try
        {
            repository.Save(next);
            bestiary = next;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"bestiary not saved: {exception.Message}");
        }
    }

    private void DisposeBestiary()
    {
        bestiaryRepository?.Dispose();
        bestiaryRepository = null;
        bestiary = new();
        bestiaryUnavailable = false;
    }
}
