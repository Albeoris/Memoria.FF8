using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private UiLabel? ff7Time;

    internal bool IsFf7PartyPage => ScreenId switch
    {
        "main" => Ff7Settings,
        "shop" or "shop-buy" or "shop-sell" or "shop-purchase" or "shop-sale" => _screens.ContainsKey("shop-sale"),
        "ff7-enemy-integration" => false,
        _ => ScreenId.StartsWith("ff7-", StringComparison.Ordinal)
    };

    internal UiElement BuildFf7Items(string? movingItem = null)
    {
        bool actions = ScreenId == "ff7-item-commands";
        bool arranging = ScreenId == "ff7-arrange";
        bool special = ScreenId == "ff7-key-items";
        string help = SelectedEntry?.Help ?? CurrentScreen.Help;
        if (movingItem is not null && Data.Items.FirstOrDefault(item => item.Id == movingItem) is { } source)
        {
            help = FormatSystemText("ff7.items.swap", "Swap {0} with which item?", source.Name);
        }
        else if (ScreenId == "ff7-item-move")
        {
            help = SystemText("ff7.items.move.help", "Choose two items to swap.");
        }
        UiGrid page = Ff7CharacterPage(help);
        UiGrid body = Grid([1], [1.1f, 1], 6);
        if (arranging)
        {
            Place(body, Panel(null, Commands(47, 22)), 0);
        }
        else
        {
            Place(body, Panel(null, Ff7ActiveParty(compact: true)), 0);
        }
        UiList inventory = actions || arranging ? MenuList("ff7-inventory-preview", 39, 21) : Commands(39, 21);
        if (actions || arranging)
        {
            inventory.Focusable = false;
            inventory.ShowSelection = false;
            inventory.Enabled = false;
        }
        if (!special && Data.Items.Count != 0)
        {
            inventory.Items = Data.Items.Select(item => item.Name).ToArray();
            inventory.SecondaryItems = Data.Items.Select(item => Number(item.Quantity)).ToArray();
            inventory.SecondaryAlignment = UiAlignment.End;
            inventory.AutoSecondaryWidth = true;
            if (movingItem is not null)
            {
                inventory.ItemTextColor = index => Data.Items[index].Id == movingItem ? CreateTheme().ReadableAccent(new(255, 227, 108)) : null;
            }
        }
        else if (actions)
        {
            inventory.Items = [SystemText("ff7.items.empty", "Inventory is empty")];
        }
        Place(body, Panel(null, inventory), 0, 1);
        if (actions)
        {
            UiGrid content = Grid([1, 8], [1], 6);
            UiList commands = Commands(40, 22);
            commands.Orientation = UiOrientation.Horizontal;
            commands.WrapNavigation = true;
            Place(content, Panel(null, commands), 0);
            Place(content, body, 1);
            Place(page, content, 1);
        }
        else
        {
            Place(page, body, 1);
        }
        return page;
    }

    private UiElement Ff7ActiveParty(bool compact)
    {
        UiGrid party = Grid([1, 1, 1], [1], 0);
        int nextSlot = 0;
        foreach (MenuCharacter character in Data.Characters.Where(member => member.InParty))
        {
            int slot = character.Ff7PartySlot ?? nextSlot;
            UiElement card = Ff7PartyCard(character, compact);
            card.Id = "party-status-" + slot;
            Place(party, card, slot);
            nextSlot = slot + 1;
        }
        return party;
    }

    private UiElement BuildFf7Main()
    {
        int command = MainPartyNavigationLeft ? 0 : 1;
        int members = 1 - command;
        UiGrid page = Grid([5.4f, 1, .72f], command == 0 ? [1.06f, 2.45f] : [2.45f, 1.06f], 4);
        page.Id = "ff7-main";
        Place(page, Panel(null, Ff7ActiveParty(compact: false)), 0, members, 2);
        UiList actions = Commands(32, 23);
        actions.HighlightSelection = false;
        actions.Paginated = false;
        actions.TextInset = 31;
        actions.PointerSize = 15;
        actions.RowHeight = Math.Max(31, 470f / Math.Max(1, actions.Items.Count)) * TextScale;
        Place(page, Panel(null, actions), 0, command);

        UiGrid wallet = Grid([1, 1], [1, 1.6f], 0);
        Place(wallet, Ff7Caption(SystemText("ff7.hud.time", "Time"), 21), 0);
        ff7Time = Ff7Readout(Ff7PlayTime(Data.PlayTime), 22);
        Place(wallet, ff7Time, 0, 1);
        Place(wallet, Ff7Caption(SystemText("ff7.menu.gil", "Gil"), 21), 1);
        Place(wallet, Ff7Readout(Number(Data.Currency), 22), 1, 1);
        Place(page, Panel(null, wallet), 1, command);

        UiGrid footer = Grid([1], [1.58f, 1], 4);
        UiLabel help = Ff7Readout(Message.Length > 0 ? Message : SelectedEntry?.Help ?? CurrentScreen.Help, 17);
        Place(footer, Panel(null, help), 0);
        Place(footer, Panel(null, Ff7Readout(Data.Location, 23)), 0, 1);
        Place(page, footer, 2, 0, 1, 2);
        return page;
    }

    private static string Ff7PlayTime(TimeSpan? time) => time is { } elapsed ? $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}" : "--:--:--";

    internal UiElement Ff7PartyCard(MenuCharacter character, bool compact = false)
    {
        UiGrid card = Grid([1], compact ? [1, 2.15f] : [1, 1.32f, 1.49f], compact ? 6 : 12);
        card.Margin = new UiThickness(4, compact ? 3 : 7);
        UiImage portrait = Portrait(character);
        float offset = compact ? 12 : 22;
        portrait.Margin = character.Ff7BackRow ? new UiThickness(0, 0, offset, 0) : new UiThickness(offset, 0, 0, 0);
        Place(card, portrait, 0);
        float size = compact ? 18 : 23;
        UiGrid vitals = Grid([1.15f, 1, 1, .15f, 1, .15f], [1], 0);
        Place(vitals, Ff7Readout(character.Name, size + 3), 0);
        Place(vitals, Ff7Caption(FormatSystemText("ff7.sheet.level", "Lv {0}", Number(character.Level)), size - 2), 1);
        UiLabel hp = Ff7Readout(Ff7SheetHitPoints(character), size);
        if (character.CurrentHp == 0 || character.HasCriticalHitPoints)
        {
            hp.Color = CreateTheme().ReadableAccent(character.CurrentHp == 0 ? new(255, 104, 104) : new(255, 255, 123));
        }
        Place(vitals, hp, 2);
        if (character.CurrentHp is int current && character.MaximumHp is > 0)
        {
            Place(vitals, Ff7Gauge("hp", current, character.MaximumHp.Value), 3);
        }
        if (Ff7SheetMagicPoints(character) is { } mp)
        {
            Place(vitals, Ff7Readout(mp, size), 4);
            if (character.Stats.TryGetValue("Max MP", out int maximum) && maximum > 0)
            {
                Place(vitals, Ff7Gauge("mp", character.Stats["MP"], maximum), 5);
            }
        }
        Place(card, vitals, 0, 1);
        if (!compact)
        {
            UiGrid growth = Grid([.6f, 1, .4f, .5f, 1, .4f, .55f], [1], 0);
            if (character.Ff7LevelProgress is byte progress)
            {
                string next = SystemText("ff7.sheet.exp-to-next", "Next level in");
                Place(growth, Ff7Caption(character.NextLevelExperience is int remaining ? $"{next}  {Number(remaining)}" : SystemText("ff7.menu.next", "Next level"), 19), 1);
                Place(growth, Ff7LevelGauge(progress), 2);
            }
            else if (Ff7SheetExperience(character) is { } exp)
            {
                Place(growth, Ff7Caption(exp, 20), 1);
            }
            if (character.Ff7LimitLevel is > 0 && character.Ff7LimitGauge is byte gauge)
            {
                Place(growth, Ff7Caption(SystemText("ff7.sheet.limit-level", "Limit level") + "  " + character.Ff7LimitLevel.Value, 19), 4);
                Place(growth, Ff7Gauge("limit", gauge, byte.MaxValue), 5);
            }
            Place(card, growth, 0, 2);
        }
        return card;
    }

    private UiLabel Ff7Readout(string text, float size)
    {
        UiLabel label = Label(text, size, UiTextFlow.Wrap);
        label.FitTextToBounds = true;
        label.VerticalTextAlignment = UiAlignment.Center;
        return label;
    }

    private UiLabel Ff7Caption(string text, float size)
    {
        UiLabel label = Ff7Readout(text, size);
        label.Color = CreateTheme().ReadableAccent(new(103, 226, 233));
        return label;
    }

    private static UiElement Ff7LevelGauge(byte progress) => Ff7Gauge("level", progress, 61);

    private static UiElement Ff7Gauge(string name, int current, int maximum)
    {
        UiColor fill = name switch
        {
            "hp" => new(96, 188, 255),
            "mp" => new(90, 235, 185),
            "level" => new(246, 139, 67),
            "limit" => new(245, 104, 180),
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        return new PartyGauge(Math.Clamp((float)current / maximum, 0, 1), fill) { Id = "ff7-gauge-" + name };
    }

    private sealed class PartyGauge(float fraction, UiColor fill) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            float edge = Math.Min(1.5f, Bounds.Height / 4);
            canvas.Fill(Bounds, theme.BorderLight);
            UiRect track = Bounds.Inset(edge);
            canvas.Fill(track, new(30, 25, 50));
            if (fraction > 0)
            {
                UiRect value = new(track.X, track.Y, track.Width * fraction, track.Height);
                canvas.Fill(value, fill);
                canvas.Fill(new(value.X, value.Y, value.Width, value.Height / 3), new(255, 255, 255, 85));
            }
        }
    }
}
