namespace Memoria.FF8.GameUi;

internal sealed partial class NativeTutorialPlayer
{
    private string JunctionCharacter => $"character-{definition.Descriptor.CharacterId}";

    private IReadOnlyDictionary<int, NativeTutorialMenuStep> DashboardSteps() =>
        dashboardSteps ??= NativeTutorialJunctionPlan.CreateDashboard(definition.Id, nativeSteps, party, menuCatalog);

    private void SynchronizeJunctionLayout()
    {
        if (definition.Id > 3 || classicJunction == Menu.UsesClassicJunctionLayout)
        {
            return;
        }
        classicJunction = Menu.UsesClassicJunctionLayout;
        steps = classicJunction ? nativeSteps : DashboardSteps();
        RebuildJunctionPresentation();
        UpdateMessage();
    }

    private void RestoreJunctionNavigation(NativeTutorialSnapshot saved)
    {
        MenuNavigationState navigation = saved.Navigation;
        bool savedDashboard = navigation.ScreenId == "junction-dashboard" && navigation.JunctionDashboard is not null;
        if (navigation.CharacterId != JunctionCharacter || navigation.CharacterSelectionDestination != "" || !savedDashboard && !IsClassicJunctionTutorialScreen(navigation.ScreenId))
        {
            throw new InvalidDataException("Saved Junction tutorial navigation has an invalid screen or character.");
        }
        if (savedDashboard && !classicJunction || saved.Version >= 3 && !savedDashboard && classicJunction)
        {
            Menu.RestoreNavigation(AdaptGuardianPortraitNavigation(navigation));
            RestoreJunctionPicker();
            return;
        }
        RebuildJunctionPresentation();
    }

    private void RebuildJunctionPresentation()
    {
        Menu.Open("junction");
        Menu.Execute(new MenuAction("select-character", JunctionCharacter));
        int position = inputPrepared ? pc : steps.Keys.Where(key => key < pc).DefaultIfEmpty(-1).Max();
        if (position < 0)
        {
            return;
        }

        NativeTutorialMenuStep step = steps[position];
        if (classicJunction)
        {
            if (step.Press == NativeTutorialPress.Cancel &&
                nativeSteps.Where(pair => pair.Key < position).MaxBy(pair => pair.Key).Value is { } prior &&
                prior.ScreenId == step.ScreenId)
            {
                PrepareClassicJunctionInput(prior);
            }
            PrepareClassicJunctionInput(step);
            if (!inputPrepared)
            {
                RestoreClassicJunctionDestination(position, step);
            }
            return;
        }

        if (!inputPrepared && step.Press == NativeTutorialPress.ApplyDashboard)
        {
            string origin = step.DashboardPreparation?.LastOrDefault(control => control.StartsWith("slot-", StringComparison.Ordinal) || control.StartsWith("command-", StringComparison.Ordinal) || control.StartsWith("passive-", StringComparison.Ordinal))
                ?? (step.EntryId?.StartsWith("gf-portrait-", StringComparison.Ordinal) == true ? step.EntryId : "slot-HP");
            Menu.SelectEntry("junction-dashboard", origin, allowDisabled: true);
            return;
        }
        if (step.Press == NativeTutorialPress.Cancel)
        {
            NativeTutorialMenuStep prior = steps[steps.Keys.Where(key => key < position).Max()];
            PrepareJunctionInput(prior);
            if (!inputPrepared)
            {
                Menu.Navigate(MenuInput.Cancel);
            }
            return;
        }
        PrepareJunctionInput(step);
        if (!inputPrepared && step.Press == NativeTutorialPress.Confirm)
        {
            Menu.Navigate(MenuInput.Confirm);
        }
    }

    private void PrepareClassicJunctionInput(NativeTutorialMenuStep step, bool animate = false)
    {
        ShowClassicJunctionScreen(step.ScreenId, step.Context?.Kind == "select-slot" ? step.Context.SubjectId : null, animate);
        if (step.Context is MenuAction context)
        {
            Menu.Execute(context);
        }
        if (step.EntryId is string entry)
        {
            if (step.ScreenId == "junction-stock")
            {
                Menu.Execute(new MenuAction("select-magic", entry));
            }
            Menu.SelectEntry(step.ScreenId, entry, allowDisabled: step.Press == NativeTutorialPress.Select);
        }
    }

    private void PressClassicJunctionInput(NativeTutorialMenuStep step)
    {
        switch (step.Press)
        {
            case NativeTutorialPress.Confirm:
                Menu.Navigate(MenuInput.Confirm);
                break;
            case NativeTutorialPress.Inspect:
                Menu.Navigate(MenuInput.Alternate);
                break;
            case NativeTutorialPress.Cancel when step.ScreenId != "junction":
                Menu.Navigate(MenuInput.Cancel);
                break;
        }
        if (step.Destination is string destination)
        {
            ShowClassicJunctionScreen(destination);
            if (step.Press == NativeTutorialPress.Cancel && destination == "junction-command")
            {
                Menu.SelectEntry(destination, "1");
            }
        }
    }

    // Reconstruct only the visual result of the last scripted input. The restored party already
    // contains every completed edit, including toggles and changes made when closing a picker.
    private void RestoreClassicJunctionDestination(int position, NativeTutorialMenuStep step)
    {
        string? destination = step.Destination;
        if (destination is null && step.Press == NativeTutorialPress.Confirm)
        {
            destination = step.ScreenId switch
            {
                "junction" or "junction-options" => step.EntryId,
                "junction-command" => "junction-command-choice",
                "junction-ability" => "junction-ability-choice",
                "junction-magic" or "junction-element" or "junction-status" => "junction-stock",
                _ => null
            };
        }
        if (destination is null)
        {
            return;
        }

        string? slot = step.Context?.Kind == "select-slot" ? step.Context.SubjectId : null;
        if (destination == "junction-stock")
        {
            slot = step.EntryId;
        }
        ShowClassicJunctionScreen(destination, slot);
        string? entry = destination switch
        {
            "junction-command" when step.Context?.Kind == "select-command-slot" => step.Context.SubjectId,
            "junction-command" when step.Press == NativeTutorialPress.Cancel => "1",
            "junction-ability" when step.Context?.Kind == "select-ability-slot" => step.Context.SubjectId,
            "junction-gf" when step.ScreenId == "gf-abilities" => nativeSteps.Where(pair => pair.Key < position && pair.Value.Press == NativeTutorialPress.Inspect).MaxBy(pair => pair.Key).Value.EntryId,
            "junction-magic" or "junction-element" or "junction-status" => slot,
            _ => null
        };
        if (entry is not null)
        {
            Menu.SelectEntry(destination, entry, allowDisabled: true);
        }
    }

    private void ShowClassicJunctionScreen(string screen, string? slot = null, bool animate = false)
    {
        if (animate && slot is null && screen is ("junction-magic" or "junction-element" or "junction-status") && Menu.ScreenId is ("junction-magic" or "junction-element" or "junction-status"))
        {
            Menu.SelectClassicJunctionMagicPage(screen);
            return;
        }
        MenuNavigationState navigation = Menu.CaptureNavigation();
        if (slot is not null)
        {
            navigation = navigation with { JunctionSlot = slot };
        }
        if (Menu.ScreenId == screen && navigation.JunctionSlot == Menu.JunctionSlot)
        {
            return;
        }
        string[] history = screen switch
        {
            "junction" => [],
            "junction-options" or "junction-off" or "junction-auto" or "junction-command" or "junction-ability" => ["junction"],
            "junction-gf" or "junction-magic" or "junction-element" or "junction-status" => ["junction", "junction-options"],
            "gf-abilities" => ["junction", "junction-options", "junction-gf"],
            "junction-command-choice" => ["junction", "junction-command"],
            "junction-ability-choice" => ["junction", "junction-ability"],
            "junction-stock" => ["junction", "junction-options", navigation.JunctionSlot.StartsWith("Elem-", StringComparison.Ordinal) ? "junction-element" : navigation.JunctionSlot.StartsWith("ST-", StringComparison.Ordinal) ? "junction-status" : "junction-magic"],
            _ => throw new InvalidOperationException($"Unexpected Classic Junction tutorial screen '{screen}'.")
        };
        Menu.RestoreNavigation(navigation with { ScreenId = screen, History = history, JunctionDashboard = null });
    }

    private static bool IsClassicJunctionTutorialScreen(string screen) => screen is "junction" or "junction-options" or "junction-off" or "junction-auto" or "junction-gf" or "gf-abilities" or "junction-command" or "junction-command-choice" or "junction-ability" or "junction-ability-choice" or "junction-magic" or "junction-element" or "junction-status" or "junction-stock";

    private void PrepareJunctionInput(NativeTutorialMenuStep step)
    {
        if (step.Press == NativeTutorialPress.Cancel)
        {
            return;
        }
        string[] preparation = step.DashboardPreparation ?? [];
        if (preparation.Length == 0)
        {
            CloseJunctionPicker();
        }
        foreach (string control in preparation)
        {
            JunctionDashboardNavigationState navigation = Menu.CaptureJunctionDashboard();
            if (control == "junction-actions")
            {
                if (navigation.Editor is not ("actions" or "optimize"))
                {
                    CloseJunctionPicker();
                    Menu.Navigate(MenuInput.Actions);
                }
            }
            else if (control == "optimize")
            {
                if (navigation.Editor != "optimize")
                {
                    ActivateJunctionControl(control);
                }
            }
            else if (control.StartsWith("priority-", StringComparison.Ordinal))
            {
                if (!navigation.Review)
                {
                    ActivateJunctionControl(control);
                }
            }
            else if (navigation.Editor is not ("magic" or "command" or "passive") || navigation.Origin != control)
            {
                CloseJunctionPicker();
                ActivateJunctionControl(control);
            }
        }
        if (step.EntryId is string entry)
        {
            Menu.SelectEntry(step.ScreenId, entry);
        }
    }

    private void ActivateJunctionControl(string control)
    {
        Menu.SelectEntry("junction-dashboard", control);
        Menu.Navigate(MenuInput.Confirm);
    }

    private void CloseJunctionPicker()
    {
        JunctionDashboardNavigationState navigation = Menu.CaptureJunctionDashboard();
        if (navigation.Review || navigation.Editor is "magic" or "command" or "passive" or "actions" or "optimize")
        {
            Menu.Navigate(MenuInput.Cancel);
        }
    }

    private void RestoreJunctionPicker()
    {
        if (!Menu.IsJunctionDashboard || Menu.CaptureJunctionDashboard() is not { Editor: "magic" } navigation)
        {
            return;
        }
        bool omitted = steps.Values.Any(step => step.Context is { Kind: "select-magic" } stock && navigation.Focus == "candidate-" + stock.SubjectId && step.DashboardPreparation?.Contains(navigation.Origin, StringComparer.Ordinal) == true);
        if (omitted)
        {
            Menu.Navigate(MenuInput.Cancel);
            ActivateJunctionControl(navigation.Origin);
        }
    }
}
