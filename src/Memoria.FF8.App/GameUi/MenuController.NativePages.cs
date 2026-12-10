using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private UiElement BuildNativeGuardianForce()
    {
        var page = NativeCollectionPage(SystemText("ui.buildnativeguardianforce.nativecollectionpage.gf", "GF"), ScreenId is "gf-learn" or "gf-abilities" ? Label(ScreenId == "gf-learn" ? SystemText("ui.buildnativeguardianforce.label.learn", "Learn") : SystemText("ui.buildnativeguardianforce.label.abilities", "Abilities"), 28) : null);
        if (ScreenId == "gf")
        {
            var tiles = new UiGrid { Columns = 8, Rows = 2, Gap = 8 };
            int first = SelectedIndex / 16 * 16;
            for (int index = first; index < Math.Min(first + 16, Entries.Count); index++)
            {
                int selected = index;
                MenuEntry entry = Entries[index];
                MenuGuardianForce? force = Data.GuardianForces.FirstOrDefault(gf => gf.Id == entry.Id);
                var button = new UiButton { Id = entry.Id, DrawBackground = false, HighlightSelection = false, PointerSize = 20 * TextScale, Enabled = entry.Enabled, Click = () => Activate(selected) };
                var tile = Grid([4, 1], [1], 0);
                tile.Margin = new UiThickness(35, 12, 0, 8);
                Place(tile, Artwork(UiImageKind.GuardianForcePortrait, force?.NativeId), 0);
                Place(tile, Label(FormatSystemText("ui.buildnativeguardianforce.label.lv", "Lv {0}", Number(force?.Level)), 21), 1);
                button.Children.Add(tile);
                Place(tiles, button, (index - first) / 8, (index - first) % 8);
            }
            Place(page, Panel(SystemText("ui.buildnativeguardianforce.panel.g.f", "G.F."), tiles), 2);
            return page;
        }

        UiElement? elementalDefense = BuildGuardianForceElementalDefense(GuardianForce);
        var body = Grid([1], elementalDefense is null ? [1, 1.9f] : [1, 1.2f, 0.7f], 3);
        var summary = Grid([2.1f, 1.5f, 1.5f], [1], 8);
        var identity = Grid([1], [1, 1.9f], 8);
        Place(identity, Artwork(UiImageKind.GuardianForcePortrait, GuardianForce?.NativeId), 0, 0);
        Place(identity, Readouts([GuardianForce?.Name ?? "--", FormatSystemText("ui.buildnativeguardianforce.details.lv", "Lv    {0}", Number(GuardianForce?.Level)), FormatSystemText("ui.buildnativeguardianforce.details.hp", "HP    {0}/{1}", Number(GuardianForce?.CurrentHp), Number(GuardianForce?.MaximumHp))], 25), 0, 1);
        Place(summary, identity, 0);
        Place(summary, Readouts([FormatSystemText("ui.buildnativeguardianforce.details.current.exp", "Current EXP    {0}", Number(GuardianForce?.Experience)), FormatSystemText("ui.buildnativeguardianforce.details.next.level", "Next LEVEL    {0}", Number(GuardianForce?.NextLevelExperience))], 24), 1);
        MenuAbilityChoice? learning = GuardianForce?.LearningChoices.FirstOrDefault(choice => GuardianForce.LearningAbilityId is { } id ? choice.Id == id : choice.Name == GuardianForce.Learning);
        Place(summary, Readouts([SystemText("ui.buildnativeguardianforce.details.learning", "Learning"), GuardianForce?.Learning ?? "--", learning is null ? FormatSystemText("ui.buildnativeguardianforce.details.ap", "AP    {0}", Number(GuardianForce?.AbilityPoints)) : FormatSystemText("ui.buildnativeguardianforce.details.ap.alternate", "{0} / {1} AP", learning.Progress, learning.RequiredPoints)], 25), 2);
        Place(body, summary, 0, 0);
        MenuAbilityChoice[] choices = GuardianForce?.LearningChoices.ToArray() ?? [];
        UiList abilities = NativePageCommands(false, 39, 25);
        abilities.EnabledItems = [];
        abilities.Paginated = true;
        abilities.PageSize = 10;
        abilities.FitPageRows = true;
        abilities.AutoSecondaryWidth = true;
        abilities.SecondaryItems = choices.Select(choice => choice.IsPassive && choice.Learned ? GuardianForcePassiveState(choice) : choice.Learned ? SystemText("guardian.learning.complete", "Complete!") : $"{choice.Progress} / {choice.RequiredPoints}").ToList();
        string guardianForceId = GuardianForce?.Id ?? "";
        abilities.ItemTextColor = index => index < choices.Length
            ? choices[index] is { IsPassive: true, Learned: true } passive
                ? GuardianForcePassiveColor(passive)
                : BattleLearnedAbilityColor(guardianForceId, choices[index].Id)
            : null;
        abilities.Images = choices.Select(choice => choice.Icon).ToList();
        abilities.LeadingImages = choices.Select(choice => choice == learning && !choice.Learned ? (UiImageSource?)new UiImageSource(UiImageKind.Icon, 207) : null).ToList();
        var abilityPanel = Panel(SystemText("ui.buildnativeguardianforce.panel.ability", "ABILITY"), abilities);
        abilityPanel.Id = "gf-abilities-panel";
        Place(body, abilityPanel, 0, 1);
        if (elementalDefense is not null)
        {
            Place(body, Panel(ElementalDefenseTitle(), elementalDefense), 0, 2);
        }
        Place(page, body, 2);
        return page;
    }

    private UiElement BuildNativeCard()
    {
        MenuCard? card = ScreenId == "card" ? Data.Cards.FirstOrDefault(value => value.Id == SelectedEntry?.Id) : Card;
        var page = Grid([0.85f * Math.Max(1, TextScale), 6.4f, 0.75f], [1], 3);
        var header = Grid([1], [2.9f, 1], 3);
        Place(header, Panel(SystemText("ui.buildnativecard.panel.help", "HELP"), Label(Message.Length > 0 ? Message : SelectedEntry?.Help ?? CurrentScreen.Help, 23, UiTextFlow.Wrap)), 0);
        Place(header, Panel(null, Label(Data.CardCollectionComplete == true ? SystemText("ui.buildnativecard.label.card", "Card ★") : SystemText("ui.buildnativecard.label.card.alternate", "Card"), 31)), 0, 1);
        Place(page, header, 0);
        var body = Grid([1], [1, 1], 3);
        if (ScreenId == "card")
        {
            var list = NativePageCommands(false, 42, 28);
            list.Items = Entries.Select(entry => Data.Cards.FirstOrDefault(value => value.Id == entry.Id)?.Name ?? entry.Label).ToList();
            list.SecondaryItems = Entries.Select(entry => Data.Cards.FirstOrDefault(value => value.Id == entry.Id)?.Quantity.ToString() ?? "--").ToList();
            list.AutoSecondaryWidth = true;
            Place(body, Panel(SystemText("ui.buildnativecard.panel.cards", "CARDS"), list), 0);
        }
        else
        {
            Place(body, Panel(SystemText("ui.buildnativecard.panel.cards", "CARDS"), Readouts([card?.Name ?? "--", FormatSystemText("ui.buildnativecard.details.num", "NUM.    {0}", card?.Quantity.ToString() ?? "--"), FormatSystemText("ui.buildnativecard.details.level", "Level    {0}", Number(card?.Level)), FormatSystemText("ui.buildnativecard.details.ranks", "Ranks    {0}", card?.Ranks ?? "--"), FormatSystemText("ui.buildnativecard.details.element", "Element    {0}", card?.Element ?? "--")], 26)), 0);
        }
        var preview = Grid([1, 1.05f], [1], 3);
        Place(preview, Panel(null, Artwork(UiImageKind.Card, card?.NativeId)), 0);
        var totals = Grid([1, 1, 1, 1, 1], [3, 1], 0);
        string[] categories = ["MONSTER", "BOSS", "GF", "PLAYER", "TOTAL"];
        for (int index = 0; index < categories.Length; index++)
        {
            int category = index;
            IEnumerable<MenuCard> cards = Data.Cards.Where(value => value.Quantity > 0);
            if (category < 4)
            {
                cards = cards.Where(value => value.Level.HasValue && (category switch { 0 => value.Level <= 5, 1 => value.Level is 6 or 7, 2 => value.Level is 8 or 9, _ => value.Level == 10 }));
            }
            // The projected collection supplies owned quantities, not lifetime acquisition totals.
            Place(totals, Label(categories[index], 27), index, 0);
            Place(totals, Label(cards.Sum(value => value.Quantity).ToString(), 27), index, 1);
        }
        Place(preview, Panel(null, totals), 1);
        Place(body, preview, 0, 1);
        Place(page, body, 1);
        Place(page, Panel(null, Label(ScreenId == "card-detail" ? card?.Description ?? "" : "", 21, UiTextFlow.Wrap)), 2);
        return page;
    }

    private UiGrid NativeCollectionPage(string title, UiElement? commands = null)
    {
        var page = Grid([0.55f * Math.Max(1, TextScale), 0.75f * Math.Max(1, TextScale), 6.7f], [1], 3);
        var header = Grid([1], [3, 1], 3);
        Place(header, Panel(null, commands ?? Label("", 24)), 0);
        Place(header, Panel(null, Label(title, 29)), 0, 1);
        Place(page, header, 0);
        string help = Message.Length > 0 ? Message : SelectedEntry?.Help ?? CurrentScreen.Help;
        if (ScreenId is "gf-learn" or "gf-abilities" && SelectedEntry?.Action?.Kind == "gf-passive-toggle" && SelectedEntry.Enabled)
        {
            help += FormatSystemText("ui.nativecollectionpage.help.card.toggle.passive.on.off", " {0} (Card): Toggle passive On/Off.", CurrentBindingText(ControlAction.Card));
        }
        Place(page, Panel(SystemText("ui.nativecollectionpage.panel.help", "HELP"), Label(help, 23, UiTextFlow.Wrap)), 1);
        return page;
    }

    private UiList NativePageCommands(bool horizontal, float rowHeight = 39, float fontSize = 25)
    {
        return new UiList
        {
            TextFlow = UiTextFlow.SingleLine,
            Id = "commands",
            Items = Entries.Select(entry => entry.Label).ToList(),
            EnabledItems = Entries.Select(entry => entry.Enabled).ToList(),
            SelectedIndex = SelectedIndex,
            Orientation = horizontal ? UiOrientation.Horizontal : UiOrientation.Vertical,
            Paginated = !horizontal,
            HighlightSelection = false,
            PointerSize = 20 * TextScale,
            TextInset = 35 * TextScale,
            RowHeight = rowHeight * TextScale,
            FontSize = fontSize * TextScale,
            SelectionChanged = index => Select(index, Entries.Count),
            Confirmed = Activate
        };
    }
}
