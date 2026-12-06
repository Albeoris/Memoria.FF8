using Memoria.FF8.Mods;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private ModCatalogSnapshot? titleMusicModCatalog;
    private IReadOnlyList<TitleMusicTrack> titleMusicTracks = [];

    private IReadOnlyList<TitleMusicTrack> ReadTitleMusicTracks()
    {
        var host = resourceHost ?? throw new InvalidOperationException("The FFVIII resource host is unavailable.");
        ModCatalogSnapshot catalog = host.Mods.Catalog;
        if (!ReferenceEquals(titleMusicModCatalog, catalog))
        {
            titleMusicTracks = TitleMusicTrack.ReadFf8(host.Resources, catalog);
            titleMusicModCatalog = catalog;
        }
        return titleMusicTracks;
    }

    private void ApplyTitleMusicSetting(string selection)
    {
        if (selection != uiPreferences.Ff8TitleMusic)
        {
            var updated = uiPreferences with { Ff8TitleMusic = selection };
            updated.Save(UiPreferencesPath);
            uiPreferences = updated;
        }
    }

    private void PlayTitleMusic()
    {
        if (fieldAudio is not { } audio)
        {
            return;
        }
        string selection = uiPreferences.Ff8TitleMusic;
        int? track = TitleMusicTrack.ResolveFf8(selection, selection is TitleMusicTrack.Default or TitleMusicTrack.Off ? [] : ReadTitleMusicTracks());
        audio.PlayTitleMusic(track);
    }
}
