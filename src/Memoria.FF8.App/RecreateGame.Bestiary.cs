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
    private const int NativeEnemyModelOffset = 16;
    private static readonly IReadOnlyDictionary<int, string> BestiaryNoNames = new Dictionary<int, string>();
    private IReadOnlyList<BestiaryMenuEnemy>? bestiaryCatalog;
    // What each enemy's Scan screen is built from, kept from the catalog read so the battle files can be released.
    private Dictionary<int, BestiaryScanSource> bestiaryScanSources = [];
    private NativeBattleScanTextResources? bestiaryScanText;
    private readonly Ff8TargetScan.Projection bestiaryScanProjection = new();

    private sealed record BestiaryScanSource(string Name, BattleEnemyNativeStats Stats, ImmutableArray<byte> Resistances, bool Hidden);

    private void ConnectBestiaryMenu(MenuController menu)
    {
        menu.ReadBestiaryCatalog = ReadBestiaryCatalog;
        menu.ReadBestiaryProgress = () => Bestiary;
        menu.ReadBestiaryScan = ReadBestiaryScan;
        menu.BestiaryPortraitAvailable = model => FindEnemyPortrait(model) is not null;
        menu.ReadCurrentDisc = () => session.State.DiscProcess?.SavedDisc204 ?? 0;
        menu.PrepareBestiaryModel = PrepareBestiaryModelAsync;
    }

    /// <summary>
    /// Loads an enemy's battle model (with any model mod applied) for the Bestiary's software preview. It shares the
    /// battle loadout preview's background queue, so model files are never read by two previews at once.
    /// </summary>
    private Task<EditableModel> PrepareBestiaryModelAsync(int model, CancellationToken token)
    {
        BattleAssets resources = world?.BattleResources ?? PresentationBattleResources;
        return RunBattleLoadoutPreparationAsync(() =>
        {
            BattleModel enemy = resources.LoadEnemy(model);
            // Copy the textures now: the preview draws them later, after the shared resources may have moved on.
            if (enemy.Textures is ResourceTextureList textures)
            {
                enemy = enemy with { Textures = textures.Snapshot() };
            }
            return ModelExchange.FromBattle(enemy);
        }, token);
    }

    /// <summary>The enemy's Scan screen at a level, as the battle Scan would show it for a fresh enemy at that level.</summary>
    private TargetScanData? ReadBestiaryScan(int model, int level)
    {
        if (ReadBestiaryCatalog().Count == 0 || bestiaryScanSources.GetValueOrDefault(model) is not { } source || resourceHost is null)
        {
            return null;
        }
        try
        {
            BattleEnemyNativeProjection stats = source.Stats.Project(level);
            // The battle numbers enemies after the 16 party slots, and both the Scan description table and the
            // hidden-HP rule use that number, not the c0m file number.
            int nativeModel = model + NativeEnemyModelOffset;
            // Enemies that hide their affinities in battle hide them here too.
            NativeBattleScanTargetData target = new(nativeModel, level, stats.MaximumHp, stats.MaximumHp, stats.Strength, stats.Vitality, stats.Speed, stats.Magic, stats.Spirit, stats.Evasion,
                source.Hidden ? [] : [.. stats.ElementDefenses.Select(value => (int)value)], source.Hidden || source.Resistances.Length != 40 ? [] : source.Resistances);
            NativeBattleScanTextResources text = bestiaryScanText ??= world?.ReadNativeScanTextResources() ??
                (practiceBattleGameAssets ??= new GameAssets(options.GameDirectory, resources: resourceHost.Resources, modelOverrides: resourceHost)).ReadNativeScanTextResources();
            LocalizationBattlePresentation localization = new(resourceHost.Resources, id => liveMenuCatalog?.CharacterName(id));
            var (name, description) = localization.TargetScanText(text, new NativeBattlePreparedScanActor(model, source.Name, false, false), nativeModel, BestiaryNoNames);
            TargetScanData scan = bestiaryScanProjection.Read(text, target, name, description, resourceHost.Resources, EffectiveUiLanguage());
            // The battle Scan hides HP for the same enemies, unless a gameplay rule names a different one.
            bool hiddenHp = session.State.GameplayPreferences.Tuning.ScanHiddenHpModel is byte hiddenModel ? nativeModel == hiddenModel : source.Hidden;
            return hiddenHp ? scan with { Hp = null, MaximumHp = null } : scan;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            Console.Error.WriteLine($"bestiary scan unavailable for c0m{model:000}: {exception.Message}");
            return null;
        }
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
        Dictionary<int, BestiaryScanSource> scanSources = [];
        Dictionary<byte, double[]> dropChances = [];
        BattleNativeDevourEffect[] devourTable = [];
        bool crtRandom = session.State.GameplayPreferences.Tuning.UseCrtBattleRandom;
        // Mug picks its slot the same way a drop does, once the steal succeeds. The Rare Item ability is not counted.
        double[] slotChances = new double[4];
        for (int sample = 0; sample < 256; sample++)
        {
            slotChances[BattleEnemyRewardDefinition.SelectDropSlot((byte)sample, rareItem: false)] += 1 / 256d;
        }
        try
        {
            using BattleAssets battle = new(options.GameDirectory, resourceHost?.Resources, modelOverrides: resourceHost);
            try
            {
                devourTable = battle.ReadNativeDevourEffects();
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or KeyNotFoundException)
            {
                Console.Error.WriteLine($"bestiary Devour effects unavailable: {exception.Message}");
            }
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
                    if (!dropChances.TryGetValue(rewards.DropRate, out double[]? chances))
                    {
                        chances = BattleSession.ForecastDropChances(rewards, crtRandom, sample => BattleEnemyRewardDefinition.SelectDropSlot(sample, rareItem: false));
                        dropChances.Add(rewards.DropRate, chances);
                    }
                    double[] slotDropChances = chances;
                    BattleNativeEnemySpecial special = battle.ReadNativeEnemySpecial(model);
                    ImmutableArray<BestiaryMenuTier> tiers = [.. BestiaryTierLevels(rewards.MediumLevel, rewards.HighLevel).Select(tier =>
                    {
                        // Draw, drops and Mug items each keep four slots per tier, chosen by the enemy's level.
                        ImmutableArray<BestiaryMenuSpell> draws = [.. battle.ReadEnemyDrawSpells(model, tier.First).Select(spell => spell.Id).Where(id => id is > 0 and <= BestiaryProfile.MaximumMagicId).Distinct()
                            .Select(id => new BestiaryMenuSpell(id, names.MagicName(id) ?? $"Magic {id}"))];
                        return new BestiaryMenuTier(tier.First, tier.Last, draws, Items(rewards.Drops.Skip(4 * tier.Band).Take(4).ToArray(), slotDropChances), Items(mug.Items.Skip(4 * tier.Band).Take(4).ToArray(), slotChances))
                        {
                            Devour = DevourEffect(model, special, tier.Band)
                        };
                    })];
                    string? card = CardName(special.CommonCard);
                    string? rare = CardName(special.RareCard);
                    enemies.Add(new(model, name, tiers) { Card = card, RareCard = card is not null && rare != card ? rare : null });
                    try
                    {
                        scanSources[model] = new(name, battle.ReadEnemyNativeStats(model), battle.ReadEnemyNativeStatusData(model).Resistances, (battle.ReadEnemyNativeCombatantFlags(model) & 0x2000) != 0);
                    }
                    catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException)
                    {
                        Console.Error.WriteLine($"bestiary scan skipped c0m{model:000}: {exception.Message}");
                    }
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
        bestiaryScanSources = scanSources;
        bestiaryScanText = null;
        return bestiaryCatalog = enemies;

        // Each tier names one kernel Devour effect; its text is what the battle shows after a Devour.
        BestiaryMenuSpell? DevourEffect(int model, BattleNativeEnemySpecial special, int band)
        {
            if (BestiaryRegions.NotDevourable.Contains(model) || special.DevourEffects.IsDefault || band >= special.DevourEffects.Length || special.DevourEffects[band] >= devourTable.Length)
            {
                return null;
            }
            int index = special.DevourEffects[band];
            string? text = devourTable[index].Description?.Trim();
            return new BestiaryMenuSpell(index, string.IsNullOrEmpty(text) ? $"Effect {index}" : text);
        }

        // Triple Triad has 110 cards; any other value means the Card command gives nothing.
        string? CardName(byte id) => id < 110 ? names.CardName(id) ?? $"Card {id}" : null;

        // Slots holding the same item and amount share one line, with their chances added, as Scan shows them.
        ImmutableArray<BestiaryMenuItem> Items(BattleStock[] slots, double[] slotChance) =>
        [
            .. Enumerable.Range(0, slots.Length).Where(slot => slots[slot].Id != 0 && slots[slot].Count != 0).GroupBy(slot => slots[slot])
                .Select(group => new BestiaryMenuItem(group.Key.Id, names.ItemName(group.Key.Id) ?? $"Item {group.Key.Id}", group.Key.Count, group.Sum(slot => slotChance[slot]), group.First() >= 2))
        ];
    }

    /// <summary>
    /// The level range of each tier, matching <see cref="NativeBattleEnemyLevelRules.SelectBand"/>: below the medium level,
    /// from medium up to the high level, then the rest. A tier no level can reach is left out.
    /// </summary>
    internal static IEnumerable<(int Band, int First, int Last)> BestiaryTierLevels(int mediumLevel, int highLevel)
    {
        const int highest = 100;
        (int Band, int First, int Last)[] tiers =
        [
            (0, 1, Math.Min(mediumLevel - 1, highest)),
            (1, Math.Max(mediumLevel, 1), Math.Min(highLevel - 1, highest)),
            (2, Math.Max(Math.Max(mediumLevel, highLevel), 1), highest)
        ];
        return tiers.Where(tier => tier.First <= tier.Last);
    }

    private void DisposeBestiary()
    {
        bestiaryRepository?.Dispose();
        bestiaryRepository = null;
        bestiary = new();
        bestiaryUnavailable = false;
    }
}
