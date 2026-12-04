using Memoria.FF8.Mods;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private IEnumerable<RemoteModEntry> MatchingOfficialCatalogComponents() => FilteredCatalog().Where(entry => entry.Official is not null).DistinctBy(entry => entry.Official!.CatalogId);

    private string[] CatalogComponentCounts(RemoteModEntry[] components)
    {
        int unavailable = components.Count(entry => !ApplicableOfficialComponent(entry) || entry.CompatibilityError is not null);
        return
        [
            FormatSystemText("mods.settings.component-count", "Components: {0}", components.Length),
            FormatSystemText("mods.settings.unavailable-count", "Unavailable: {0}", unavailable)
        ];
    }

    private IReadOnlyList<string> CatalogMemoriaDetails() => [ModRuntime.MemoriaPackageId, .. CatalogComponentCounts(MatchingOfficialCatalogComponents().ToArray())];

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

        if (component.Category.Length > 0)
        {
            modSettingsExpanded.Add(component.Category);
        }
        string id = OfficialSettingsId(component);
        int index = ModSettingsRows().ToList().FindIndex(row => row.Entry.Id == id);
        if (index >= 0)
        {
            focusedModSettingsId = id;
            _selections[ScreenId] = index;
            _view = null;
        }
    }
}
