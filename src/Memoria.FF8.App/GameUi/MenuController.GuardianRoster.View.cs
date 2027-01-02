using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private string RosterPageTitle() => ScreenId switch
    {
        RosterHome => RosterTitle,
        RosterEffects => R("effects", "Battle effects"),
        RosterStep => RosterEffectName(rosterDraft!.Effects[rosterStep]),
        RosterEditor => RosterLabel(rosterDraft!),
        RosterConfirm => rosterConfirmation == "delete" ? R("delete", "Delete entry") : R("discard", "Discard changes"),
        _ => rosterPicker switch
        {
            "portrait" => R("portrait", "Portrait"),
            "growth" => R("growth", "Growth"),
            "character" => R("character", "Junction"),
            "auto" => R("auto", "Automatic support"),
            "unlock" => R("unlock", "Acquisition"),
            "damage" => R("damage", "Zantetsuken"),
            "abilities" => R("abilities", "Abilities"),
            "effect" => R("effects", "Battle effects"),
            _ => RosterTitle
        }
    };

    private UiElement BuildRosterWorkspace()
    {
        IList<RosterOption> options = RosterOptions();
        int selected = Math.Clamp(SelectedIndex, 0, Math.Max(0, options.Count - 1));
        RosterOption? choice = options.ElementAtOrDefault(selected);
        bool narrow = junctionViewportWidth < 850;
        float scale = Math.Min(1.5f, TextScale);
        var page = JunctionRows([48 * scale, 0, 76 * scale], [1], 6);
        page.Id = "guardian-roster-workspace";
        var header = Grid([1], narrow ? [1, 3.8f, 1.6f] : [1, 6, 2], 5);
        Place(header, RosterButton("roster-back", "‹  " + SystemText("common.back", "Back"), Back), 0);
        string title = RosterPageTitle();
        if (!narrow && ScreenId != RosterHome)
        {
            title = (rosterPackage?.Package.Name ?? RosterTitle) + "   /   " + title;
        }
        Place(header, Panel(null, RosterText(title, 23)), 0, 1);
        string? primary = ScreenId == RosterEditor ? "apply" : ScreenId == RosterHome ? "save" : null;
        if (primary is not null && options.FirstOrDefault(option => option.Id == primary) is { } command)
        {
            UiButton action = RosterButton("roster-primary", command.Title, () => Execute(new("roster", command.Id)));
            action.Enabled = command.Enabled;
            action.TextAccent = new UiColor(255, 224, 128);
            Place(header, action, 0, 2);
        }
        else
        {
            Place(header, RosterButton("roster-done", R("done", "Done"), Back), 0, 2);
        }
        Place(page, header, 0);

        bool compact = narrow || TextScale > 1.3f;
        UiGrid body = Grid([1], compact ? [2, 1] : [1.32f, 1], 6);
        UiList list = new()
        {
            Id = "commands",
            Items = options.Select(option => option.Title).ToList(),
            SecondaryItems = options.Select(option => option.Value).ToList(),
            Images = options.Select(option => option.Image).ToList(),
            EnabledItems = options.Select(option => option.Enabled).ToList(),
            FontSize = (narrow ? 16 : 20) * scale,
            RowHeight = (narrow ? 34 : 43) * scale,
            TextInset = 28 * scale,
            PointerSize = 17 * scale,
            TextFlow = UiTextFlow.Wrap,
            AutoSecondaryWidth = true,
            Paginated = true,
            WrapNavigation = true,
            SelectedIndex = selected,
            SelectionChanged = index =>
            {
                Message = "";
                Select(index, options.Count);
            },
            Confirmed = Activate
        };
        Place(body, Panel(null, list), 0);
        GuardianDefinition? preview = choice?.Preview ?? (ScreenId == RosterHome || ScreenId == RosterChoices && rosterPicker == "original" ? rosterRows.FirstOrDefault() : rosterDraft);
        Place(body, BuildRosterPreview(preview, compact), 0, 1);
        Place(page, body, 1);

        var footer = Grid([1], [6, 1], 6);
        Place(footer, RosterText(Message.Length > 0 ? Message : choice?.Help ?? "", 18), 0);
        Place(footer, RosterText((selected + 1) + " / " + options.Count, 16, muted: true), 0, 1);
        Place(page, Panel(null, footer), 2);
        return page;
    }

    private UiButton RosterButton(string id, string label, Action click)
    {
        return new() { Id = id, Text = label, Click = click, FontSize = Math.Min(22, 17 * TextScale), TextInset = 8, PointerSize = 0, Focusable = false };
    }

    private UiLabel RosterText(string value, float size, bool muted = false)
    {
        return new() { Text = value, FontSize = size * TextScale, TextFlow = UiTextFlow.Wrap, Muted = muted, FitTextToBounds = true, VerticalTextAlignment = UiAlignment.Center };
    }

    private UiElement BuildRosterPreview(GuardianDefinition? row, bool compact)
    {
        if (row is null)
        {
            var empty = Grid([3, 1], [1], 8);
            var portraits = Grid([1, 1], [1, 1, 1], 8);
            for (int i = 0; i < 6; i++)
            {
                Place(portraits, Artwork(UiImageKind.GuardianForcePortrait, i), i / 3, i % 3);
            }
            Place(empty, portraits, 0);
            Place(empty, RosterText(R("empty", "Create a new GF or adapt one of the original sixteen."), 19), 1);
            return Panel(null, empty);
        }

        string name = RosterLabel(row);
        var summary = Grid([3.2f, 1.15f, 2.45f], [1], 6);
        var identity = Grid([4, 1], [1], 5);
        Place(identity, new UiImage { Id = "roster-portrait", Source = RosterPortrait(row) }, 0);
        UiLabel heading = RosterText(name, 26);
        heading.Color = new UiColor(255, 224, 128);
        Place(identity, heading, 1);
        Place(summary, Panel(null, identity), 0);
        var facts = Grid([1, 1], [1], 3);
        string owner = RosterOwner(row.Character);
        string unlock = row.Removed ? R("removed", "Removed") : row.NativeId.HasValue ? R("native", "Original") : RosterUnlock(row.Unlock);
        Place(facts, RosterText(owner + "   ·   " + unlock, compact ? 15 : 18), 0);
        string learned = RosterAbilities(row);
        Place(facts, RosterText(learned + (row.PassiveAbility == 0 ? "" : "   ·   " + RosterAuto(row.AutoSummon)), compact ? 15 : 17, muted: true), 1);
        Place(summary, Panel(null, facts), 1);

        string mode = RosterMode(row.Mode);
        string[] names = row.Effects.Select(RosterEffectName).ToArray();
        int highlight = ScreenId switch
        {
            RosterEffects => SelectedIndex - 2,
            RosterStep => rosterStep,
            RosterChoices when rosterPicker == "effect" => rosterStep,
            _ => -1
        };
        int start = Math.Clamp(highlight - 2, 0, Math.Max(0, names.Length - 4));
        var effects = Grid([1, 1, 1, 1, 1], [1], 3);
        Place(effects, RosterText(mode + "   ·   " + names.Length, 18, muted: true), 0);
        if (names.Length == 0)
        {
            Place(effects, RosterText(R("native", "Original"), 19), 1);
        }
        for (int index = start; index < Math.Min(start + 4, names.Length); index++)
        {
            UiLabel line = RosterText((index + 1).ToString("00") + "   " + names[index], compact ? 15 : 19);
            if (index == highlight)
            {
                line.Color = new UiColor(255, 224, 128);
            }
            Place(effects, line, index - start + 1);
        }
        Place(summary, Panel(null, effects), 2);
        return summary;
    }
}
