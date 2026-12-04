using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal IReadOnlyList<string> DescribeMagicMigration(MagicModePreview preview, Func<int, string> spellName)
    {
        List<string> lines = [];
        foreach (MagicStockMove move in preview.Moves)
        {
            lines.Add(FormatSystemText("magic.moved", MagicUiText.Get("Moved"), move.RecordId, 0, spellName(move.SpellId), move.Quantity));
        }
        foreach (MagicStockMove overflow in preview.Overflow)
        {
            lines.Add(FormatSystemText("magic.overflow", MagicUiText.Get("Overflow"), overflow.RecordId, spellName(overflow.SpellId), overflow.Quantity));
        }
        foreach (MagicJunctionChange removed in preview.RemovedJunctions)
        {
            lines.Add(FormatSystemText("magic.removed", MagicUiText.Get("Removed"), removed.RecordId, LiveMenuData.JunctionSlotName(removed.Slot), spellName(removed.SpellId)));
        }
        foreach (MagicHitPointChange hp in preview.HitPointChanges)
        {
            lines.Add(FormatSystemText("magic.hpchange", MagicUiText.Get("HpChange"), hp.RecordId, hp.PreviousMaximum, hp.Maximum));
        }
        return lines.Count == 0 ? [MagicText("NoStockChanges")] : lines;
    }

    private Func<IReadOnlyList<string>> readMagicRulesReview = () => [];
    private Action? applyMagicRules;
    private Action? cancelMagicRules;

    public void ShowMagicRulesReview(IReadOnlyList<string> lines, Action apply, Action? cancel = null)
    {
        IReadOnlyList<string> snapshot = lines.ToArray();
        ShowMagicRulesReview(() => snapshot, apply, cancel);
    }

    public void ShowMagicRulesReview(Func<IReadOnlyList<string>> readLines, Action apply, Action? cancel = null)
    {
        ArgumentNullException.ThrowIfNull(readLines);
        readMagicRulesReview = readLines;
        applyMagicRules = apply;
        cancelMagicRules = cancel;
        Register(new MenuScreenDefinition
        {
            Id = "mode-review",
            Title = MagicText("ReviewTitle"),
            TitleText = c => c.MagicText("ReviewTitle"),
            Help = MagicText("ReviewHelp"),
            HelpText = c => c.MagicText("ReviewHelp"),
            Entries = _ => [new MenuEntry("apply", MagicText("Apply"), MagicText("ReviewHelp"), Action: new MenuAction("magic-rules-apply")), new MenuEntry("cancel", MagicText("Cancel"), MagicText("ReviewHelp"), Action: new MenuAction("magic-rules-cancel"))],
            Details = _ => readMagicRulesReview(),
            BuildContent = (c, root) => root.Children.Add(c.BuildSettingsReview())
        });
        Push("mode-review");
    }

    internal IReadOnlyList<MenuEntry> CommandSlotEntries()
    {
        string mode = Character?.AttackMode == "SmartMagic" ? MagicText("SmartMagic") : MagicText("PhysicalOnly");
        MenuEntry attack = new("attack", FormatSystemText("ui.commandslotentries.entry.label.attack.template", "{0} \u00B7 {1}", (Character?.Commands.FirstOrDefault() ?? SystemText("ui.commandslotentries.entry.label.attack", "Attack")), mode), MagicText("AttackChoiceHelp"), Action: new MenuAction("attack-mode", Value: Character?.AttackMode == "SmartMagic" ? "PhysicalOnly" : "SmartMagic"));
        if (UsesClassicJunctionLayout)
        {
            attack = new MenuEntry("attack", Character?.Commands.FirstOrDefault() ?? SystemText("ui.commandslotentries.entry.label.attack", "Attack"), MagicText("AttackSlotHelp"), Enabled: false);
        }
        bool configurable = !UsesClassicJunctionLayout || ClassicJunctionActionAvailable("junction-command");
        return [attack, .. Enumerable.Range(1, 3).Select(slot => new MenuEntry(slot.ToString(), Character?.Commands.ElementAtOrDefault(slot) ?? "--", MagicText("CommandSlotHelp"), "junction-command-choice", new MenuAction("select-command-slot", slot.ToString()), configurable))];
    }

    internal IReadOnlyList<MenuEntry> AutoJunctionEntries()
    {
        List<MenuEntry> entries = [];
        string[] priorities = ["Attack", "Magic", "Defense"];
        for (int index = 0; index < priorities.Length; index++)
        {
            string priority = priorities[index];
            string key = priority.ToLowerInvariant();
            MenuEntry entry = new(UsesClassicJunctionLayout ? key : priority, J("priority-" + key, priority), MagicText("ConservativeHelp"), Action: new MenuAction("junction-auto", Value: priority), Enabled: !UsesClassicJunctionLayout || ClassicJunctionActionAvailable("junction-auto"));
            int ordinal = 60 + index * 2;
            entries.Add(WithClassicJunctionText(entry, ordinal, ordinal + 1));
        }
        return entries;
    }

    private bool ExecuteMagicRulesAction(MenuAction action)
    {
        if (action.Kind == "magic-sort")
        {
            string? selected = SelectedEntry?.Id;
            SortMagicByName(Data);
            sortMagicByName = true;
            int index = Entries.ToList().FindIndex(entry => entry.Id == selected);
            if (index >= 0)
            {
                _selections[ScreenId] = index;
            }
            _view = null;
            return true;
        }
        if (action.Kind is not ("magic-rules-apply" or "magic-rules-cancel"))
        {
            return false;
        }
        Action? apply = applyMagicRules;
        Action? cancel = cancelMagicRules;
        applyMagicRules = null;
        cancelMagicRules = null;
        _liveData = null;
        Back();
        if (action.Kind == "magic-rules-apply")
        {
            (apply ?? throw new InvalidOperationException("The magic migration preview is no longer active."))();
        }
        else
        {
            cancel?.Invoke();
        }
        return true;
    }
}
