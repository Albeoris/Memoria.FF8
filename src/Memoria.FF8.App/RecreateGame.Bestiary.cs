using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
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

    private (ModCatalogSnapshot Catalog, BestiaryRules? Rules)? bestiaryRules;

    /// <summary>The rules of the active bundled Bestiary package, read once per published mod catalog.</summary>
    private BestiaryRules? ReadBestiaryRules()
    {
        ModCatalogSnapshot catalog = ActiveResourceHost.Mods.Catalog;
        if (bestiaryRules is not { } cached || !ReferenceEquals(cached.Catalog, catalog))
        {
            // The enemy list depends on the rules and on mods that replace battle files, so a new catalog rebuilds it.
            InvalidateBestiaryCatalog();
            bestiaryRules = (catalog, BestiaryRules.FromCatalog(catalog));
        }
        return bestiaryRules.Value.Rules;
    }

    private void ConnectBestiaryMenu(MenuController menu)
    {
        bestiaryMenus.Add(menu);
        menu.ReadBestiaryRules = ReadBestiaryRules;
        menu.ReadBestiaryCatalog = ReadBestiaryCatalog;
        // A view of the current playthrough's save-owned facts; building it never touches battle state, rewards or RNG.
        menu.ReadBestiaryProgress = () => BestiaryProfile.Project(session.State);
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
        if (ReadBestiaryCatalog() is not { Count: > 0 } || bestiaryScanSources.GetValueOrDefault(model) is not { } source || resourceHost is null)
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

    // What the background read takes from each battle file. Names are resolved afterwards on the game thread,
    // because the menu catalog that names spells, items and cards follows mods and the interface language.
    private sealed record BestiaryRawTier(int Band, int First, int Last, int[] Draws);

    private sealed record BestiaryRawEnemy(int Model, string Name, BattleEnemyRewardDefinition Rewards, NativeBattleMugDefinition Mug, BattleNativeEnemySpecial Special, BestiaryRawTier[] Tiers, double[] DropChances);

    private sealed record BestiaryBattleData(BestiaryRawEnemy[] Enemies, Dictionary<int, BestiaryScanSource> ScanSources, BattleNativeDevourEffect[] DevourTable);

    private readonly BestiaryBackgroundRead<BestiaryBattleData> bestiaryCatalogRead = new();
    private readonly List<MenuController> bestiaryMenus = [];

    /// <summary>
    /// The enemy list, or null while the battle files are still being read in the background. The first call starts
    /// that read, so opening the Bestiary never stalls the game thread on file I/O.
    /// </summary>
    private IReadOnlyList<BestiaryMenuEnemy>? ReadBestiaryCatalog()
    {
        ReadBestiaryRules();
        if (bestiaryCatalog is not null)
        {
            return bestiaryCatalog;
        }
        if (!bestiaryCatalogRead.IsRunning)
        {
            bool crtRandom = session.State.GameplayPreferences.Tuning.UseCrtBattleRandom;
            string directory = options.GameDirectory;
            var resources = resourceHost?.Resources;
            GameResourceHost? overrides = resourceHost;
            // The shared preparation queue keeps this read from touching the battle files while a model preview does.
            bestiaryCatalogRead.Start(token => RunBattleLoadoutPreparationAsync(() => ReadBestiaryBattleData(() => new BattleAssets(directory, resources, modelOverrides: overrides), crtRandom, token), token));
        }
        return null;
    }

    private void InvalidateBestiaryCatalog()
    {
        bestiaryCatalog = null;
        bestiaryCatalogRead.Invalidate();
    }

    /// <summary>Called every frame: keeps a finished read, unless a mod change invalidated it, and refreshes any open Bestiary.</summary>
    private void PollBestiaryCatalog()
    {
        if (!bestiaryCatalogRead.IsRunning)
        {
            return;
        }
        // A changed mod catalog invalidates the running read here, before its result could be taken.
        ReadBestiaryRules();
        if (!bestiaryCatalogRead.TryTake(out BestiaryBattleData? data, out Exception? error))
        {
            return;
        }
        if (data is null)
        {
            Console.Error.WriteLine($"bestiary catalog unavailable: {error?.Message}");
            bestiaryScanSources = [];
            bestiaryCatalog = [];
        }
        else
        {
            ComposeBestiaryCatalog(data);
        }
        foreach (MenuController menu in bestiaryMenus)
        {
            menu.BestiaryCatalogReady();
        }
    }

    /// <summary>Reads each enemy's name, Draw spells, drops, Mug items and Scan data off the game thread.</summary>
    private static BestiaryBattleData ReadBestiaryBattleData(Func<BattleAssets> open, bool crtRandom, CancellationToken token)
    {
        List<BestiaryRawEnemy> enemies = [];
        Dictionary<int, BestiaryScanSource> scanSources = [];
        Dictionary<byte, double[]> dropChances = [];
        BattleNativeDevourEffect[] devourTable = [];
        try
        {
            using BattleAssets battle = open();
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
                token.ThrowIfCancellationRequested();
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
                    BattleNativeEnemySpecial special = battle.ReadNativeEnemySpecial(model);
                    // Draw, drops and Mug items each keep four slots per tier, chosen by the enemy's level.
                    BestiaryRawTier[] tiers = [.. BestiaryTierLevels(rewards.MediumLevel, rewards.HighLevel).Select(tier => new BestiaryRawTier(tier.Band, tier.First, tier.Last,
                        [.. battle.ReadEnemyDrawSpells(model, tier.First).Select(spell => (int)spell.Id).Where(id => id is > 0 and <= BestiaryProfile.MaximumMagicId).Distinct()]))];
                    enemies.Add(new(model, name, rewards, mug, special, tiers, chances));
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
        return new([.. enemies], scanSources, devourTable);
    }

    /// <summary>Names what the background read found; this runs on the game thread and touches no files.</summary>
    private void ComposeBestiaryCatalog(BestiaryBattleData data)
    {
        IReadOnlySet<int> notDevourable = ReadBestiaryRules()?.NotDevourable ?? new HashSet<int>();
        EnsureLiveMenuCatalog();
        LiveMenuCatalog names = liveMenuCatalog!;
        // Mug picks its slot the same way a drop does, once the steal succeeds. The Rare Item ability is not counted.
        double[] slotChances = new double[4];
        for (int sample = 0; sample < 256; sample++)
        {
            slotChances[BattleEnemyRewardDefinition.SelectDropSlot((byte)sample, rareItem: false)] += 1 / 256d;
        }
        List<BestiaryMenuEnemy> enemies = [];
        foreach (BestiaryRawEnemy raw in data.Enemies)
        {
            ImmutableArray<BestiaryMenuTier> tiers = [.. raw.Tiers.Select(tier => new BestiaryMenuTier(tier.First, tier.Last,
                [.. tier.Draws.Select(id => new BestiaryMenuSpell(id, names.MagicName(id) ?? $"Magic {id}"))],
                Items(raw.Rewards.Drops.Skip(4 * tier.Band).Take(4).ToArray(), raw.DropChances), Items(raw.Mug.Items.Skip(4 * tier.Band).Take(4).ToArray(), slotChances))
            {
                Devour = DevourEffect(raw.Model, raw.Special, tier.Band)
            })];
            string? card = CardName(raw.Special.CommonCard);
            string? rare = CardName(raw.Special.RareCard);
            enemies.Add(new(raw.Model, raw.Name, tiers) { Card = card, RareCard = card is not null && rare != card ? rare : null });
        }
        bestiaryScanSources = data.ScanSources;
        bestiaryScanText = null;
        bestiaryCatalog = enemies;

        // Each tier names one kernel Devour effect; its text is what the battle shows after a Devour.
        BestiaryMenuSpell? DevourEffect(int model, BattleNativeEnemySpecial special, int band)
        {
            if (notDevourable.Contains(model) || special.DevourEffects.IsDefault || band >= special.DevourEffects.Length || special.DevourEffects[band] >= data.DevourTable.Length)
            {
                return null;
            }
            int index = special.DevourEffects[band];
            string? text = data.DevourTable[index].Description?.Trim();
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
}
