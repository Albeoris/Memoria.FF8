using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private bool IsOriginalMenuPage => !ScreenId.StartsWith("debug-", StringComparison.Ordinal) && !ScreenId.StartsWith("mods", StringComparison.Ordinal) && !IsNamingScreen && !UseHostControls && CurrentScreen.Layout != MenuLayout.BattleHud;

    private UiElement BuildMain()
    {
        bool navigationLeft = MainPartyNavigationLeft;
        int partyColumn = navigationLeft ? 1 : 0;
        var page = Grid([1.05f, 6.55f, 1], navigationLeft ? [1.1f, 3] : [3, 1.1f], 6);
        Place(page, Help(), 0, partyColumn);
        MenuCharacter?[] party = MainPartyCards();
        MenuCharacter[] reserveCharacters = CharacterChoices.Where(character => !character.InParty).ToArray();
        int activeCards = Math.Max(3, party.Length);
        int activeColumns = activeCards > 4 ? 2 : 1;
        int activeRows = (activeCards + activeColumns - 1) / activeColumns;
        int reserveRows = (reserveCharacters.Length + 1) / 2;
        float[] partyRows = activeColumns == 1 ? [.. Enumerable.Repeat(3f / activeRows, activeRows), 3] : Enumerable.Repeat(1f, activeRows).ToArray();
        if (activeColumns == 2 && reserveRows > 0)
        {
            partyRows = [.. partyRows, reserveRows * 0.7f];
        }
        var partyArea = Grid(partyRows, Enumerable.Repeat(1f, activeColumns).ToArray(), 0);
        partyArea.Margin = new UiThickness(20, 0, 10, 0);
        Place(page, partyArea, 1, partyColumn);
        for (int index = 0; index < activeCards; index++)
        {
            MenuCharacter? character = party.ElementAtOrDefault(index);
            var row = Grid([1], activeColumns > 1 ? [0.75f, 2.5f] : [0.75f, 1.7f, 1.15f, 2.7f], 5);
            Place(row, Portrait(character), 0);
            if (activeColumns > 1 && character is { } member)
            {
                var identity = Grid([1, 1], [1], 0);
                var heading = Grid([1], [3, 1], 4);
                Place(heading, Label(member.Name, 19), 0);
                Place(heading, Label(FormatSystemText("ui.buildmain.label.lv", "Lv {0}", Number(member.Level)), 16), 0, 1);
                Place(identity, heading, 0);
                Place(identity, HitPointLabel(FormatSystemText("ui.buildmain.label.hp.template", "HP {0}", Hp(member)), 16, member), 1);
                Place(row, identity, 0, 1);
            }
            else if (activeColumns == 1)
            {
                Place(row, Label(character?.Name ?? "", activeCards == 4 ? 25 : 28), 0, 1);
                Place(row, Label(character is null ? "" : FormatSystemText("ui.buildmain.label.lv", "Lv {0}", Number(character.Level)), activeCards == 4 ? 21 : 23), 0, 2);
                UiLabel hp = HitPointLabel(character is null ? "" : FormatSystemText("ui.buildmain.label.hp.template", "HP {0}", Hp(character)), activeCards == 4 ? 21 : 23, character);
                if (Ff7Settings && character?.MagicPointsReadout is { } mp)
                {
                    var vitals = Grid([1, 1], [1], 0);
                    Place(vitals, hp, 0);
                    Place(vitals, Label(mp, 19), 1);
                    Place(row, vitals, 0, 3);
                }
                else
                {
                    Place(row, hp, 0, 3);
                }
            }
            UiPanel status = Panel(null, row);
            status.Id = "party-status-" + index;
            Place(partyArea, MainPartyCard(index, character, status), index / activeColumns, index % activeColumns);
        }
        if (activeColumns == 1 || reserveRows > 0)
        {
            var reserves = Grid(Enumerable.Repeat(1f, activeColumns == 1 ? Math.Max(3, reserveRows) : reserveRows).ToArray(), [1, 1], 3);
            for (int index = 0; index < reserveCharacters.Length; index++)
            {
                MenuCharacter character = reserveCharacters[index];
                var member = Grid([1, 1], [0.75f, 2.5f], 3);
                Place(member, Portrait(character), 0, 0, 2);
                Place(member, Label(character.Name, 26), 0, 1);
                Place(member, Label(FormatSystemText("ui.buildmain.label.lv.hp", "Lv {0}   HP {1}", Number(character.Level), character.HpDisplay ?? Number(character.CurrentHp)), 20), 1, 1);
                Place(reserves, MainPartyCard(null, character, member), index / 2, index % 2);
            }
            Place(partyArea, Panel(null, reserves), activeRows, 0, 1, activeColumns);
        }
        var sidebar = Grid([6.3f, 0.3f, 1.4f], [1], 0);
        Place(page, sidebar, 0, 1 - partyColumn, 3);
        float commandRowHeight = CanRequestExit && TextScale <= 1 && !FontPreferences.ActiveAppearanceStyle.ComfortableRows ? Math.Min(40, 480f / (Entries.Count * TextScale)) : 40;
        Place(sidebar, Panel(null, Commands(commandRowHeight, 29)), 0);
        Place(page, Panel(null, Label(Data.Location, 29)), 2, partyColumn);
        string time = Data.PlayTime.HasValue ? $"{(int)Data.PlayTime.Value.TotalHours:00}:{Data.PlayTime.Value.Minutes:00}" : "--:--";
        List<string> readouts = [FormatSystemText("ui.buildmain.details.play", "PLAY  {0}", time)];
        if (Data.ShowSeeDRank)
        {
            readouts.Add(FormatSystemText("ui.buildmain.details.seed", "SeeD  {0}", Number(Data.SeeDRank)));
        }
        readouts.Add(FormatSystemText("ui.buildmain.details.g", "{0}G", Number(Data.Currency)));
        Place(sidebar, Panel(null, Readouts(readouts, 23)), 2);
        return page;
    }

    private UiElement NativeMenuHeader(string title, UiElement? commands = null, bool fullWidthCommands = false)
    {
        var header = Grid([0.85f, 1.15f], [3, 1.1f], 3);
        Place(header, Panel(null, commands ?? new UiElement()), 0, 0, 1, fullWidthCommands ? 2 : 1);
        if (!fullWidthCommands)
        {
            Place(header, Panel(null, Label(title, 27)), 0, 1);
        }
        UiElement help = Help();
        Place(header, help, 1, 0, 1, 2);
        return header;
    }

    private UiElement NativeCommandStrip()
    {
        UiElement commands = Commands(38, 24);
        if (commands is UiList list)
        {
            list.Orientation = UiOrientation.Horizontal;
        }
        return commands;
    }

    private UiElement BuildJunction()
    {
        if (ScreenId is "junction-magic" or "junction-stock" or "junction-element" or "junction-status")
        {
            return BuildMagicJunction();
        }
        if (ScreenId is "junction-command" or "junction-ability" or "junction-command-choice" or "junction-ability-choice")
        {
            return BuildAbilityJunction();
        }
        var page = Grid([1.45f, 2.7f, 1.8f], [1], 4);
        UiElement tabs;
        bool choosingCategory = ScreenId is "junction-options" or "junction-off" or "junction-auto";
        if (ScreenId == "junction" || choosingCategory)
        {
            tabs = NativeCommandStrip();
            if (choosingCategory && tabs is UiList categories)
            {
                categories.FontSize = 20 * TextScale;
                categories.TextInset = 26 * TextScale;
            }
        }
        else
        {
            var strip = new UiGrid { Columns = 4, Gap = 0 };
            string[] names = ["Junction", "Off", "Auto", "Ability"];
            string[] destinations = ["junction-options", "junction-off", "junction-auto", "junction-command"];
            for (int index = 0; index < names.Length; index++)
            {
                string destination = destinations[index];
                strip.Children.Add(new UiButton { Text = names[index], FontSize = 24 * TextScale, DrawBackground = false, HighlightSelection = false, Click = () => Push(destination) });
            }
            tabs = strip;
        }
        Place(page, NativeMenuHeader(SystemText("ui.buildjunction.nativemenuheader.junction", "Junction"), tabs, choosingCategory), 0);
        var body = Grid([1], [3, 1.1f], 4);
        Place(page, body, 1);
        var character = Grid([2.1f, 0.7f], [1], 4);
        Place(body, character, 0);
        var identity = Grid([1], [0.9f, 3], 10);
        identity.Margin = new UiThickness(20, 0, 0, 0);
        Place(character, identity, 0);
        UiImage portrait = Portrait(Character);
        Place(identity, portrait, 0);
        var summary = Grid([1, 1, 1], [1], 0);
        Place(identity, summary, 0, 1);
        Place(summary, Label(Character?.Name ?? "--", 30), 0);
        Place(summary, Label(FormatSystemText("ui.buildjunction.label.lv", "Lv      {0}", Number(Character?.Level)), 25), 1);
        Place(summary, Label(FormatSystemText("ui.buildjunction.label.hp.template", "HP    {0}", (Character is null ? "--" : Hp(Character))), 25), 2);
        var experience = Grid([1, 1], [1.6f, 1.4f], 0);
        Place(character, experience, 1);
        Place(experience, Label(SystemText("ui.buildjunction.label.current.exp", "Current EXP"), 22), 0);
        Place(experience, Label(FormatSystemText("ui.buildjunction.label.p.template", "{0}p", Number(Character?.Experience)), 22), 0, 1);
        Place(experience, Label(SystemText("ui.buildjunction.label.next.level", "Next LEVEL"), 22), 1);
        Place(experience, Label(FormatSystemText("ui.buildjunction.label.p.template", "{0}p", Number(Character?.NextLevelExperience)), 22), 1, 1);
        bool choosingEntity = ScreenId != "junction" && !choosingCategory;
        if (choosingEntity)
        {
            UiPanel selection = Panel(SystemText("ui.buildjunction.panel.junction", "JUNCTION"), Commands(31, 21));
            selection.Id = "junction-selection";
            Place(body, selection, 0, 1);
        }
        else
        {
            Place(body, Panel(SystemText("ui.buildjunction.panel.command", "COMMAND"), Readouts(Character?.Commands.Take(4).ToArray() ?? ["--"], 25)), 0, 1);
        }
        var footer = Grid([1], choosingEntity ? [3, 1.1f] : [1], 4);
        var stats = Grid([1], [1, 1], 12);
        Place(stats, StatColumn(["HP", "Str", "Vit", "Mag", "Spr"]), 0);
        Place(stats, StatColumn(["", "Spd", "Eva", "Hit", "Luck"]), 0, 1);
        UiPanel status = Panel(null, stats);
        status.Id = "junction-stats";
        Place(footer, status, 0);
        if (choosingEntity)
        {
            Place(footer, Panel(null, JunctionSelectionDetails()), 0, 1);
        }
        Place(page, footer, 2);
        return page;
    }

    private UiElement BuildMagicJunction()
    {
        if (IsEffectJunctionPage)
        {
            var effectPage = Grid([1.35f, 6.3f], [1], 4);
            Place(effectPage, NativeMenuHeader(SystemText("ui.buildmagicjunction.nativemenuheader.junction", "Junction"), Label(SystemText("ui.buildmagicjunction.label.magic", "Magic"), 25)), 0);
            Place(effectPage, BuildEffectJunction(false), 1);
            return effectPage;
        }
        var page = Grid([1.35f, 0.8f, 5.5f], [1], 4);
        Place(page, NativeMenuHeader(SystemText("ui.buildmagicjunction.nativemenuheader.junction", "Junction"), Label(SystemText("ui.buildmagicjunction.label.magic", "Magic"), 25)), 0);
        Place(page, Panel(null, Label(FormatSystemText("ui.buildmagicjunction.label.lv.hp", "{0}    Lv {1}    HP {2}", Character?.Name ?? "--", Number(Character?.Level), (Character is null ? "--" : Hp(Character))), 24)), 1);
        var body = Grid([1], [1, 1], 4);
        Place(page, body, 2);
        bool choosingSpell = ScreenId == "junction-stock";
        Place(body, Panel(choosingSpell ? SystemText("ui.buildmagicjunction.panel.magic.stock", "MAGIC STOCK") : SystemText("ui.buildmagicjunction.panel.junction", "JUNCTION"), Commands(29, 21)), 0, choosingSpell ? 1 : 0);
        IReadOnlyDictionary<string, int>? preview = choosingSpell && SelectedEntry is { Enabled: true, Action.Kind: "junction-magic" or "junction-magic-reassign" } entry ? Character?.JunctionPreview?.Invoke(_junctionSlot, entry.Action.SubjectId) : null;
        var details = Grid([0.7f, 5, 0.65f], [1], 2);
        string selection = choosingSpell ? $"{_junctionSlot}    {SelectedEntry?.Label ?? "--"}" : SelectedEntry?.Label ?? "--";
        Place(details, Label(selection, 21), 0);
        var stats = Grid(Enumerable.Repeat(1f, 9).ToArray(), [1], 0);
        string[] names = ["HP", "Str", "Vit", "Mag", "Spr", "Spd", "Eva", "Hit", "Luck"];
        for (int index = 0; index < names.Length; index++)
        {
            string name = names[index];
            var row = Grid([1], [0.7f, 1.8f, 2.1f], 3);
            Place(stats, row, index);
            Place(row, JunctionSlotLabel(name, name, 21), 0);
            Place(row, JunctionSlotLabel(name, Character?.Junctions.GetValueOrDefault(name, "----") ?? "----", 20), 0, 1);
            int? current = name == "HP" ? Character?.MaximumHp : Character?.Stats.TryGetValue(name, out int value) == true ? value : null;
            int? projected = preview?.TryGetValue(name, out int next) == true ? next : null;
            string display = Number(current);
            if (projected is int after && current is int before && after != before)
            {
                display += $" → {after}";
            }
            UiLabel label = Label(display, 20);
            label.Id = "junction-value-" + name;
            if (projected is int changed && current is int previous && changed != previous)
            {
                label.Color = changed > previous ? new UiColor(120, 190, 255) : new UiColor(255, 120, 120);
            }
            Place(row, label, 0, 2);
        }
        Place(details, stats, 1);
        Place(details, choosingSpell ? Label(SystemText("ui.buildmagicjunction.label.current.preview.confirm.to.apply", "Current → Preview    Confirm to apply"), 17) : JunctionAbilityPageLink(), 2);
        Place(body, Panel(SystemText("ui.buildmagicjunction.panel.status", "STATUS"), details), 0, choosingSpell ? 0 : 1);
        return page;
    }

    private UiElement JunctionSelectionDetails()
    {
        if (ScreenId == "junction-gf")
        {
            MenuGuardianForce? force = Data.GuardianForces.FirstOrDefault(value => value.Id == SelectedEntry?.Id);
            var details = Grid([1, 1, 1, 1], [1], 0);
            details.Id = "junction-gf-details";
            Place(details, Label(force?.Name ?? "--", 18), 0);
            Place(details, Label(force is null ? "--" : FormatSystemText("ui.junctionselectiondetails.label.lv.hp", "Lv {0}    HP {1} / {2}", Number(force.Level), Number(force.CurrentHp), Number(force.MaximumHp)), 18), 1);
            Place(details, Label(SystemText("ui.junctionselectiondetails.label.learning", "Learning"), 18), 2);
            UiLabel learning = Label(force?.Learning ?? "--", 18);
            learning.Id = "junction-gf-learning";
            Place(details, learning, 3);
            return details;
        }
        return Lines([Character?.Name ?? "--", FormatSystemText("ui.junctionselectiondetails.details.hp.template", "HP  {0}", (Character is null ? "--" : Hp(Character))), "" + (SelectedEntry?.Help ?? CurrentScreen.Help)], 18);
    }

    private UiElement StatColumn(string[] names)
    {
        var column = Grid(Enumerable.Repeat(1f, names.Length).ToArray(), [1], 0);
        for (int index = 0; index < names.Length; index++)
        {
            string name = names[index];
            var row = Grid([1], [0.8f, 2.2f, 0.9f], 4);
            Place(column, row, index);
            if (name.Length == 0)
            {
                continue;
            }
            Place(row, JunctionSlotLabel(name, StatText(name), 23), 0);
            Place(row, JunctionSlotLabel(name, Character?.Junctions.GetValueOrDefault(name, "----") ?? "----", 23), 0, 1);
            string value = name == "HP" ? Number(Character?.MaximumHp) : Character?.Stats.TryGetValue(name, out int stat) == true ? stat.ToString() : "--";
            Place(row, Label(value, 23), 0, 2);
        }
        return column;
    }

    private UiLabel JunctionSlotLabel(string slot, string text, float fontSize)
    {
        UiLabel label = Label(text, fontSize);
        label.Muted = !IsDemo && Character?.AvailableJunctionSlots.Contains(slot) != true;
        return label;
    }

    private const float ItemListRowHeight = 37;
    private const float ItemListFontSize = 25;

    private UiList ItemStockList(string id, IList<string> names, IList<UiImageSource?> icons)
    {
        UiList list = MenuList(id, ItemListRowHeight, ItemListFontSize);
        list.Items = names;
        list.Images = icons;
        list.ShowSelection = false;
        return list;
    }

    private UiElement BuildItemPage()
    {
        bool rootPage = ScreenId == "item";
        bool targetPage = ScreenId == "item-target";
        var page = Grid([1.2f, 5], [1], 4);
        UiElement strip = InventoryNavigation("item");
        Place(page, NativeMenuHeader(SystemText("ui.builditempage.nativemenuheader.item", "Item"), strip), 0);
        var body = Grid([1], [1, 1], 4);
        Place(page, body, 1);
        if (ScreenId is "item-battle-order" or "item-battle-position")
        {
            UiList items = Commands(ItemListRowHeight, ItemListFontSize);
            items.PageSize = BattleItemArrangementMenu.RowsPerPage;
            items.FitPageRows = true;
            items.WrapPages = true;
            items.Images = Data.BattleItemRows.Select(item => item.Icon).ToList();
            UiElement stock = InventoryQuantities(items, Data.BattleItemRows.Select(item => item.Name).ToList(), Data.BattleItemRows.Select(item => item.Quantity.ToString()).ToList());
            Place(body, Panel(SystemText("ui.item.battle-order", "Battle order"), stock), 0);
            string prompt = ScreenId == "item-battle-position"
                ? FormatSystemText("ui.item.battle-order.move", "Move {0} to the selected position.", Data.BattleItemRows.FirstOrDefault(item => item.Id == BattleOrderSource)?.Name)
                : SystemText("ui.item.battle-order.source", "Choose a battle item to move.");
            Place(body, Panel(null, Label(prompt, 22, UiTextFlow.Wrap)), 0, 1);
            return page;
        }
        UiElement inventory;
        if (!rootPage && !targetPage)
        {
            inventory = Commands(ItemListRowHeight, ItemListFontSize);
        }
        else
        {
            inventory = ItemStockList("inventory-preview", Data.Items.Select(value => value.Name).ToList(), Data.Items.Select(value => value.Icon).ToList());
        }
        if (inventory is UiList inventoryList && ScreenId != "item-target")
        {
            inventory = InventoryQuantities(inventoryList, Data.Items.Select(value => value.Name).ToList(), Data.Items.Select(value => value.Quantity.ToString()).ToList());
        }
        Place(body, Panel(SystemText("ui.builditempage.panel.item", "ITEM"), inventory), 0);
        var right = Grid([3, 1], [1], 3);
        Place(body, right, 0, 1);
        UiElement characters = targetPage ? Commands(47, 25) : InventoryParty();
        Place(right, Panel(SystemText("ui.builditempage.panel.name.hp", "NAME                 HP"), characters), 0);
        uint statuses = targetPage && SelectedEntry is { } target ? CommandTargetCharacter(target)?.SavedStatuses ?? 0 : 0;
        Place(right, Panel(SystemText("ui.builditempage.panel.status", "STATUS"), new StatusIconsElement(statuses, 22 * TextScale)), 1);
        return page;
    }

    private UiElement InventoryNavigation(string rootScreen)
    {
        bool root = ScreenId == rootScreen;
        IReadOnlyList<MenuEntry> entries = LocalizeSystemEntries(_screens[rootScreen].Entries(this));
        UiList strip = MenuList(root ? "commands" : "inventory-navigation", 38, 24);
        strip.Orientation = UiOrientation.Horizontal;
        strip.WrapNavigation = root;
        strip.Items = entries.Select(entry => entry.Label).ToList();
        strip.EnabledItems = entries.Select(entry => entry.Enabled).ToList();
        strip.HighlightSelection = false;
        strip.ShowSelection = root;
        strip.FocusChanged = focused => strip.ShowSelection = root || focused;
        strip.SelectedIndex = root ? SelectedIndex : _selections.GetValueOrDefault(rootScreen);
        strip.SelectionChanged = root ? index => Select(index, entries.Count) : null;
        strip.Confirmed = index =>
        {
            if (index < 0 || index >= entries.Count)
            {
                return;
            }
            if (root)
            {
                Activate(index);
            }
            else
            {
                _selections[rootScreen] = index;
                MenuEntry entry = entries[index];
                string previousScreen = ScreenId;
                int previousHistoryCount = _history.Count;
                Activate(entry);
                if (entry.Enabled && entry.Destination is not null && (entry.Action is null || !actionRejected) && _history.Count > previousHistoryCount && _history.TryPeek(out string? pushedSource) && pushedSource == previousScreen)
                {
                    while (_history.TryPeek(out string? source) && source.StartsWith(rootScreen + "-", StringComparison.Ordinal))
                    {
                        _history.Pop();
                    }
                }
            }
        };
        return strip;
    }

    private UiElement InventoryParty()
    {
        MenuCharacter[] characters = Data.Characters.Where(character => character.InParty).ToArray();
        var party = Grid(Enumerable.Repeat(1f, Math.Max(6, characters.Length)).ToArray(), [1], 2);
        for (int index = 0; index < characters.Length; index++)
        {
            MenuCharacter character = characters[index];
            var row = Grid([1], [1.8f, 1], 4);
            Place(row, Label(character.Name, 25), 0);
            Place(row, Label(character.HpDisplay ?? Number(character.CurrentHp), 25), 0, 1);
            Place(party, row, index);
        }
        return party;
    }
}
