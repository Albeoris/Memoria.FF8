using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8;

internal static partial class MenuPreview
{
    internal static void ConnectSettingsPreview(MenuController menu, string language)
    {
        menu.ConnectModLibrary(new PreviewModLibrary(language));
        GameLanguageProfile[] profiles = GameResourceLanguages.Supported.Select(code => new GameLanguageProfile("Classic", code)).ToArray();
        GameLanguageProfile current = profiles.FirstOrDefault(profile => profile.ResourceLanguage == language) ?? profiles[0];
        GameLanguageInventory inventory = GameLanguageInventory.Create(profiles, current, [], [], []);
        menu.ConnectLanguages(() => inventory, offer => offer.IsOriginal && offer.Profile == current, () => true,
            (_, _, _) => { }, _ => { }, () => { }, () => { });
    }

    private sealed class PreviewModLibrary : IModLibraryService
    {
        public ModLibrarySnapshot View { get; }

        public PreviewModLibrary(string language)
        {
            string Text(string id, string original) => SystemTextCatalog.Translate(null, "mods.library.preview-sample." + id, original, language);
            RemoteModEntry typography = new(RemoteModCatalogAdapter.SourceId, new Guid("1b39eb8b-c698-41bd-bbc5-651969f1247d"), "Menu Typography", "1.0")
            {
                Author = "Menu Studio",
                Category = Text("interface", "Interface"),
                Description = Text("typography", "A revised display font and a set of readable controller prompts.")
            };
            RemoteModEntry lighting = new(RemoteModCatalogAdapter.SourceId, new Guid("8664c41d-4c54-402a-a1bc-e556438f24d1"), "Evening Light", "2.1")
            {
                Author = "Field Studio",
                Category = Text("lighting", "Lighting"),
                Description = Text("evening", "Alternate evening lighting for selected field backgrounds.")
            };
            ModLibraryJob download = new(new Guid("9ebd0bc6-7800-402a-a8bd-9f7d96f05f01"), typography, "Downloading", 8 * 1024 * 1024, 25 * 1024 * 1024, 256 * 1024, null, null, true, false, true, false, false);
            ModLibraryJob ready = new(new Guid("76a0951c-d249-4169-b426-8bc34a1c5bfc"), lighting, "Ready to install", 12 * 1024 * 1024, 12 * 1024 * 1024, 0, null, null, false, false, true, true, false);
            View = new ModLibrarySnapshot(1, new RemoteCatalogSnapshot([typography, lighting], DateTimeOffset.UtcNow, false, false, null), [download, ready], "classic", true)
            {
                TargetLabel = SystemTextCatalog.Translate(null, "language.edition-classic", "Classic", language)
            };
        }

        public void RefreshCatalog()
        {
        }

        public void Queue(RemoteModEntry entry)
        {
        }

        public void Pause(Guid id)
        {
        }

        public void Resume(Guid id)
        {
        }

        public void Cancel(Guid id)
        {
        }

        public void Install(Guid id)
        {
        }

        public void Retry(Guid id)
        {
        }
    }
}
