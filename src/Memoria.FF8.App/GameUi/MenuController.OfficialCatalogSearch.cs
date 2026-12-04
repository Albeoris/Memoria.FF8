using Memoria.FF8.Mods;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private IEnumerable<RemoteModEntry> MatchingOfficialCatalogComponents() => FilteredCatalog().Where(entry => entry.Official is not null);

    private IReadOnlyList<string> CatalogMemoriaDetails()
    {
        IEnumerable<RemoteModEntry> components = catalogSearch.Length > 0 ? MatchingOfficialCatalogComponents() : OfficialEntries.Select(PresentCatalogEntry);
        return [ModRuntime.MemoriaPackageId, MemoriaAvailability("Memoria"), .. components.Select(entry => entry.Name + " · " + CatalogStatus(entry))];
    }

    private void OpenCatalogMemoriaComponents()
    {
        OfficialModComponent? match = catalogSearch.Length > 0 ? MatchingOfficialCatalogComponents().FirstOrDefault()?.Official : null;
        OpenOfficialComponentSettings(match);
    }

    private void OpenOfficialComponentSettings(OfficialModComponent? component)
    {
        ExecuteModSettingsAction(new("mod-settings-open", ModRuntime.MemoriaPackageId));
        if (ScreenId != "mod-settings" || component is null)
        {
            return;
        }

        string id = "official-" + component.Id;
        int index = ModSettingsRows().ToList().FindIndex(row => row.Entry.Id == id);
        if (index < 0 && FindOfficialComponentSetting(component) is { } setting)
        {
            if (setting.Category.Length > 0)
            {
                modSettingsExpanded.Add(setting.Category);
            }
            id = SettingId(setting);
            index = ModSettingsRows().ToList().FindIndex(row => row.Entry.Id == id);
        }
        if (index >= 0)
        {
            focusedModSettingsId = id;
            _selections[ScreenId] = index;
            _view = null;
        }
    }

    private BehaviorModSetting? FindOfficialComponentSetting(OfficialModComponent component) => modSettings.FirstOrDefault(setting => setting.Behavior == "component" &&
        (setting.Parameter == component.SettingsKey || OfficialModCatalog.SameComponent(setting.Descriptor?.Id, component.Id) ||
        OfficialModCatalog.SameComponent(component.Id, OfficialModCatalog.GirlNextDoor.Id) && setting.Parameter == OfficialModCatalog.LegacyGirlNextDoorSettingsKey));
}
