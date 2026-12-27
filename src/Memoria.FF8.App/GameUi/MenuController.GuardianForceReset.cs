using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal const string GuardianForceResetScreen = "debug-gf-reset";
    private const string GuardianForceResetReview = "debug-gf-reset-review";
    internal const string GuardianForceResetTitle = "Reset Guardian Force progress";
    internal const string GuardianForceResetHelp = "Reset EXP, levels and character compatibility for selected Guardian Forces or for all of them.";

    private readonly HashSet<int> guardianResetSelected = [];
    private int[] guardianResetPending = [];
    private bool guardianResetAll;
    private Func<NativeCharacterVitals?>? readGuardianResetVitals;
    private Func<int, string>? readGuardianResetName;
    private Func<bool>? canResetGuardianProgress;
    private Func<string>? guardianResetUnavailable;
    private Action<IReadOnlyCollection<int>>? applyGuardianReset;

    private bool IsGuardianForceResetScreen => ScreenId is GuardianForceResetScreen or GuardianForceResetReview;

    internal void ConnectGuardianForceReset(Func<NativeCharacterVitals?> readVitals, Func<int, string> readName, Action<IReadOnlyCollection<int>> apply, Func<bool>? available = null, Func<string>? unavailable = null)
    {
        readGuardianResetVitals = readVitals;
        readGuardianResetName = readName;
        applyGuardianReset = apply;
        canResetGuardianProgress = available;
        guardianResetUnavailable = unavailable;

        foreach (string screen in new[] { GuardianForceResetScreen, GuardianForceResetReview })
        {
            Register(new()
            {
                Id = screen,
                Title = GuardianForceResetTitle,
                TitleText = menu => menu.GfResetText("title", GuardianForceResetTitle),
                Help = GuardianForceResetHelp,
                Entries = menu => screen == GuardianForceResetScreen ? menu.GuardianForceResetEntries() : menu.GuardianForceResetReviewEntries()
            });
        }
    }

    internal MenuEntry GuardianForceResetEntry() => new(GuardianForceResetScreen, GfResetText("title", GuardianForceResetTitle),
        GfResetText("help", GuardianForceResetHelp), Action: new("gf-reset-open"), Enabled: canResetGuardianProgress?.Invoke() ?? readGuardianResetVitals?.Invoke() is not null)
    {
        DisabledReason = guardianResetUnavailable?.Invoke()
    };

    private string GfResetText(string key, string fallback) => SystemText("debug.gf-reset." + key, fallback);

    private string GuardianResetName(NativeCharacterVitals vitals, int id)
    {
        return id < 16 ? readGuardianResetName!(id) : vitals.GuardianForces[id].CustomName ?? GuardianRosterText.Name(vitals.GetGuardianDefinition(id)!, SystemText);
    }

    private IReadOnlyList<MenuEntry> GuardianForceResetEntries()
    {
        if (readGuardianResetVitals?.Invoke() is not { } vitals)
        {
            return [];
        }
        List<MenuEntry> entries = [];
        for (int id = 0; id < vitals.GuardianForces.Length; id++)
        {
            if (vitals.IsGuardianRemoved(id))
            {
                continue;
            }
            NativeGuardianForceVital guardian = vitals.GuardianForces[id];
            string key = id.ToString(CultureInfo.InvariantCulture);
            string label = (guardianResetSelected.Contains(id) ? "[x] " : "[ ] ") + GuardianResetName(vitals, id);
            int level = NativeStatDefinitions.Level(guardian.Experience, vitals.Definitions.GuardianForces[id]);
            string help = FormatSystemText("debug.gf-reset.status", "Level {0} · EXP {1}. Select to toggle.", level, guardian.Experience);
            entries.Add(new(key, label, help, Action: new("gf-reset-toggle", key)));
        }
        entries.Add(new("selected", GfResetText("selected", "Reset selected"), GfResetText("selected.help", "Review the selected Guardian Forces."), Action: new("gf-reset-review"), Enabled: guardianResetSelected.Count != 0));
        entries.Add(new("all", GfResetText("all", "Reset all"), GfResetText("all.help", "Review the reset for all Guardian Forces."), Action: new("gf-reset-review", "all")));
        return entries;
    }

    private IReadOnlyList<MenuEntry> GuardianForceResetReviewEntries() =>
    [
        new("cancel", SystemText("common.cancel", "Cancel"), "", Action: new("gf-reset-cancel")),
        new("reset", GfResetText("confirm", "Reset progress"), "", Action: new("gf-reset-apply"), Enabled: readGuardianResetVitals?.Invoke() is not null)
    ];

    private UiElement BuildGuardianForceReset()
    {
        UiList commands = SecondaryCommands(40, 20);
        commands.AutoRowHeight = true;
        commands.TextFlow = UiTextFlow.Wrap;
        string title = SelectedEntry?.Label ?? CurrentScreen.Title;
        string details = SelectedEntry?.Help ?? GfResetText("help", GuardianForceResetHelp);
        if (ScreenId == GuardianForceResetReview)
        {
            title = guardianResetAll ? GfResetText("all", "Reset all") : GfResetText("selected", "Reset selected");
            details = GfResetText("review", "Set EXP to 0 and level to 1. Restore starting compatibility with every character. Learned abilities and AP are kept.");
            if (!guardianResetAll && readGuardianResetVitals?.Invoke() is { } current)
            {
                details = string.Join(", ", guardianResetPending.Select(id => GuardianResetName(current, id))) + "\n\n" + details;
            }
        }
        else if (readGuardianResetVitals?.Invoke() is { } vitals)
        {
            commands.Images = Entries.Select(entry => int.TryParse(entry.Id, out int id)
                ? (UiImageSource?)new UiImageSource((vitals.GuardianForces[id].Flags & 1) != 0 ? UiImageKind.GuardianForcePortrait : UiImageKind.GuardianForcePortraitGrayscale, vitals.GuardianPortraitId(id))
                : null).ToArray();
        }
        if (Message.Length > 0)
        {
            details = Message + "\n" + details;
        }
        return BuildSettingsWorkspace(new UiElement { Visible = false }, Panel(null, commands), BuildSettingsInspector(title, details), BuildSpecializedSettingsFooter());
    }

    private bool ExecuteGuardianForceReset(MenuAction action)
    {
        if (action.Kind == "gf-reset-open")
        {
            if (IsOpen && ScreenId == "debug-session" && readGuardianResetVitals?.Invoke() is not null)
            {
                guardianResetSelected.Clear();
                guardianResetPending = [];
                Push(GuardianForceResetScreen);
            }
            return true;
        }
        if (!IsGuardianForceResetScreen || readGuardianResetVitals?.Invoke() is not { } vitals)
        {
            return false;
        }
        switch (action.Kind)
        {
            case "gf-reset-toggle" when ScreenId == GuardianForceResetScreen && int.TryParse(action.SubjectId, out int id) && !vitals.IsGuardianRemoved(id):
                if (!guardianResetSelected.Add(id))
                {
                    guardianResetSelected.Remove(id);
                }
                Message = "";
                return true;
            case "gf-reset-review" when ScreenId == GuardianForceResetScreen:
                guardianResetAll = action.SubjectId == "all";
                guardianResetPending = guardianResetAll ? Enumerable.Range(0, vitals.GuardianForces.Length).Where(id => !vitals.IsGuardianRemoved(id)).ToArray() : guardianResetSelected.Order().ToArray();
                if (guardianResetPending.Length > 0)
                {
                    Push(GuardianForceResetReview);
                    SelectEntry(GuardianForceResetReview, "cancel");
                }
                return true;
            case "gf-reset-cancel" when ScreenId == GuardianForceResetReview:
                Back();
                return true;
            case "gf-reset-apply" when ScreenId == GuardianForceResetReview && guardianResetPending.Length > 0:
                applyGuardianReset!(guardianResetPending);
                guardianResetSelected.Clear();
                guardianResetPending = [];
                InvalidateLiveData();
                Back();
                SetSystemMessage(() => GfResetText("done", "Guardian Force progress reset."));
                return true;
            default:
                return false;
        }
    }
}
