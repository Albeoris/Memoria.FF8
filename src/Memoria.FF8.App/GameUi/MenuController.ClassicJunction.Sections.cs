using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private const float ClassicJunctionEffectPanelLeft = 280;
    private static readonly string[] ClassicJunctionStatSlots = ["HP", "Str", "Vit", "Mag", "Spr", "Spd", "Eva", "Hit", "Luck"];
    private static readonly UiColor ClassicJunctionIncrease = new(125, 193, 252);
    private static readonly UiColor ClassicJunctionDecrease = new(255, 133, 119);

    private void BuildClassicJunctionAbilities(UiAnchorPanel page)
    {
        bool editing = ScreenId.EndsWith("-choice", StringComparison.Ordinal);
        bool command = ScreenId is "junction-command" or "junction-command-choice";
        BuildClassicJunctionCharacter(page, showVitals: false);
        AddClassicJunctionSection(page, "classic-junction-command-slots", BuildClassicJunctionAbilitySlots("junction-command", editing), 0, 198, 435, 216, SystemText("ui.buildabilityjunction.panel.command", "COMMAND"));
        AddClassicJunctionSection(page, "classic-junction-ability-slots", BuildClassicJunctionAbilitySlots("junction-ability", editing), 0, 414, 435, 216, SystemText("ui.buildabilityjunction.panel.ability", "ABILITY"));

        string choiceScreen = command ? "junction-command-choice" : "junction-ability-choice";
        IReadOnlyList<MenuEntry> candidates = editing ? Entries : _screens[choiceScreen].Entries(this);
        int start = editing ? SelectedIndex / 11 * 11 : 0;
        string caption = command ? SystemText("ui.buildabilityjunction.panel.command", "COMMAND") : SystemText("ui.buildabilityjunction.panel.ability", "ABILITY");
        AddClassicJunctionSection(page, "classic-junction-ability-pool", BuildClassicJunctionRows(candidates, start, 11, editing, reserveCursorSpace: true), 435, 150, 405, 480, caption);
    }

    private UiElement BuildClassicJunctionAbilitySlots(string screen, bool editing)
    {
        IReadOnlyList<MenuEntry> slots = _screens[screen].Entries(this);
        UiGrid rows = Grid([1, 1, 1, 1], [1], 0);
        for (int index = 0; index < Math.Min(4, slots.Count); index++)
        {
            int slot = index;
            MenuEntry entry = slots[slot];
            UiElement item = ClassicJunctionRow(entry.Label, EntryImage(entry), null, muted: !entry.Enabled);
            if (editing)
            {
                item.Margin = new UiThickness(ClassicJunctionCursorInset, 0, 4, 0);
            }
            else
            {
                bool active = screen == ScreenId;
                string id = active ? ClassicJunctionChoiceId(slot) : $"classic-junction-inactive-{screen}-{slot}";
                item = ClassicJunctionChoice(entry, slot, item, confirm =>
                {
                    if (active || confirm)
                    {
                        SelectClassicJunctionAbilitySlot(screen, slot, confirm);
                    }
                }, id);
            }
            Place(rows, item, slot);
        }
        return rows;
    }

    private void BuildClassicJunctionMagic(UiAnchorPanel page)
    {
        bool picking = ScreenId == "junction-stock";
        string magicPage = ClassicJunctionMagicPage;
        BuildClassicJunctionCharacter(page);
        BuildClassicJunctionCommands(page);
        AddClassicJunctionSection(page, "classic-junction-stats", new UiElement(), 0, 414, 840, 216);
        // The effect tables cover the right side of the hint frame on the status page.
        BuildClassicJunctionPageTabs(page, magicPage, !picking);
        UiAnchorPanel incoming = BuildClassicJunctionMagicLayer(magicPage, !picking);
        int direction = ClassicJunctionMagicPageDirection;
        if (ClassicJunctionPreviousMagicPage is { } previous && direction != 0)
        {
            const float travel = 400;
            float progress = ClassicJunctionTransitionProgress;
            float edge = ClassicJunctionContentWidth * (direction > 0 ? 1 - progress : progress);
            PlaceClassicJunctionMagicLayer(page, BuildClassicJunctionMagicLayer(previous, false), "classic-junction-outgoing-slots", direction > 0 ? 0 : edge, direction > 0 ? edge : ClassicJunctionContentWidth, -direction * travel * progress);
            PlaceClassicJunctionMagicLayer(page, incoming, "classic-junction-incoming-slots", direction > 0 ? edge : 0, direction > 0 ? ClassicJunctionContentWidth : edge, direction * travel * (1 - progress));
        }
        else
        {
            page.Children.Add(incoming);
        }
        BuildClassicJunctionStock(page, picking);
    }

    private UiAnchorPanel BuildClassicJunctionMagicLayer(string magicPage, bool interactive)
    {
        UiAnchorPanel layer = new() { Id = "classic-junction-slots", HitTestBackground = false };
        if (magicPage == "junction-magic")
        {
            PlaceClassicJunction(layer, BuildClassicJunctionStats(interactive, selectingMagic: true), 8, 417, 824, 210);
        }
        else
        {
            bool elemental = magicPage == "junction-element";
            BuildClassicJunctionEffects(layer, elemental, interactive);
        }
        return layer;
    }

    private static void PlaceClassicJunctionMagicLayer(UiAnchorPanel page, UiAnchorPanel layer, string id, float left, float right, float offset)
    {
        const float top = 342;
        float width = right - left;
        if (width <= 0)
        {
            return;
        }
        float height = ClassicJunctionContentHeight - top;
        UiAnchorPanel clip = new() { Id = id, HitTestBackground = false };
        layer.Anchors = new UiAnchors((offset - left) / width, -top / height, (ClassicJunctionContentWidth + offset - left) / width, 1);
        clip.Children.Add(layer);
        PlaceClassicJunction(page, clip, left, top, width, height);
    }

    private void BuildClassicJunctionStock(UiAnchorPanel page, bool picking)
    {
        IReadOnlyList<MenuEntry> entries = picking ? Entries : _screens["junction-stock"].Entries(this);
        var stock = Grid([4, 1], [1], 0);
        int pageSize = ClassicJunctionStockPageSize;
        var rows = Grid(Enumerable.Repeat(1f, pageSize).ToArray(), [1], 0);
        int start = picking ? SelectedIndex / pageSize * pageSize : 0;
        for (int index = start; index < Math.Min(start + pageSize, entries.Count); index++)
        {
            MenuEntry entry = entries[index];
            MenuMagic? spell = CommandMagic(entry);
            string? quantity = spell is null ? null : Number(spell.Quantity);
            UiElement item = ClassicJunctionRow(spell?.Name ?? entry.Label, EntryImage(entry), quantity, muted: picking && !entry.Enabled);
            Place(rows, picking ? ClassicJunctionChoice(entry, index, item) : item, index - start);
        }
        Place(stock, rows, 0);
        Place(stock, BuildClassicJunctionPageControls(start, pageSize, entries.Count, picking), 1);
        AddClassicJunctionSection(page, "classic-junction-stock", stock, 135, 150, 300, 192, ClassicJunctionText(50, SystemText("ui.buildmagicjunction.panel.magic.stock", "MAGIC STOCK")));
    }

    private UiElement BuildClassicJunctionPageControls(int start, int pageSize, int count, bool active)
    {
        int pageCount = Math.Max(1, (count + pageSize - 1) / pageSize);
        var controls = Grid([1], [1, 2, 1], 0);
        Place(controls, ClassicJunctionPageButton("\u2039", active && start > 0, () => Navigate(MenuInput.PageUp)), 0);
        Place(controls, ClassicJunctionDisplay($"{start / pageSize + 1} / {pageCount}", 15), 0, 1);
        Place(controls, ClassicJunctionPageButton("\u203a", active && start + pageSize < count, () => Navigate(MenuInput.PageDown)), 0, 2);
        return controls;
    }

    private void BuildClassicJunctionPageTabs(UiAnchorPanel page, string magicPage, bool enabled)
    {
        string[] screens = ["junction-status", "junction-element", "junction-magic"];
        string[] labels = [
            ClassicJunctionText(34, SystemText("ui.buildeffectjunction.effectpanel.st.a.d", "ST-A/D")),
            ClassicJunctionText(36, SystemText("ui.buildeffectjunction.effectpanel.el.a.d", "EL-A/D")),
            ClassicJunctionText(38, SystemText("ui.buildmagicjunction.panel.status", "Stats"))
        ];
        int current = Array.IndexOf(screens, magicPage);
        UiGrid links = new() { Gap = 0 };
        links.RowDefinitions.Add(UiGridLength.Star());
        links.ColumnDefinitions.Add(UiGridLength.Pixel(142.5f));
        links.ColumnDefinitions.Add(UiGridLength.Pixel(ClassicJunctionEffectPanelLeft - 8 - 142.5f));
        for (int index = 0; index < screens.Length; index++)
        {
            if (index == current)
            {
                continue;
            }
            string target = screens[index];
            int column = index < current ? index : index - 1;
            int arrow = (index - current) switch
            {
                -2 => 125,
                -1 => 124,
                1 => 126,
                _ => 127
            };
            UiButton link = ClassicJunctionPageButton("", enabled, () => SelectClassicJunctionMagicPage(target));
            var content = Grid([1], [1], 0);
            content.Padding = new UiThickness(12, 0, 4, 0);
            content.ColumnDefinitions.Insert(0, UiGridLength.Pixel(column == 0 ? 20 : 25));
            Place(content, new UiImage { Source = new UiImageSource(UiImageKind.Icon, arrow), Width = 20, Height = 20, VerticalAlignment = UiAlignment.Center }, 0);
            UiLabel caption = ClassicJunctionDisplay(labels[index], 23);
            caption.Muted = !enabled;
            Place(content, caption, 0, 1);
            link.Children.Add(content);
            Place(links, link, 0, column);
        }
        AddClassicJunctionSection(page, "classic-junction-pages", links, 0, 345, 435, 66);
    }

    private UiButton ClassicJunctionPageButton(string label, bool enabled, Action choose)
    {
        return new UiButton { Text = label, FontSize = ClassicJunctionFontSize(19), DrawBackground = false, HighlightSelection = false, PointerSize = 0, TextInset = 6, Enabled = enabled, Click = choose };
    }

    private UiElement BuildClassicJunctionStats(bool interactive = false, bool selectingMagic = false)
    {
        bool picking = selectingMagic && ScreenId == "junction-stock";
        MenuEntry? spell = picking && SelectedEntry is { Enabled: true, Action.Kind: "junction-magic" or "junction-magic-reassign" } ? SelectedEntry : null;
        IReadOnlyDictionary<string, int>? preview = spell?.Action is { } action ? Character?.JunctionPreview?.Invoke(_junctionSlot, action.SubjectId) : null;
        var rows = Grid([1, 1, 1, 1, 1], [1, 1], 8);
        for (int index = 0; index < ClassicJunctionStatSlots.Length; index++)
        {
            string slot = ClassicJunctionStatSlots[index];
            MenuEntry? entry = interactive ? Entries.ElementAtOrDefault(index) : null;
            bool available = entry?.Enabled ?? (IsDemo || Character?.AvailableJunctionSlots.Contains(slot) == true);
            int? before = slot == "HP" ? Character?.MaximumHp : Character?.Stats.TryGetValue(slot, out int current) == true ? current : null;
            int? after = preview?.TryGetValue(slot, out int next) == true ? next : null;
            string suffix = slot is "Eva" or "Hit" ? "%" : "";
            string junctioned = picking && slot == _junctionSlot && spell is not null ? CommandMagic(spell)?.Name ?? "----" : Character?.Junctions.GetValueOrDefault(slot, "----") ?? "----";
            var row = Grid([1], [1, 2.45f, 1.3f], 4);
            UiLabel caption = ClassicJunctionDisplay((picking && slot == _junctionSlot ? "\u203a " : "") + ClassicJunctionStatText(slot), 23);
            caption.Muted = !available;
            UiLabel material = ClassicJunctionDisplay(junctioned, 23);
            material.Muted = !available;
            Place(row, caption, 0);
            Place(row, material, 0, 1);
            UiElement value = ClassicJunctionProjectedValue("junction-value-" + slot, before, after, suffix, 27);
            value.Margin = new UiThickness(0, 0, index < 5 ? 0 : 17, 0);
            Place(row, value, 0, 2);
            UiElement item = entry is null ? row : ClassicJunctionChoice(entry, index, row);
            if (entry is null)
            {
                item.Margin = new UiThickness(32, 0, 4, 0);
            }
            Place(rows, item, index < 5 ? index : index - 4, index < 5 ? 0 : 1);
        }
        UiGrid badges = new() { Gap = 0 };
        badges.RowDefinitions.Add(UiGridLength.Star());
        badges.ColumnDefinitions.Add(UiGridLength.Pixel(216));
        string[] effectSlots = ["ST-Atk", "ST-Def 1", "Elem-Atk", "Elem-Def 1"];
        for (int index = 0; index < effectSlots.Length; index++)
        {
            badges.ColumnDefinitions.Add(UiGridLength.Pixel(40));
            string slot = effectSlots[index];
            bool learned = IsDemo || Character?.AvailableJunctionSlots.Contains(slot) == true;
            UiImage badge = new() { Id = "classic-junction-badge-" + slot, Source = new UiImageSource(UiImageKind.Icon, 296 + index, Palette: learned ? 2 : 7), Width = 40, Height = 40, HorizontalAlignment = UiAlignment.Center, VerticalAlignment = UiAlignment.Center };
            Place(badges, badge, 0, index + 1);
        }
        badges.ColumnDefinitions.Add(UiGridLength.Star());
        Place(rows, badges, 0, 1);
        return rows;
    }

    private void BuildClassicJunctionEffects(UiAnchorPanel layer, bool elemental, bool interactive)
    {
        bool picking = ScreenId == "junction-stock";
        string prefix = elemental ? "Elem" : "ST";
        MenuEntry? spell = picking && SelectedEntry is { Enabled: true, Action.Kind: "junction-magic" or "junction-magic-reassign" } ? SelectedEntry : null;
        MenuJunctionEffects? current = Character?.JunctionEffects;
        MenuJunctionEffects? preview = spell?.Action is { } action ? Character?.JunctionEffectsPreview?.Invoke(_junctionSlot, action.SubjectId) : null;
        IReadOnlyList<MenuJunctionPercentage> before = (elemental ? current?.Elements : current?.Statuses) ?? [];
        IReadOnlyList<MenuJunctionPercentage> after = (elemental ? preview?.Elements : preview?.Statuses) ?? [];

        IReadOnlyList<MenuEntry> effectSlots = interactive ? Entries : _screens[elemental ? "junction-element" : "junction-status"].Entries(this);
        var slots = Grid([1, 1, 1, 1, 1], [1], 0);
        for (int index = 0; index < effectSlots.Count; index++)
        {
            string slot = effectSlots[index].Id;
            MenuEntry? entry = interactive ? effectSlots[index] : null;
            string material = picking && slot == _junctionSlot && spell is not null ? CommandMagic(spell)?.Name ?? "----" : Character?.Junctions.GetValueOrDefault(slot, "----") ?? "----";
            var row = Grid([1], [1.1f, 1], 8);
            bool muted = !(entry?.Enabled ?? (IsDemo || Character?.AvailableJunctionSlots.Contains(slot) == true));
            UiLabel label = ClassicJunctionDisplay((picking && slot == _junctionSlot ? "\u203a " : "") + ClassicJunctionStatText(slot), 21);
            UiLabel junctioned = ClassicJunctionDisplay(material, 21);
            label.Muted = muted;
            junctioned.Muted = muted;
            Place(row, new ClassicJunctionFittedLabel(label), 0);
            Place(row, new ClassicJunctionFittedLabel(junctioned), 0, 1);
            UiElement item = entry is null ? row : ClassicJunctionChoice(entry, index, row);
            if (entry is null)
            {
                item.Margin = new UiThickness(32, 0, 4, 0);
            }
            Place(slots, item, index);
        }
        PlaceClassicJunction(layer, slots, 8, 417, 264, 210);

        bool attack = picking ? _junctionSlot.EndsWith("-Atk", StringComparison.Ordinal) : SelectedIndex == 0;
        int[] effects = JunctionEffectIndices(elemental, attack).Where(index => index < before.Count).ToArray();
        int columnRows = Math.Max(1, (effects.Length + 1) / 2);
        var values = Grid(Enumerable.Repeat(1f, columnRows).ToArray(), [1, 1], 2);
        for (int index = 0; index < effects.Length; index++)
        {
            int effectIndex = effects[index];
            MenuJunctionPercentage value = before[effectIndex];
            MenuJunctionPercentage? projected = after.ElementAtOrDefault(effectIndex);
            var row = Grid([1], [1], 8);
            row.ColumnDefinitions.Add(UiGridLength.Auto);
            int icon = (elemental ? 288 : 272) + effectIndex;
            Place(row, ClassicJunctionRow(value.Name, new UiImageSource(UiImageKind.Icon, icon), null, fitText: true), 0);
            string kind = attack ? "attack" : "defense";
            bool signedDefense = elemental && !attack && Character?.JunctionEffects?.UsesSignedElementalDefense == true;
            Place(row, ClassicJunctionProjectedValue($"junction-{prefix}-{kind}-{effectIndex}", attack ? value.Attack : value.Defense, attack ? projected?.Attack : projected?.Defense, "%", 15, signedDefense), 0, 1);
            Place(values, row, index % columnRows, index / columnRows);
        }
        string caption = (elemental, attack) switch
        {
            (true, true) => ClassicJunctionStatText("Elem-Atk"),
            (true, false) => ClassicJunctionStatText("Elem-Def 1"),
            (false, true) => ClassicJunctionStatText("ST-Atk"),
            _ => ClassicJunctionStatText("ST-Def 1")
        };
        float top = elemental ? 423 : attack ? 363 : 342;
        float height = elemental ? 201 : ClassicJunctionContentHeight - top;
        AddClassicJunctionSection(layer, "classic-junction-effect-values", values, ClassicJunctionEffectPanelLeft, top, 545, height, caption);
    }

    private UiElement ClassicJunctionProjectedValue(string id, int? before, int? after, string suffix, float fontSize, bool signedDefense = false)
    {
        string Format(int? number) => signedDefense && number is int defense ? ElementalDefensePercentage(defense) : Number(number) + (number.HasValue ? suffix : "");
        string value = Format(before);
        bool changes = after.HasValue && before.HasValue && after != before;
        if (changes)
        {
            value += " \u2192 " + Format(after);
        }
        UiLabel label = ClassicJunctionNumber(value, fontSize);
        label.Id = id;
        if (signedDefense && (after ?? before) < 0)
        {
            label.Color = ClassicJunctionDecrease;
            return new ClassicJunctionFittedLabel(label);
        }
        if (changes)
        {
            label.Color = after > before ? ClassicJunctionIncrease : ClassicJunctionDecrease;
            return ElementalDefenseReadout(new ClassicJunctionFittedLabel(label), signedDefense && (after ?? before) > 100);
        }
        return ElementalDefenseReadout(label, signedDefense && before > 100);
    }

    private sealed class ClassicJunctionFittedLabel : UiElement
    {
        private readonly UiLabel label;
        private readonly float preferredSize;

        public ClassicJunctionFittedLabel(UiLabel label)
        {
            this.label = label;
            preferredSize = label.FontSize;
            Children.Add(label);
        }

        public override UiSize Measure(UiSize available)
        {
            label.FontSize = preferredSize;
            return base.Measure(available);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            label.FontSize = preferredSize;
            UiSize available = new(float.PositiveInfinity, bounds.Height);
            float width = label.Measure(available).Width;
            while (width > bounds.Width && bounds.Width > 0 && label.FontSize > 1)
            {
                // Glyph widths can round at the output scale, so check the fitted size with the current renderer.
                label.FontSize = Math.Max(1, Math.Min(label.FontSize - 1, label.FontSize * bounds.Width / width));
                width = label.Measure(available).Width;
            }
            width = Math.Min(width, bounds.Width);
            float left = label.HorizontalAlignment == UiAlignment.End ? bounds.Right - width : bounds.X;
            label.Arrange(new UiRect(left, bounds.Y, width, bounds.Height));
        }
    }
}
