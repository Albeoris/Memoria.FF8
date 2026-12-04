namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    public Func<IReadOnlyList<string>>? ReadNativeFontProfiles { get; set; }
    private Action<string>? localizationWorkbenchAction;
    public bool LocalizationWorkbenchAvailable => localizationWorkbenchAction is not null;
    public void ConnectLocalizationWorkbench(Func<IReadOnlyList<MenuEntry>> entries, Action<string> action)
    {
        localizationWorkbenchAction = action;
        Register(new MenuScreenDefinition
        {
            Id = "localization-workbench",
            Title = "Localization",
            Help = "Choose the editing project. Authoring does not change package priority or enable state.",
            Entries = _ => entries(),
            BuildContent = (c, panel) => panel.Children.Add(c.BuildWorkshopCommandPage(c.CurrentScreen.Title, null, c.Entries)),
            GalleryEligible = false
        });
    }

    private bool ExecuteLocalizationWorkbenchAction(MenuAction action)
    {
        if (action.Kind != "localization-workbench")
        {
            return false;
        }
        localizationWorkbenchAction?.Invoke(action.SubjectId);
        return true;
    }
}
