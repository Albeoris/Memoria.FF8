using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private Action<string>? lightingAuthoringAction;
    private Action<string>? createLightingPackage;
    private readonly UiMultilineEditor lightingPackageName = new() { FontSize = 22 };
    private readonly AuthoringKeyboardInput lightingNameKeyboard = new();
    private readonly LocalizationAuthoringClipboard lightingNameClipboard = new();
    private string lightingDestination = "";
    private WorkshopPackageForm? workshopPackageForm;
    private int workshopNamePage;
    private sealed record WorkshopPackageForm(string? SourcePath, Func<string, string> Destination, string ProjectScreen, Func<string, bool> Write);

    internal bool IsLightingNameEditing => IsOpen && ScreenId == "lighting-create";
    internal void ReportLightingMessage(string value)
    {
        Message = value;
        InvalidateLiveData();
    }

    internal void DisposeLightingAuthoring()
    {
        lightingNameClipboard.Dispose();
    }

    internal void ConnectLightingAuthoring(Func<IReadOnlyList<MenuEntry>> entries, Action<string> action, Action<string> create, string destination)
    {
        lightingAuthoringAction = action;
        createLightingPackage = create;
        lightingDestination = destination;
        lightingPackageName.SetText("My field lighting");
        lightingPackageName.Select(0, lightingPackageName.Text.Length);
        lightingPackageName.ReadClipboard = lightingNameClipboard.Paste;
        lightingPackageName.WriteClipboard = lightingNameClipboard.Copy;
        Register(new MenuScreenDefinition
        {
            Id = "lighting-authoring",
            Title = SystemText("lighting.host.package-title", "Lighting authoring"),
            Help = SystemText("lighting.host.package-help", "Select a lighting mod once, then open each field's light editor during gameplay."),
            Entries = _ => entries(),
            GalleryEligible = false
        });
        Register(new MenuScreenDefinition
        {
            Id = "lighting-create",
            Title = SystemText("lighting.host.create-lighting-mod", "Create lighting mod"),
            Help = SystemText("lighting.host.package-create-help", "Enter a package name. Creation enables authoring preview; installed activation remains separate."),
            Entries = _ => [new("create", SystemText("lighting.host.create-lighting-mod", "Create lighting mod"), SystemText("lighting.host.package-create-command", "Create and select an empty lighting package."), Action: new("lighting-authoring", "create")), new("cancel", "Back", SystemText("lighting.host.package-cancel-command", "Return without creating a package."), Action: new("menu-back"))],
            BuildContent = (menus, panel) => panel.Children.Add(new LightingPackageNameElement(menus)),
            GalleryEligible = false
        });
    }

    internal void OpenWorkshopPackageForm(string name, Func<string, string> destination, string projectScreen, Func<string, bool> write, string? sourcePath = null)
    {
        workshopPackageForm = new(sourcePath, destination, projectScreen, write);
        lightingPackageName.SetText(name);
        lightingPackageName.Select(name.Length, name.Length);
        workshopNamePage = 0;
        Push("workshop-package");
    }

    private void RegisterWorkshopPackageForm()
    {
        Register(new()
        {
            Id = "workshop-package",
            Title = "Prepare package",
            TitleText = _ => WorkshopPackageTitle(),
            Help = "Review the package name and destination before writing it.",
            Entries = _ => WorkshopPackageEntries(),
            BuildContent = (c, panel) => panel.Children.Add(c.BuildWorkshopCommandPage(c.WorkshopPackageTitle(), null, c.Entries, c.WorkshopPackageDetails())),
            GalleryEligible = false
        });
        Register(new()
        {
            Id = "workshop-package-characters",
            Title = "Package name",
            TitleText = _ => WorkshopText("package.name", "Package name"),
            Help = "Type the name or select characters with the controller.",
            Columns = 8,
            Entries = _ => WorkshopNameEntries(),
            Details = _ => [lightingPackageName.Text],
            BuildContent = (c, panel) => panel.Children.Add(c.BuildModCharacterPage(c.lightingPackageName.Text, "workshop-characters")),
            GalleryEligible = false
        });
    }

    private UiElement BuildModCharacterPage(string value, string scrollId)
    {
        UiStack content = WorkshopStack();
        content.Children.Add(WorkshopLabel(CurrentScreen.Title, 23));
        content.Children.Add(WorkshopLabel(value, 20));
        UiGrid actions = new() { Columns = 4, Gap = 6 };
        UiGrid keyboard = new() { Columns = 8, Gap = 4 };
        IReadOnlyList<MenuEntry> entries = Entries;
        for (int index = 0; index < entries.Count; index++)
        {
            int command = index;
            MenuEntry entry = entries[index];
            bool character = entry.Id == "space" || entry.Id.StartsWith("letter-", StringComparison.Ordinal);
            UiButton button = new()
            {
                Id = entry.Id,
                Text = character && entry.Label == " " ? WorkshopText("package.space", "Space") : entry.Label,
                FontSize = (character ? 20 : 16) * TextScale,
                Height = character ? 34 * TextScale : null,
                TextInset = 7,
                TextFlow = character ? UiTextFlow.SingleLine : UiTextFlow.Wrap,
                Click = () => Activate(command)
            };
            (character ? keyboard : actions).Children.Add(button);
        }
        content.Children.Add(actions);
        content.Children.Add(keyboard);
        return WorkshopScroll(scrollId, content);
    }

    private string WorkshopPackageTitle() => workshopPackageForm?.SourcePath is null
        ? WorkshopText("package.create", "New package")
        : WorkshopText("package.copy", "Create working copy");

    private IEnumerable<string> WorkshopPackageDetails()
    {
        if (workshopPackageForm is not { } form)
        {
            yield break;
        }
        if (form.SourcePath is { } source)
        {
            yield return FormatSystemText("workshop.package.source", "Source package: {0}", source);
        }
        yield return FormatSystemText("workshop.package.destination", "Destination folder: {0}", form.Destination(lightingPackageName.Text));
        yield return WorkshopText("package.disabled", "The package starts disabled for normal play.");
        if (Message.Length > 0)
        {
            yield return Message;
        }
    }

    private IReadOnlyList<MenuEntry> WorkshopPackageEntries() =>
    [
        new("name", FormatSystemText("workshop.package.name.value", "Package name: {0}", lightingPackageName.Text), WorkshopText("package.name.edit", "Edit with the keyboard or the in-game character picker."), Destination: "workshop-package-characters"),
        new("write", WorkshopPackageTitle(), WorkshopText("package.write", "Write the package and open its project controls."), Action: new("lighting-authoring", "write-workshop"), Enabled: !string.IsNullOrWhiteSpace(lightingPackageName.Text)),
        new("back", SystemText("common.back", "Back"), "", Action: new("menu-back"))
    ];

    private IReadOnlyList<MenuEntry> WorkshopNameEntries() =>
    [
        .. NamePages[workshopNamePage].Characters.Where(character => character != '\0').Concat(" ").Distinct().Select((character, index) => new MenuEntry("letter-" + index, character.ToString(), "", Action: new("lighting-authoring", "workshop-letter", Value: character.ToString()))),
        new("alphabet", WorkshopText("package.characters", "Character page"), NamePages[workshopNamePage].Title, Action: new("lighting-authoring", "workshop-alphabet")),
        new("delete", SystemText("ui.localizationtextentries.entry.label.delete", "Delete"), "", Action: new("lighting-authoring", "workshop-letter", Value: "\b")),
        new("clear", SystemText("ui.localizationtextentries.entry.label.clear", "Clear"), "", Action: new("lighting-authoring", "workshop-clear")),
        new("done", SystemText("ui.localizationtextentries.entry.label.done", "Done"), "", Action: new("menu-back"))
    ];

    private void EnterWorkshopNameCharacter(char character)
    {
        if (character == '\b')
        {
            lightingPackageName.Command(UiEditCommand.Backspace);
        }
        else if (!char.IsControl(character) && lightingPackageName.Text.Length < 128)
        {
            lightingPackageName.Insert(character.ToString());
        }
        _view = null;
    }

    private bool ExecuteLightingAuthoringAction(MenuAction action)
    {
        if (action.Kind != "lighting-authoring")
        {
            return false;
        }
        if (action.SubjectId == "write-workshop" && workshopPackageForm is { } form)
        {
            if (form.Write(lightingPackageName.Text.Trim()))
            {
                workshopPackageForm = null;
                Back();
                if (ScreenId != form.ProjectScreen)
                {
                    Push(form.ProjectScreen);
                }
            }
        }
        else if (action.SubjectId == "workshop-letter")
        {
            EnterWorkshopNameCharacter(action.Value[0]);
        }
        else if (action.SubjectId == "workshop-alphabet")
        {
            workshopNamePage = (workshopNamePage + 1) % NamePages.Length;
        }
        else if (action.SubjectId == "workshop-clear")
        {
            lightingPackageName.SetText("");
        }
        else if (action.SubjectId == "create")
        {
            createLightingPackage?.Invoke(lightingPackageName.Text.Trim());
        }
        else
        {
            lightingAuthoringAction?.Invoke(action.SubjectId);
        }
        return true;
    }

    internal void PollLightingPackageName(KeyboardState keys, TimeSpan elapsed)
    {
        foreach (AuthoringKeyCommand command in lightingNameKeyboard.Poll(keys, elapsed))
        {
            if (command.Command == UiEditCommand.Confirm)
            {
                createLightingPackage?.Invoke(lightingPackageName.Text.Trim());
                break;
            }
            if (command.Command == UiEditCommand.Cancel)
            {
                ReturnToLightingAuthoring();
                break;
            }
            if (command.Command is not (UiEditCommand.LineBreak or UiEditCommand.PageBreak))
            {
                lightingPackageName.Command(command.Command, command.Shift, command.Control);
            }
        }
    }

    internal void ReturnToLightingAuthoring()
    {
        if (ScreenId == "lighting-create" && _history.TryPeek(out string? previous) && previous == "lighting-authoring")
        {
            Back();
        }
        else
        {
            Open("lighting-authoring", true);
        }
    }

    internal void EnterLightingPackageName(char character)
    {
        if (IsLightingNameEditing && !char.IsControl(character) && lightingPackageName.Text.Length < 120)
        {
            lightingPackageName.Insert(character.ToString());
        }
    }

    internal void ResetLightingPackageNameInput(KeyboardState keys)
    {
        lightingNameKeyboard.Reset(keys);
    }

    private sealed class LightingPackageNameElement : UiElement
    {
        private readonly MenuController menus;
        private readonly UiButton create;
        private readonly UiButton cancel;

        public LightingPackageNameElement(MenuController menus)
        {
            this.menus = menus;
            create = new UiButton { Text = menus.SystemText("lighting.host.create-lighting-mod", "Create lighting mod"), FontSize = 20, Click = () => menus.createLightingPackage?.Invoke(menus.lightingPackageName.Text.Trim()) };
            cancel = new UiButton { Text = menus.SystemText("common.back", "Back"), FontSize = 20, Click = menus.ReturnToLightingAuthoring };
            Children.Add(menus.lightingPackageName);
            Children.Add(create);
            Children.Add(cancel);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            menus.lightingPackageName.Arrange(new(bounds.X + 30, bounds.Y + 116, bounds.Width - 60, 60));
            create.Arrange(new(bounds.X + 30, bounds.Y + 330, 310, 46));
            cancel.Arrange(new(bounds.X + 360, bounds.Y + 330, 170, 46));
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Panel(canvas, Bounds);
            canvas.Text(menus.SystemText("lighting.host.create-lighting-mod", "Create lighting mod"), 28, new(Bounds.X + 30, Bounds.Y + 25, Bounds.Width - 60, 45), theme.Foreground);
            canvas.Text(menus.SystemText("lighting.host.package-name", "Mod name — type a name, then press Enter"), 18, new(Bounds.X + 30, Bounds.Y + 78, Bounds.Width - 60, 32), theme.Muted);
            canvas.Text(menus.FormatSystemText("lighting.host.destination", "Destination: {0}", menus.lightingDestination), 17, new(Bounds.X + 30, Bounds.Y + 196, Bounds.Width - 60, 54), theme.Muted, UiAlignment.Start, UiTextFlow.Wrap);
            canvas.Text(menus.SystemText("lighting.host.package-preview", "The package starts empty and disabled for normal play. Authoring preview starts immediately. No scene lights are created until you add them."), 18, new(Bounds.X + 30, Bounds.Y + 252, Bounds.Width - 60, 65), theme.Foreground, UiAlignment.Start, UiTextFlow.Wrap);
            canvas.Text(menus.Message, 17, new(Bounds.X + 30, Bounds.Y + 396, Bounds.Width - 60, 90), theme.Muted, UiAlignment.Start, UiTextFlow.Wrap);
        }
    }
}
