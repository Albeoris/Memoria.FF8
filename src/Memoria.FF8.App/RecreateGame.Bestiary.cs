using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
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

    // c0m000-c0m143 are the original monster battle files.
    private const int BestiaryModelCount = 144;
    private IReadOnlyList<BestiaryMenuEnemy>? bestiaryCatalog;

    private void ConnectBestiaryMenu(MenuController menu)
    {
        menu.ReadBestiaryCatalog = ReadBestiaryCatalog;
        menu.ReadBestiaryProgress = () => Bestiary;
    }

    /// <summary>Reads each enemy's name, Draw spells, drops and Mug items once; the battle files are released afterwards.</summary>
    private IReadOnlyList<BestiaryMenuEnemy> ReadBestiaryCatalog()
    {
        if (bestiaryCatalog is not null)
        {
            return bestiaryCatalog;
        }
        EnsureLiveMenuCatalog();
        LiveMenuCatalog names = liveMenuCatalog!;
        List<BestiaryMenuEnemy> enemies = [];
        try
        {
            using BattleAssets battle = new(options.GameDirectory, resourceHost?.Resources, modelOverrides: resourceHost);
            for (int model = 0; model < BestiaryModelCount; model++)
            {
                try
                {
                    string name = battle.ReadEnemyName(model).Trim();
                    if (name.Length == 0)
                    {
                        continue;
                    }
                    BattleEnemyRewardDefinition rewards = battle.ReadEnemyRewards(model);
                    NativeBattleMugDefinition mug = battle.ReadEnemyNativeMugData(model);
                    // One level from each of the three level bands covers every Draw list.
                    int[] levels = [1, Math.Max(1, (int)rewards.MediumLevel), Math.Max(1, (int)rewards.HighLevel), 100];
                    ImmutableArray<BestiaryMenuSpell> spells = [.. levels.SelectMany(level => battle.ReadEnemyDrawSpells(model, level)).Select(spell => spell.Id).Distinct().Order()
                        .Select(id => new BestiaryMenuSpell(id, names.MagicName(id) ?? $"Magic {id}"))];
                    enemies.Add(new(model, name, spells, ItemNames(rewards.Drops), ItemNames(mug.Items)));
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or KeyNotFoundException or ArgumentException)
                {
                    Console.Error.WriteLine($"bestiary skipped c0m{model:000}: {exception.Message}");
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"bestiary catalog unavailable: {exception.Message}");
        }
        return bestiaryCatalog = enemies;

        ImmutableArray<string> ItemNames(ImmutableArray<BattleStock> stocks) => [.. stocks.Where(stock => stock.Id != 0 && stock.Count != 0).Select(stock => stock.Id).Distinct().Select(id => names.ItemName(id) ?? $"Item {id}")];
    }

    private void DisposeBestiary()
    {
        bestiaryRepository?.Dispose();
        bestiaryRepository = null;
        bestiary = new();
        bestiaryUnavailable = false;
    }
}
