using System.Collections.Immutable;
using System.Globalization;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class TargetScanScreenTests
{
    [Theory]
    [InlineData(false, false, "Текущее имя")]
    [InlineData(false, true, "Текущее имя")]
    [InlineData(true, false, "{Char Rinoa}")]
    public void ScanHeadingExpandsResourceNamesAndKeepsPlayerNamesLiteral(bool isPlayer, bool hasOverride, string expected)
    {
        using InMemoryResourceSource source = new(new("test", GameDataEdition.Classic, [], "en"));
        NativeBattlePreparedScanActor actor = new(113, "{Char Rinoa}", isPlayer, hasOverride);
        NativeBattlePreparedScan scan = new(null!, null!, null!, ImmutableDictionary<int, NativeBattlePreparedScanExtra>.Empty, ImmutableDictionary<byte, ImmutableArray<byte>>.Empty, null, null, actor);
        var (name, _) = new LocalizationBattlePresentation(new ResourceService(source)).TargetScanText(scan, actor, 129, new Dictionary<int, string> { [1] = "Текущее имя" });
        Assert.Equal(expected, name);
    }

    [Fact]
    public void Scan_shows_signed_resistance_with_the_same_colors_as_battle_hints()
    {
        NativeBattlePreparedScanActor actor = new(16, "Target", false, false);
        byte[] status = Enumerable.Repeat((byte)100, 40).ToArray();
        status[6] = 90;
        status[24] = 200;
        NativeBattleScanTargetData facts = new(32, 7, 320, 800, 11, 22, 33, 44, 55, 66, [700, 850, 800, 800, 800, 800, 900, 1000], [.. status]);
        TargetScanData scan = Ff8TargetScan.Create(null, facts, actor.Name, "", "en", (key, original) => original);

        Assert.Equal(new[] { -100, 50, 0, 0, 0, 0, 100, 200 }, scan.Elements.Select(row => row.Percent));
        Assert.Equal(new TargetScanResistance("Eject", BattleStatusSymbolArtwork.Source(NativeStatusId.Eject), 100), scan.Statuses[^1]);
        Assert.Equal(-10, scan.Statuses.Single(row => row.Name == "Zombie").Percent);

        RecordingCanvas canvas = new();
        TargetScanScreen.Draw(canvas, new VectorUiTheme(), new(new UiRect(0, 0, 960, 672)), 1, scan, null);
        Assert.Equal(new[] { "Str", "Vit", "Spd" }, StatLabels(591));
        Assert.Equal(new[] { "Mag", "Spr", "Eva" }, StatLabels(623));
        var theme = new VectorUiTheme();
        Assert.Equal(BattleResistanceTone.Favorable.Color(theme), ColorOf("Fire"));
        Assert.Equal(ColorOf("Fire"), ColorOf((-1m).ToString("P0", CultureInfo.CurrentCulture)));
        Assert.Equal(ColorOf("Fire"), ColorOf("Zombie"));
        Assert.Equal(ColorOf("Fire"), ColorOf("Vit 0"));
        Assert.Equal(theme.Foreground, ColorOf("Ice"));
        Assert.Equal(theme.Muted, ColorOf("Water"));
        Assert.Equal(theme.Muted, ColorOf("Eject"));
        Assert.Equal(BattleResistanceTone.Warning.Color(theme), ColorOf("Holy"));
        Assert.Contains(new UiImageSource(UiImageKind.Icon, TargetScanScreen.HolyIcon), canvas.Images);
        foreach (NativeStatusId symbol in new[] { NativeStatusId.Doom, NativeStatusId.Petrifying, NativeStatusId.Vit0, NativeStatusId.Eject })
        {
            Assert.Contains(new UiImageSource(UiImageKind.StatusSymbol, (int)symbol), canvas.Images);
        }

        string[] StatLabels(float y) => canvas.Texts.Where(row => row.Bounds.Y == y && char.IsLetter(row.Value[0])).Select(row => row.Value).ToArray();
        UiColor ColorOf(string text) => Assert.Single(canvas.Texts, row => row.Value == text).Color;
    }

    [Fact]
    public void Known_enemy_scan_uses_live_stats_and_resistances_with_masked_vitals()
    {
        NativeScannedModels history = new(NativeInputConfiguration.OriginalInitHash, [0, 0, 0, 0, 0]);
        BattleSession battle = new(new BattleDefinition
        {
            NativeScannedModels = history.Add(16),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true },
                new()
                {
                    Id = "known", Name = "Known", ModelId = 16, Level = 7, CurrentHp = 320, MaximumHp = 800,
                    Attack = 11, Defense = 22, Magic = 44, Spirit = 55, Speed = 33, Evasion = 66,
                    ExpandedEnemyBaseStatistics = [11, 22, 44, 55, 33, 66],
                    NativeStatusResistances = Enumerable.Repeat((byte)100, 40).ToArray()
                },
                new() { Id = "unknown", Name = "Unknown", ModelId = 17 }
            ]
        }, BattleAtbMode.TurnBased);
        BattleCombatant known = battle.Combatants.Single(actor => actor.Id == "known");
        Assert.Null(battle.ReadKnownEnemyScan(battle.Combatants.Single(actor => actor.Id == "unknown")));

        using InMemoryResourceSource source = new(new("test", GameDataEdition.Classic, [], "en"));
        LocalizationBattlePresentation localization = new(new ResourceService(source));
        const string description = "Current monster description.";
        NativeBattleScanTextResources text = new([.. new ushort[33]], [.. NativeTextEncoding.Create("en").GetBytes(description), 0])
        {
            KernelMiscOffsets = [.. Enumerable.Repeat(ushort.MaxValue, 0x6D)],
            KernelMiscBytes = [],
            KernelMiscDirectoryFileOffset = 0,
            KernelMiscTextFileOffset = 0
        };
        TargetScanData before = ReadScan(maskVitals: true);
        known.CurrentHp = 280;
        known.SetNativeStatMultiplier(0, 20);
        known.SetNativeElementDefense(0, 700);
        known.MutableNativeStatusResistances[1] = 150;
        TargetScanData after = ReadScan(maskVitals: true);

        Assert.Equal("Known", after.Name);
        Assert.Equal(description, after.Description);
        Assert.Equal(11, before.Strength);
        Assert.Equal((22, 22, 33, 44, 55, 66), (after.Strength, after.Vitality, after.Speed, after.Magic, after.Spirit, after.Evasion));
        Assert.Equal(0, before.Elements[0].Percent);
        Assert.Equal(-100, after.Elements[0].Percent);
        Assert.Equal(0, before.Statuses.Single(row => row.Name == "Poison").Percent);
        Assert.Equal(50, after.Statuses.Single(row => row.Name == "Poison").Percent);
        Assert.Null(after.Level);
        Assert.Null(after.Hp);
        Assert.Null(after.MaximumHp);

        UiRect gauge = new(673, 47, 260, 7);
        RecordingCanvas masked = Draw(after);
        Assert.Contains(masked.Texts, row => row.Value == "Lv ???");
        Assert.Contains(masked.Texts, row => row.Value == "HP ???? / ????");
        Assert.DoesNotContain(gauge, masked.Fills);
        RecordingCanvas revealed = Draw(ReadScan(maskVitals: false));
        Assert.Contains(revealed.Texts, row => row.Value == "Lv 7");
        Assert.Contains(revealed.Texts, row => row.Value == "HP 280 / 800");
        Assert.Contains(gauge, revealed.Fills);
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        Assert.Empty(battle.ScanKnowledge.Observations);

        TargetScanData ReadScan(bool maskVitals)
        {
            NativeBattlePreparedScanActor actor = Assert.IsType<NativeBattlePreparedScanActor>(battle.ReadKnownEnemyScan(known));
            NativeBattleScanTargetData facts = Assert.IsType<NativeBattleScanTargetData>(actor.TargetData);
            var (name, textDescription) = localization.TargetScanText(text, actor, facts.DescriptionIndex, new Dictionary<int, string>());
            return Ff8TargetScan.Create(text, facts, name, textDescription, "en", (_, original) => original, maskVitals);
        }

        static RecordingCanvas Draw(TargetScanData scan)
        {
            RecordingCanvas canvas = new();
            TargetScanScreen.Draw(canvas, new VectorUiTheme(), new(new UiRect(0, 0, 960, 672)), 1, scan, null);
            return canvas;
        }
    }

    [Fact]
    public void Installed_scan_uses_the_allocated_enemy_description_and_standard_element_labels()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVIII installation.");
        using GameAssets game = new(directory!);
        using IResourceSource source = GameDataSourceFactory.Open(directory!);
        NativeBattlePreparedScanActor actor = new(88, "Edea", false, false);
        NativeBattlePreparedScan prepared = new(null!, null!, null!, ImmutableDictionary<int, NativeBattlePreparedScanExtra>.Empty, ImmutableDictionary<byte, ImmutableArray<byte>>.Empty, game.ReadNativeScanTextResources(), null, actor);
        NativeBattleScanTargetData facts = new(104, 7, 320, 800, 11, 22, 33, 44, 55, 66, [800, 800, 800, 800, 800, 800, 800, 800], []);
        var (name, description) = new LocalizationBattlePresentation(new ResourceService(source)).TargetScanText(prepared, actor, facts.DescriptionIndex);
        TargetScanData scan = Ff8TargetScan.Create(prepared.Resources, facts, name, description, "en", (key, original) => original);
        Assert.Equal("Edea", scan.Name);
        Assert.Contains("sorceress", scan.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new[] { "Fire", "Ice", "Thunder", "Earth", "Poison", "Wind", "Water", "Holy" }, scan.Elements.Select(row => row.Name));
    }

    [Fact]
    public void Reused_scan_labels_follow_language_and_catalog_without_reusing_vitals()
    {
        using InMemoryResourceSource source = new(new("test", GameDataEdition.Classic, [], "en"));
        ResourceService uiResources = new(source);
        Ff8TargetScan.Projection projection = new();
        byte[] resistances = Enumerable.Repeat((byte)100, 40).ToArray();
        NativeBattleScanTargetData first = new(32, 7, 320, 800, 11, 22, 33, 44, 55, 66, [700], [.. resistances]);
        TargetScanData initial = projection.Read(null, first, "First", "First description.", uiResources, "en");
        resistances[1] = 170;
        NativeBattleScanTargetData second = first with { DescriptionIndex = 33, Hp = 150, Strength = 31, ElementDefenses = [900], StatusResistances = [.. resistances] };
        TargetScanData moved = projection.Read(null, second, "Second", "Second description.", uiResources, "en");

        Assert.Equal("Scan", moved.Title);
        Assert.Equal("Second", moved.Name);
        Assert.Equal("Second description.", moved.Description);
        Assert.Equal(150, moved.Hp);
        Assert.Equal(31, moved.Strength);
        Assert.Equal(100, Assert.Single(moved.Elements).Percent);
        Assert.Equal(70, moved.Statuses.Single(status => status.Name == "Poison").Percent);
        Assert.Equal(320, initial.Hp);
        Assert.Equal(-100, Assert.Single(initial.Elements).Percent);
        Assert.Equal(0, initial.Statuses.Single(status => status.Name == "Poison").Percent);

        TargetScanData localized = projection.Read(null, second, "Second", "", uiResources, "ru", maskVitals: true);
        TargetScanData uncached = Ff8TargetScan.Create(null, second, "Second", "", "en",
            (key, original) => SystemTextCatalog.TranslateCatalogKey(uiResources.Localize, key, original, "ru"), maskVitals: true);
        Assert.Equal(uncached.Title, localized.Title);
        Assert.Equal(uncached.Elements, localized.Elements);
        Assert.Equal(uncached.Statuses, localized.Statuses);
        Assert.Null(localized.Hp);
        Assert.Null(localized.MaximumHp);

        string titleKey = SystemTextCatalog.KeysForSemanticId("battle.scan.title")[0];
        uiResources.PrepareLocalization(new LocalizationCatalog(new Dictionary<string, LocalizationValue>
        {
            [titleKey] = new("Changed scan title", "test", "test")
        })).Commit();
        Assert.Equal("Changed scan title", projection.Read(null, second, "Second", "", uiResources, "ru").Title);
        TargetScanData hidden = projection.Read(null, second with { ElementDefenses = [], StatusResistances = [] }, "Hidden", "", uiResources, "ru");
        Assert.Empty(hidden.Elements);
        Assert.Empty(hidden.Statuses);
    }

    [Fact]
    public void Description_reflows_explicit_line_breaks_across_the_full_panel()
    {
        const string description = "В сумерках \r\n ящер прячется\nсреди\n\nкамней.\rУтром он\t ищет воду\nу старой башни.";
        TargetScanData scan = new("Scan", "Ящер", description, 1, 100, 100, 1, 2, 3, 4, 5, 6, [], []);
        RecordingCanvas canvas = new();

        TargetScanScreen.Draw(canvas, new VectorUiTheme(), new(new UiRect(0, 0, 960, 672)), 1, scan, null);

        var drawn = Assert.Single(canvas.Texts, entry => entry.Bounds.Y == 470);
        Assert.Equal("В сумерках ящер прячется среди камней. Утром он ищет воду у старой башни.", drawn.Value);
        Assert.Equal(409, drawn.Bounds.Width);
        Assert.Equal(19, drawn.FontSize);
        Assert.Equal(UiTextFlow.Wrap, drawn.Flow);
    }

    [Fact]
    public void Long_description_uses_the_largest_text_that_fits_the_panel()
    {
        string description = string.Join(' ', Enumerable.Repeat("A long monster description.", 13));
        TargetScanData scan = new("Scan", "Target", description, 1, 100, 100, 1, 2, 3, 4, 5, 6, [], []);
        RecordingCanvas canvas = new();

        TargetScanScreen.Draw(canvas, new VectorUiTheme(), new(new UiRect(0, 0, 960, 672)), 1, scan, null);

        var drawn = Assert.Single(canvas.Texts, entry => entry.Bounds.Y == 470);
        Assert.True(canvas.MeasureText(description, drawn.FontSize, drawn.Bounds.Width).Height <= drawn.Bounds.Height);
        Assert.True(canvas.MeasureText(description, drawn.FontSize + 0.1f, drawn.Bounds.Width).Height > drawn.Bounds.Height);
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(960, 672)]
    [InlineData(1920, 720)]
    public void Scan_fits_three_drop_bands_beside_the_model_and_resistances(int width, int height)
    {
        UiRect viewport = new(12, 24, width, height);
        TargetScanData data = ScanWithDrops();
        RecordingCanvas canvas = new();
        UiRect model = default;
        TargetScanScreen.Draw(canvas, new VectorUiTheme(), new(viewport), 1, data, null, bounds => model = bounds);

        Assert.All(canvas.Texts, cell =>
        {
            Assert.True(cell.Bounds.X >= viewport.X && cell.Bounds.Right <= viewport.Right);
            Assert.True(cell.Bounds.Y >= viewport.Y && cell.Bounds.Bottom <= viewport.Bottom);
        });
        var title = Assert.Single(canvas.Texts, cell => cell.Value == "Drops");
        var rate = Assert.Single(canvas.Texts, cell => cell.Value == 0.75.ToString("0.0%", CultureInfo.CurrentCulture));
        var current = Assert.Single(canvas.Texts, cell => cell.Value == "Current");
        Assert.Equal(rate.Color, current.Color);
        Assert.Equal(rate.Color, Assert.Single(canvas.Texts, cell => cell.Value == "Lv 20–29").Color);
        Assert.True(title.Bounds.Right < rate.Bounds.X);
        Assert.True(model.Right < Assert.Single(canvas.Texts, cell => cell.Value == "Fire").Bounds.X);
        Assert.True(Assert.Single(canvas.Texts, cell => cell.Value == "Poison").Bounds.Right < title.Bounds.X);
        if (width == 1280)
        {
            Assert.InRange(model.X - viewport.X, 8, 9);
            Assert.InRange(viewport.Right - rate.Bounds.Right, 19, 20);
        }

        var rows = canvas.Texts.Where(cell => cell.Bounds.X >= title.Bounds.X && cell.Value.StartsWith('×')).ToArray();
        Assert.Equal(12, rows.Length);
        foreach (var quantity in rows)
        {
            var cells = canvas.Texts.Where(cell => cell.Bounds.X >= title.Bounds.X && cell.Bounds.Y == quantity.Bounds.Y).ToArray();
            Assert.Equal(3, cells.Length);
            Assert.True(cells[0].Bounds.Right < quantity.Bounds.X);
            Assert.True(quantity.Bounds.Right < cells[2].Bounds.X);
            Assert.Equal(UiTextFlow.SingleLine, cells[0].Flow);
            Assert.Equal(0.125.ToString("0.0%", CultureInfo.CurrentCulture), cells[2].Value);
            Assert.Equal(quantity.Value is "×3" or "×4" ? new UiColor(255, 218, 141) : title.Color, cells[2].Color);
        }
        Assert.Equal(3, canvas.Texts.Count(cell => cell.Value == "????"));
    }

    [Fact]
    public void Long_drop_names_scroll_inside_their_cells_without_moving_other_values()
    {
        TargetScanData data = ScanWithDrops();
        BattleHudLayout layout = new(new UiRect(0, 0, 1280, 720));
        VectorUiTheme theme = new();
        RecordingCanvas cells = new();
        TargetScanScreen.Draw(cells, theme, layout, 1, data, null);
        using SKBitmap frame = new(1280, 720);
        using BattlePreviewCanvas renderer = new(frame, gameDirectory: string.Empty);
        SKColor[] initial = Draw(0);
        SKColor[] paused = Draw(1);
        SKColor[] moving = Draw(3);

        foreach (var cell in cells.Texts.Where(cell => cell.Bounds.X >= 1024))
        {
            bool longName = cell.Value.StartsWith("Long", StringComparison.Ordinal);
            Assert.False(Changed(cell.Bounds, paused));
            Assert.Equal(longName, Changed(cell.Bounds, moving));
        }

        SKColor[] Draw(double seconds)
        {
            frame.Erase(SKColors.Black);
            renderer.BeginFrame(TimeSpan.FromSeconds(seconds));
            TargetScanScreen.Draw(renderer, theme, layout, 1, data, null);
            return frame.Pixels;
        }

        bool Changed(UiRect bounds, SKColor[] pixels)
        {
            for (int y = (int)bounds.Y; y < bounds.Bottom; y++)
            {
                for (int x = (int)bounds.X; x < bounds.Right; x++)
                {
                    int index = y * frame.Width + x;
                    if (pixels[index] != initial[index])
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    private static TargetScanData ScanWithDrops()
    {
        TargetScanDrop[] entries =
        [
            new("Long translated name for an item", 1, 0.125),
            new("Longer translated name for another item", 2, 0.125, 1),
            new("????", 3, 0.125, 2),
            new("Ring", 4, 0.125, 3)
        ];
        TargetScanDrops drops = new(0.75, [new("1–19", false, entries), new("20–29", true, entries), new("30+", false, entries)]);
        return new("Scan", "Target", "Description", 22, 100, 100, 1, 2, 3, 4, 5, 6, [new("Fire", null, 0)], [new("Poison", null, 0)], drops);
    }

    private sealed class RecordingCanvas : IUiCanvas
    {
        public List<(string Value, UiRect Bounds, UiColor Color, float FontSize, UiTextFlow Flow)> Texts { get; } = [];
        public List<UiImageSource> Images { get; } = [];
        public List<UiRect> Fills { get; } = [];

        public UiSize MeasureText(string text, float fontSize, float maximumWidth)
        {
            float width = text.Length * fontSize / 2;
            float lines = Math.Max(1, MathF.Ceiling(width / maximumWidth));
            return new(Math.Min(width, maximumWidth), lines * fontSize);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color)
        {
            Text(text, fontSize, bounds, color, UiAlignment.Start, UiTextFlow.Auto);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment, UiTextFlow flow)
        {
            if (!string.IsNullOrEmpty(text))
            {
                Texts.Add((text, bounds, color, fontSize, flow));
            }
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment) => Text(text, fontSize, bounds, color);
        public void Image(UiImageSource source, UiRect bounds) => Images.Add(source);
        public void Fill(UiRect bounds, UiColor color) => Fills.Add(bounds);
        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness) { }
        public void MenuPointer(UiRect bounds) { }
        public void PushClip(UiRect bounds) { }
        public void PopClip() { }
    }
}
