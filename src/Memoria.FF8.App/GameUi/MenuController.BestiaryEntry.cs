using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>The four pages of the Bestiary's right-hand column.</summary>
public enum BestiaryPage
{
    Record,
    Drops,
    Mug,
    Draw,
    Devour
}

public sealed partial class MenuController
{
    internal const string BestiaryEntryScreen = "bestiary-entry";
    internal const string BestiaryOpenAction = "bestiary-open";
    private const int BestiaryLowestLevel = 1;
    private const int BestiaryHighestLevel = 100;
    internal bool IsBestiaryEntry => ScreenId == BestiaryEntryScreen;
    private int bestiaryEntryModel = -1;
    private int? bestiaryLevel;
    private BestiaryPage bestiaryPage;

    /// <summary>
    /// The enemy's Scan screen at a level, read from its battle file: description, stats, elements and status resistances.
    /// Null when the battle data cannot be read.
    /// </summary>
    internal Func<int, int, TargetScanData?>? ReadBestiaryScan { get; set; }

    /// <summary>Whether an enemy portrait pack has a picture of this enemy.</summary>
    internal Func<int, bool>? BestiaryPortraitAvailable { get; set; }

    internal int BestiaryEntryModel => bestiaryEntryModel;

    internal BestiaryPage BestiaryEntryPage => bestiaryPage;

    /// <summary>The level the page shows: the party's average level until the player picks another one.</summary>
    internal int BestiaryLevel => bestiaryLevel ?? BestiaryPartyLevel;

    internal int BestiaryPartyLevel
    {
        get
        {
            int[] levels = [.. Data.Characters.Where(character => character.InParty && character.Level is > 0).Select(character => character.Level!.Value)];
            return levels.Length == 0 ? BestiaryLowestLevel : Math.Clamp((int)Math.Round(levels.Average(), MidpointRounding.AwayFromZero), BestiaryLowestLevel, BestiaryHighestLevel);
        }
    }

    private void RegisterBestiaryEntryScreen()
    {
        Register(new MenuScreenDefinition
        {
            Id = BestiaryEntryScreen,
            Title = "Bestiary",
            Help = "Left and Right change the level, the shoulder buttons turn the page and Up and Down show another enemy.",
            Entries = _ => []
        });
    }

    private bool ExecuteBestiaryAction(MenuAction action)
    {
        if (ExecuteBestiaryRegionAction(action))
        {
            return true;
        }
        if (action.Kind != BestiaryOpenAction)
        {
            return false;
        }
        bestiaryEntryModel = int.Parse(action.Value, NumberStyles.None, CultureInfo.InvariantCulture);
        bestiaryLevel = null;
        bestiaryPage = BestiaryPage.Record;
        lastBestiaryEntryId = BestiaryEntryId(bestiaryEntryModel);
        return true;
    }

    private bool NavigateBestiaryEntry(MenuInput input)
    {
        if (!IsBestiaryEntry)
        {
            return false;
        }
        switch (input)
        {
            case MenuInput.Cancel:
                ReleaseBestiaryModels();
                Back();
                if (ScreenId == BestiaryListScreen && lastBestiaryEntryId is { } id && Entries.ToList().FindIndex(entry => entry.Id == id) is >= 0 and int index)
                {
                    _selections[ScreenId] = index;
                }
                return true;
            case MenuInput.Left or MenuInput.Right:
                ChangeBestiaryLevel(input == MenuInput.Left ? -1 : 1);
                return true;
            case MenuInput.PageLeft or MenuInput.PageRight:
                int pages = Enum.GetValues<BestiaryPage>().Length;
                bestiaryPage = (BestiaryPage)(((int)bestiaryPage + (input == MenuInput.PageLeft ? pages - 1 : 1)) % pages);
                BestiaryChanged();
                return true;
            case MenuInput.Up or MenuInput.Down:
                ShowNextBestiaryEnemy(input == MenuInput.Up ? -1 : 1);
                return true;
            case MenuInput.PageUp or MenuInput.PageDown:
                TurnBestiaryModel(input == MenuInput.PageUp ? -1 : 1);
                return true;
            case MenuInput.Confirm:
                ToggleBestiaryModelTurning();
                BestiaryChanged();
                return true;
            case MenuInput.Alternate:
                if (bestiaryLevel is not null)
                {
                    bestiaryLevel = null;
                    BestiaryChanged();
                }
                return true;
            default:
                return true;
        }
    }

    private void ChangeBestiaryLevel(int delta)
    {
        int level = Math.Clamp(BestiaryLevel + delta, BestiaryLowestLevel, BestiaryHighestLevel);
        if (level != BestiaryLevel)
        {
            bestiaryLevel = level;
            BestiaryChanged();
        }
    }

    /// <summary>Moves to the previous or next enemy that has been encountered, in Bestiary order.</summary>
    private void ShowNextBestiaryEnemy(int direction)
    {
        BestiaryProfile progress = ReadBestiaryProgress?.Invoke() ?? new();
        BestiaryMenuEnemy[] known = [.. BestiaryRegionEnemies(ReadBestiaryCatalog?.Invoke() ?? []).Where(enemy => Known(progress, enemy))];
        int current = Array.FindIndex(known, enemy => enemy.ModelId == bestiaryEntryModel);
        if (known.Length < 2 || current < 0)
        {
            return;
        }
        bestiaryEntryModel = known[(current + direction + known.Length) % known.Length].ModelId;
        lastBestiaryEntryId = BestiaryEntryId(bestiaryEntryModel);
        BestiaryChanged();
    }

    private void BestiaryChanged()
    {
        _view = null;
        SoundRequested?.Invoke(MenuSound.Move);
    }

    private UiElement BuildBestiaryEntry()
    {
        TargetScanData? data = BestiaryScanData();
        float textScale = FontPreferences.TextScale / 100f * FontPreferences.UiFontSize / 24f;
        int model = bestiaryEntryModel;
        bool scanned = data is not null && (ReadBestiaryProgress?.Invoke() ?? new()).Find(model) is { Scanned: true };
        bool portrait = scanned && BestiaryPortraitAvailable?.Invoke(model) == true;
        string unscanned = SystemText("bestiary.scan.model.locked", "Scan this enemy to see it here.");
        string empty = SystemText("bestiary.select", "Select an enemy.");
        return new BestiaryEntryElement(data, textScale, localizeInterface, empty, (canvas, theme, bounds) =>
        {
            // Scanned enemies show their battle model; the portrait stands in only when the model cannot be shown.
            if (scanned && DrawBestiaryModel(canvas, theme, bounds, model))
            {
                return;
            }
            if (portrait)
            {
                // Portraits are 32 × 48; keep that shape at the largest size that fits.
                float scale = Math.Min(bounds.Width * 0.8f / 32, bounds.Height * 0.8f / 48);
                canvas.Image(new UiImageSource(UiImageKind.EnemyPortrait, model), new UiRect(bounds.X + (bounds.Width - 32 * scale) / 2, bounds.Y + (bounds.Height - 48 * scale) / 2, 32 * scale, 48 * scale));
            }
            else if (data is { MaskStats: true })
            {
                BestiaryEntryElement.Centered(canvas, "???", bounds.Height * 0.16f, bounds with { Height = bounds.Height * 0.6f }, new UiColor(186, 202, 224));
                BestiaryEntryElement.Centered(canvas, unscanned, bounds.Height * 0.05f, bounds with { Y = bounds.Y + bounds.Height * 0.6f, Height = bounds.Height * 0.15f }, new UiColor(140, 160, 184));
            }
        }) { Id = "bestiary-entry" };
    }

    /// <summary>The Scan screen for the enemy being shown, with ??? wherever the player has not learned the answer yet.</summary>
    internal TargetScanData? BestiaryScanData()
    {
        BestiaryMenuEnemy? enemy = (ReadBestiaryCatalog?.Invoke() ?? []).FirstOrDefault(candidate => candidate.ModelId == bestiaryEntryModel);
        BestiaryEnemyProgress? progress = (ReadBestiaryProgress?.Invoke() ?? new()).Find(bestiaryEntryModel);
        if (enemy is null || progress is not { Encountered: true })
        {
            return null;
        }
        int level = BestiaryLevel;
        TargetScanData scan = ReadBestiaryScan?.Invoke(enemy.ModelId, level)
            ?? new TargetScanData(SystemText("battle.scan.title", "Scan"), enemy.Name, "", level, null, null, 0, 0, 0, 0, 0, 0, [], []);
        scan = scan with
        {
            Title = FormatSystemText("bestiary.entry.number", "No. {0}", Code(enemy.ModelId)),
            Name = enemy.IsComplete(progress) ? scan.Name + " " + BestiaryStar : scan.Name,
            Level = level,
            Drops = null,
            Side = BestiarySide(enemy, progress, level)
        };
        if (!progress.Scanned)
        {
            scan = scan with
            {
                Description = SystemText("bestiary.scan.locked", "Use Scan on this enemy to learn its stats, elements and status resistances."),
                Hp = null,
                MaximumHp = null,
                Elements = [],
                Statuses = [],
                MaskStats = true
            };
        }
        return scan;
    }

    private TargetScanSide BestiarySide(BestiaryMenuEnemy enemy, BestiaryEnemyProgress progress, int level)
    {
        string unknown = SystemText("bestiary.unknown.name", "???");
        string Tier(BestiaryMenuTier tier) => FormatSystemText("bestiary.detail.tier", "Lv {0}–{1}", Number(tier.FirstLevel), Number(tier.LastLevel));
        string heading = bestiaryPage switch
        {
            BestiaryPage.Drops => SystemText("bestiary.page.drops", "Drops"),
            BestiaryPage.Mug => SystemText("bestiary.page.mug", "Mug"),
            BestiaryPage.Draw => SystemText("bestiary.page.draw", "Draw"),
            BestiaryPage.Devour => SystemText("bestiary.page.devour", "Devour"),
            _ => SystemText("bestiary.page.record", "Record")
        };
        heading = FormatSystemText("bestiary.page", "{0} {1}/{2}", heading, Number((int)bestiaryPage + 1), Number(Enum.GetValues<BestiaryPage>().Length));
        string? summary = null;
        List<TargetScanSideSection> sections = [];
        BestiaryMenuTier? current = enemy.Tiers.FirstOrDefault(tier => tier.Contains(level));
        switch (bestiaryPage)
        {
            case BestiaryPage.Drops:
                // Like the battle Scan, amounts and chances show; a name shows once the party has won that item from this enemy.
                if (current is not null && current.Drops.Length != 0 && current.Drops.All(item => item.Chance is not null))
                {
                    summary = TargetScanScreen.ChanceText(current.Drops.Sum(item => item.Chance!.Value));
                }
                sections.AddRange(enemy.Tiers.Select(tier => new TargetScanSideSection(Tier(tier), tier.Contains(level), Items(tier.Drops, progress.DroppedItems))));
                break;
            case BestiaryPage.Mug:
                summary = FormatSystemText("bestiary.count", "{0}/{1}", Number(enemy.MugIds.Count(progress.StolenItems.Contains)), Number(enemy.MugIds.Count()));
                sections.AddRange(enemy.Tiers.Select(tier => new TargetScanSideSection(Tier(tier), tier.Contains(level), Items(tier.MugItems, progress.StolenItems))));
                break;
            case BestiaryPage.Draw:
                int spells = enemy.Tiers.SelectMany(tier => tier.Draws).Select(spell => spell.Id).Distinct().Count();
                int drawn = enemy.Tiers.SelectMany(tier => tier.Draws).Select(spell => spell.Id).Distinct().Count(progress.DrawnMagic.Contains);
                summary = FormatSystemText("bestiary.count", "{0}/{1}", Number(drawn), Number(spells));
                sections.AddRange(enemy.Tiers.Select(tier => new TargetScanSideSection(Tier(tier), tier.Contains(level),
                    [.. tier.Draws.Select(spell => progress.DrawnMagic.Contains(spell.Id) ? new TargetScanSideRow(spell.Name) : new TargetScanSideRow(unknown, Muted: true))])));
                break;
            case BestiaryPage.Devour:
                // One effect per tier; the description shows once the party has Devoured this enemy and received it.
                summary = enemy.DevourIds.Any()
                    ? FormatSystemText("bestiary.count", "{0}/{1}", Number(enemy.DevourIds.Count(progress.DevourEffects.Contains)), Number(enemy.DevourIds.Count()))
                    : SystemText("bestiary.devour.none", "N/A");
                sections.AddRange(enemy.Tiers.Select(tier => new TargetScanSideSection(Tier(tier), tier.Contains(level), tier.Devour is not { } devour ? []
                    : [progress.DevourEffects.Contains(devour.Id) ? new TargetScanSideRow(devour.Name) : new TargetScanSideRow(unknown, Muted: true)])));
                break;
            default:
                sections.AddRange(BestiaryRecord(enemy, progress));
                break;
        }
        return new(heading, summary, sections)
        {
            CurrentLabel = SystemText("battle.scan.current", "Current"),
            // The keys come from the player's bindings for the current device, so remapped controls and gamepads read right.
            Hints =
            [
                FormatSystemText("bestiary.hint.level", "{0} / {1}: Level", CurrentBindingText(ControlAction.MoveLeft), CurrentBindingText(ControlAction.MoveRight)),
                FormatSystemText("bestiary.hint.page", "{0} / {1}: Page · {2} / {3}: Enemy", CurrentBindingText(ControlAction.RotateLeft), CurrentBindingText(ControlAction.RotateRight),
                    CurrentBindingText(ControlAction.MoveUp), CurrentBindingText(ControlAction.MoveDown)),
                bestiaryLevel is null ? SystemText("bestiary.hint.party", "Showing your party's level") : FormatSystemText("bestiary.hint.reset", "{0}: Back to your party's level", CurrentBindingText(ControlAction.Card)),
                .. progress.Scanned ? [FormatSystemText("bestiary.hint.turn", "{0}: Stop / start turning", CurrentBindingText(ControlAction.Confirm))] : Array.Empty<string>()
            ]
        };

        TargetScanSideRow[] Items(IEnumerable<BestiaryMenuItem> items, SortedSet<int> received) =>
            [.. items.Select(item => new TargetScanSideRow(received.Contains(item.ItemId) ? item.Name : unknown, "×" + Number(item.Quantity), item.Chance is { } chance ? TargetScanScreen.ChanceText(chance) : null, item.Rare, Muted: !received.Contains(item.ItemId)))];
    }

    private IEnumerable<TargetScanSideSection> BestiaryRecord(BestiaryMenuEnemy enemy, BestiaryEnemyProgress progress)
    {
        string yes = SystemText("bestiary.yes", "Yes");
        string no = SystemText("bestiary.no", "No");
        TargetScanSideRow RecordCount(string key, string label, IEnumerable<int> all, SortedSet<int> received)
        {
            int total = all.Count();
            int got = all.Count(received.Contains);
            return new(SystemText(key, label), Value: FormatSystemText("bestiary.count", "{0}/{1}", Number(got), Number(total)), Muted: got < total);
        }
        yield return new TargetScanSideSection(SystemText("bestiary.record.progress", "Progress"), false,
        [
            new TargetScanSideRow(SystemText("bestiary.record.defeated", "Defeated"), Value: Number(progress.Defeats)),
            RecordCount("bestiary.record.drops", "Drops", enemy.DropIds, progress.DroppedItems),
            RecordCount("bestiary.record.mug", "Mug items", enemy.MugIds, progress.StolenItems),
            new TargetScanSideRow(SystemText("bestiary.record.scanned", "Scanned"), Value: progress.Scanned ? yes : no, Muted: !progress.Scanned)
        ]);
        TargetScanSideRow[] card = enemy.Card is null
            ? [new TargetScanSideRow(SystemText("bestiary.card.none", "Cannot become a card"), Muted: true)]
            : !progress.Carded
                ? [new TargetScanSideRow(SystemText("bestiary.unknown.name", "???"), Muted: true), new TargetScanSideRow(SystemText("bestiary.card.locked", "Use Card on it to reveal"), Muted: true)]
                : enemy.RareCard is { } rare
                    ? [new TargetScanSideRow(enemy.Card), new TargetScanSideRow(rare, Value: SystemText("bestiary.card.rare.label", "Rare"), Rare: true)]
                    : [new TargetScanSideRow(enemy.Card)];
        if (enemy.DevourIds.Any())
        {
            card = [.. card, RecordCount("bestiary.record.devour", "Devoured", enemy.DevourIds, progress.DevourEffects)];
        }
        yield return new TargetScanSideSection(SystemText("bestiary.record.card", "Card"), false, card);
        BestiaryProfile profile = ReadBestiaryProgress?.Invoke() ?? new();
        IReadOnlyList<BestiaryMenuEnemy> catalog = ReadBestiaryCatalog?.Invoke() ?? [];
        yield return new TargetScanSideSection(SystemText("screen.bestiary.title", "Bestiary"), false,
        [
            new TargetScanSideRow(SystemText("bestiary.record.found", "Found"), Value: FormatSystemText("bestiary.count", "{0}/{1}", Number(catalog.Count(item => Known(profile, item))), Number(catalog.Count))),
            new TargetScanSideRow(SystemText("bestiary.record.complete", "Complete ★"), Value: FormatSystemText("bestiary.count", "{0}/{1}", Number(catalog.Count(item => item.IsComplete(profile.Find(item.ModelId)))), Number(catalog.Count))),
            new TargetScanSideRow(SystemText("bestiary.record.total", "Total defeated"), Value: Number(profile.Enemies.Values.Sum(item => item.Defeats)))
        ]);
    }

    /// <summary>Draws the Scan screen across the whole menu.</summary>
    private sealed class BestiaryEntryElement(TargetScanData? data, float textScale, Func<string, string, string>? localize, string empty, Action<IUiCanvas, UiTheme, UiRect> drawModel) : UiElement
    {
        internal TargetScanData? Data => data;

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Fill(Bounds, new UiColor(0, 0, 0));
            if (data is null)
            {
                // Nothing to show (no enemy chosen or no battle data): say so rather than leave a blank screen.
                Centered(canvas, empty, Math.Max(12, Bounds.Height * 0.04f), Bounds, theme.Foreground);
                return;
            }
            TargetScanScreen.Draw(canvas, theme, new BattleHudLayout(Bounds), textScale, data, localize, bounds => drawModel(canvas, theme, bounds));
        }

        internal static void Centered(IUiCanvas canvas, string text, float size, UiRect bounds, UiColor color)
        {
            float measured = canvas.MeasureText(text, size, float.PositiveInfinity).Width;
            if (measured > bounds.Width * 0.9f && measured > 0)
            {
                size *= bounds.Width * 0.9f / measured;
                measured = bounds.Width * 0.9f;
            }
            canvas.Text(text, size, bounds with { X = bounds.X + (bounds.Width - measured) / 2, Width = measured + 1 }, color, UiAlignment.Center, UiTextFlow.SingleLine);
        }
    }
}
