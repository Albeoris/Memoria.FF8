using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed record GuardianRosterServices(string ModsRoot, Func<IReadOnlyList<ModPackage>> Packages, Action Refresh, Func<int, string> Character, Func<int, string> Card, Func<GuardianEffect, string> Effect)
{
    internal static string AttackName(GuardianEffect effect, IReadOnlyList<BattleNativeAction> actions, NativePocketStationState? pocket = null)
    {
        (int command, int action) = GuardianEffectRules.Source(effect, pocket);
        return actions.FirstOrDefault(candidate => candidate.Command == command && candidate.ActionId == action && candidate.CrisisLevel is null)?.Name ?? "";
    }
}

public sealed partial class MenuController
{
    private const string RosterHome = "mods-gf-roster";
    private const string RosterEditor = "mods-gf-roster-editor";
    private const string RosterEffects = "mods-gf-roster-effects";
    private const string RosterStep = "mods-gf-roster-step";
    private const string RosterChoices = "mods-gf-roster-choices";
    private const string RosterConfirm = "mods-gf-roster-confirm";
    private const string RosterName = "guardian-name-input";
    private GuardianRosterServices? rosterServices;
    private GuardianRosterPackage? rosterPackage;
    private ImmutableArray<GuardianDefinition> rosterRows = [];
    private GuardianDefinition? rosterDraft;
    private GuardianDefinition? rosterOriginal;
    private int rosterStep;
    private string rosterPicker = "";
    private string rosterConfirmation = "";
    private bool rosterDirty;
    private bool IsRosterScreen => ScreenId.StartsWith(RosterHome, StringComparison.Ordinal);

    private sealed record RosterOption(string Id, string Title, string Value, string Help, Action Choose, UiImageSource? Image = null, bool Enabled = true, GuardianDefinition? Preview = null)
    {
        public MenuEntry Entry => new(Id, Title, Help, Action: new("roster", Id), Enabled: Enabled);
    }

    private string R(string id, string fallback) => SystemText("guardian.roster." + id, fallback);
    private string RosterTitle => R("title", "Guardian Forces");
    private string RosterMode(GuardianEffectMode mode) => mode == GuardianEffectMode.Random ? R("random", "Random") : R("sequential", "In order");
    private static ImmutableArray<int> RosterLearned(GuardianDefinition row) => row.NativeId is null && row.Learned.IsEmpty ? GuardianDefinition.DefaultLearned : row.Learned;
    private string RosterAbilities(GuardianDefinition row, bool compact = false)
    {
        if (row.NativeId.HasValue && row.Learned.IsEmpty && row.Abilities.IsEmpty && row.AbilityKeys.IsEmpty)
        {
            return R("native", "Original");
        }
        string learned = R("learned", "Learned") + " " + RosterLearned(row).Length;
        if (row.Abilities.IsEmpty && row.AbilityKeys.IsEmpty)
        {
            return learned;
        }
        string ap = compact ? SystemText("ui.drawself.canvas.ap", "AP") : R("available", "Learn with AP");
        return learned + "   ·   " + ap + " " + (row.Abilities.Length + row.AbilityKeys.Length);
    }

    private string RosterNativeName(int id) => guardianEditorName?.Invoke(id) ?? GameNames.DefaultName(GameNames.GuardianForceSubject(id));
    private string RosterLabel(GuardianDefinition row) => row.Name ?? RosterNativeName(row.NativeId!.Value);
    private string RosterOwner(int? id) => id is int index ? rosterServices!.Character(index) : R("anyone", "Any character");
    private string RosterUnlock(GuardianUnlock unlock) => unlock == GuardianUnlock.Always ? R("start", "From the start") : R("unlock." + unlock.ToString().ToLowerInvariant(), unlock.ToString());
    private string RosterAuto(GuardianAutoSummon auto) => auto == GuardianAutoSummon.None ? R("none", "None") : R("passive." + auto.ToString().ToLowerInvariant(), "Auto-" + auto);
    private static UiImageSource RosterPortrait(GuardianDefinition row) => new(UiImageKind.GuardianForcePortrait, row.Portrait ?? row.GrowthSource ?? row.NativeId ?? 0);
    private static UiImageSource RosterIcon(int id) => new(UiImageKind.Icon, id);

    internal void ConnectGuardianRoster(GuardianRosterServices services)
    {
        rosterServices = services;
        foreach (string screen in new[] { RosterHome, RosterEditor, RosterEffects, RosterStep, RosterChoices, RosterConfirm })
        {
            Register(new MenuScreenDefinition
            {
                Id = screen,
                Title = "Guardian Forces",
                TitleText = _ => RosterTitle,
                Help = "Choose a Guardian Force to edit.",
                Entries = _ => RosterOptions().Select(option => option.Entry).ToArray(),
                BuildContent = (_, panel) => panel.Children.Add(BuildRosterWorkspace())
            });
        }
    }

    private bool ExecuteRoster(MenuAction action)
    {
        if (action.Kind != "roster" || rosterServices is null)
        {
            return false;
        }
        try
        {
            Message = "";
            if (ScreenId == "mods-create" && action.SubjectId == "new")
            {
                OpenRoster(null);
            }
            else if (IsRosterScreen)
            {
                RosterOption? option = RosterOptions().FirstOrDefault(candidate => candidate.Id == action.SubjectId);
                if (option is { Enabled: true })
                {
                    option.Choose();
                }
            }
        }
        catch (Exception exception) when (IsRosterError(exception))
        {
            SetActionSound(MenuSound.Error);
            Message = exception.Message;
        }
        _view = null;
        return true;
    }

    private static bool IsRosterError(Exception error) => error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or JsonException or InvalidOperationException or NotSupportedException;

    private void OpenRoster(ModPackage? package)
    {
        try
        {
            rosterPackage = package is null ? null : GuardianRosterPackageStore.Open(package);
            rosterRows = rosterPackage?.Document.Guardians ?? [];
            rosterDraft = null;
            rosterDirty = false;
            Push(RosterHome);
            _selections[RosterHome] = 0;
        }
        catch (Exception error) when (IsRosterError(error))
        {
            Message = error.Message;
            _view = null;
        }
    }

    private void StartRosterEdit(GuardianDefinition row)
    {
        rosterOriginal = row;
        rosterDraft = row;
        Push(RosterEditor);
        _selections[RosterEditor] = 0;
    }

    private static string NewGuardianId() => "workshop/" + Guid.NewGuid().ToString("N");

    private void CommitRosterEdit()
    {
        GuardianDefinition draft = rosterDraft!;
        int index = rosterRows.IndexOf(rosterOriginal!);
        ImmutableArray<GuardianDefinition> updated = index < 0 ? rosterRows.Add(draft) : rosterRows.SetItem(index, draft);
        GuardianDefinition.ValidateRoster(updated);
        rosterDirty |= index < 0 || rosterOriginal != draft;
        rosterRows = updated;
        rosterDraft = null;
        Back();
        SelectEntry(RosterHome, draft.Id);
    }

    private void SaveRoster()
    {
        GuardianDefinition.ValidateRoster(rosterRows);
        GuardianRosterDocument document = new(1, rosterRows);
        GuardianRosterServices services = rosterServices!;
        if (rosterPackage is not null)
        {
            RosterSaved(GuardianRosterPackageStore.Save(services.ModsRoot, rosterPackage, document, services.Packages()));
            Message = R("saved", "Saved. Check Installed Mods for activation and load order.");
            return;
        }
        Guid key = Guid.NewGuid();
        OpenWorkshopPackageForm(RosterLabel(rosterRows[0]), _ => GuardianRosterPackageStore.PlannedPackageDirectory(services.ModsRoot, key), RosterHome, name =>
        {
            try
            {
                RosterSaved(GuardianRosterPackageStore.Create(services.ModsRoot, name, key, document));
                return true;
            }
            catch (Exception exception) when (IsRosterError(exception))
            {
                Message = exception.Message;
                return false;
            }
        });
    }

    private void RosterSaved(GuardianRosterPackage package)
    {
        rosterPackage = package;
        rosterDirty = false;
        rosterServices!.Refresh();
    }

    private void ConfirmRoster(string command)
    {
        rosterConfirmation = command;
        Push(RosterConfirm);
        _selections[RosterConfirm] = 0;
    }

    private bool RequestRosterExit()
    {
        if ((ScreenId == RosterEditor && rosterDraft is not null && rosterDraft != rosterOriginal) || (ScreenId == RosterHome && rosterDirty))
        {
            ConfirmRoster("discard");
            return true;
        }
        return false;
    }

    private void AcceptRosterConfirmation()
    {
        Back();
        if (ScreenId == RosterEditor)
        {
            if (rosterConfirmation == "delete")
            {
                rosterRows = rosterRows.Remove(rosterOriginal!);
                rosterDirty = true;
                _selections[RosterHome] = 0;
            }
            rosterDraft = null;
        }
        else
        {
            rosterDirty = false;
        }
        Back();
    }

    private IList<RosterOption> RosterOptions()
    {
        if (ScreenId == RosterHome)
        {
            List<RosterOption> rows =
            [
                new("add", R("add", "Create Guardian Force"), "", R("add.help", "Choose a portrait, abilities and a sequence of battle effects."), () =>
                    StartRosterEdit(new GuardianDefinition { Id = NewGuardianId(), Name = R("new", "New Guardian"), Portrait = 0, GrowthSource = 0, Effects = [new(GuardianEffectKind.Native)], Learned = GuardianDefinition.DefaultLearned }), RosterIcon(221), rosterRows.Count(row => row.NativeId is null) < NativeCharacterVitals.MaximumGuardianForceCount - 16),
                new("original", R("original", "Edit an original GF"), "", R("original.help", "Change an existing GF or remove it while the package is active."), () => ShowRosterChoices("original"), RosterIcon(216)),
                new("save", R("save", "Save package"), rosterDirty ? R("unsaved", "Unsaved") : "", R("save.help", "Write this roster to a mod package. New packages start disabled."), SaveRoster, RosterIcon(222), rosterDirty && (!rosterRows.IsEmpty || rosterPackage is not null))
            ];
            foreach (GuardianDefinition row in rosterRows)
            {
                rows.Add(new(row.Id, RosterLabel(row), row.Removed ? R("removed", "Removed") : row.NativeId is int native ? RosterNativeName(native) : RosterMode(row.Mode), R("edit.help", "Edit the selected Guardian Force."), () => StartRosterEdit(row), RosterPortrait(row), Preview: row));
            }
            return rows;
        }
        if (ScreenId == RosterConfirm)
        {
            bool delete = rosterConfirmation == "delete";
            string help = delete ? R("delete.help", "Remove this change from the package. Save the package to publish the change.") : R("discard.help", "Changes on this screen will be lost.");
            return
            [
                new("keep", R("keep", "Keep editing"), "", help, Back),
                new("discard", delete ? R("delete", "Delete entry") : R("discard", "Discard changes"), "", help, AcceptRosterConfirmation)
            ];
        }
        GuardianDefinition draft = rosterDraft!;
        if (ScreenId == RosterChoices)
        {
            return RosterPickerOptions(draft);
        }
        if (ScreenId == RosterStep || ScreenId == RosterEffects)
        {
            return RosterEffectOptions(draft);
        }

        string effects = R("effects", "Battle effects");
        List<RosterOption> options =
        [
            new("name", R("name", "Name"), RosterLabel(draft), R("name.help", "Enter up to 20 characters."), () =>
            {
                Push(RosterName);
                BeginName(new DebugNameTarget(16, RosterLabel(draft), "GF"), new(DefaultName: RosterLabel(draft), Portrait: RosterPortrait(draft)));
            }, RosterPortrait(draft)),
            new("portrait", R("portrait", "Portrait"), RosterPortraitName(RosterPortrait(draft).Id), R("portrait.help", "Use a GF portrait or artwork from your card collection."), () => ShowRosterChoices("portrait", RosterPortrait(draft).Id)),
            new("effects", effects, draft.Effects.IsEmpty ? R("native", "Original") : RosterMode(draft.Mode) + "  ×" + draft.Effects.Length, R("effects.help", "Combine up to 16 effects and choose their order."), () => Push(RosterEffects), RosterIcon(217)),
            new("character", R("character", "Junction"), RosterOwner(draft.Character), R("character.help", "Choose who can junction this GF."), () => ShowRosterChoices("character", (draft.Character ?? -1) + 1)),
            new("growth", R("growth", "Growth"), draft.Growth is null ? RosterNativeName(draft.GrowthSource ?? draft.NativeId ?? 0) : R("custom", "Custom"), R("growth.help", "Use another GF's HP and experience curve."), () => ShowRosterChoices("growth", draft.GrowthSource ?? draft.NativeId ?? 0)),
            new("abilities", R("abilities", "Abilities"), RosterAbilities(draft, junctionViewportWidth < 850 || TextScale > 1.3f), R("abilities.help", "Cycle each ability between absent, learned and learnable with AP."), () => ShowRosterChoices("abilities"), RosterIcon(216)),
            new("auto", R("auto", "Automatic support"), RosterAuto(draft.AutoSummon), R("auto.help", "The player can switch this passive on or off in the GF menu."), () => ShowRosterChoices("auto", (int)draft.AutoSummon))
        ];
        if (draft.NativeId is null)
        {
            options.Add(new("unlock", R("unlock", "Acquisition"), RosterUnlock(draft.Unlock), R("unlock.help", "Choose the existing event or reward that unlocks this GF."), () => ShowRosterChoices("unlock", (int)draft.Unlock)));
        }
        else
        {
            options.Add(new("remove", R("availability", "Availability"), draft.Removed ? R("removed", "Removed") : R("native", "Original"), R("original.help", "Change an existing GF or remove it while the package is active."), () => rosterDraft = draft with { Removed = !draft.Removed }));
        }
        if (draft.AutoSummon is GuardianAutoSummon.Odin or GuardianAutoSummon.Gilgamesh || draft.Effects.Any(effect => effect is { Kind: GuardianEffectKind.Odin } or { Kind: GuardianEffectKind.Gilgamesh, Variant: 10 }))
        {
            options.Add(new("damage", R("damage", "Zantetsuken"), draft.DamagePower?.ToString() ?? R("native", "Original"), R("damage.help", "Choose the original effect or set damage power for the GF command. Automatic summons keep the original effect."), () => ShowRosterChoices("damage", draft.DamagePower ?? 0)));
        }
        options.Add(new("apply", R("apply", "Apply to roster"), "", R("apply.help", "Keep these edits in the draft and return to the roster."), CommitRosterEdit, RosterIcon(222)));
        if (rosterRows.Any(row => row.Id == draft.Id))
        {
            options.Add(new("delete", R("delete", "Delete entry"), "", R("delete.help", "Remove this change from the package. Save the package to publish the change."), () => ConfirmRoster("delete")));
        }
        return options;
    }
}
