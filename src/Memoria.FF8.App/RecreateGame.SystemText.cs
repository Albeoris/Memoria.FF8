using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private string FormatListPageLabel(int page, int count) => FormatAuthored("ui.list.page-indicator", "P.{0} / {1}", page, count);

    private string EffectiveUiLanguage() => resourceHost?.EffectiveContentLanguage ?? options.ResourceLanguage ?? "en";
    private string LocalizeUiResource(string key, string original) => resourceHost?.Resources.Localize(key, original) ?? original;
    private string LocalizeUiText(string key, string original) => SystemTextCatalog.TranslateCatalogKey(LocalizeUiResource, key, original, EffectiveUiLanguage());
    private string LocalizeAuthored(string id, string original) => SystemTextCatalog.Translate(LocalizeUiResource, id, original, EffectiveUiLanguage());
    private string FormatAuthored(string id, string original, params object?[] arguments) => SystemTextCatalog.Format(LocalizeAuthored(id, original), original, arguments);
}
