namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal const string TitleMusicScreen = "config-title-music";
    private Func<IReadOnlyList<TitleMusicTrack>>? readTitleMusicTracks;
    private Action<string>? writeTitleMusic;

    internal void ConnectTitleMusic(Func<IReadOnlyList<TitleMusicTrack>> read, Action<string> write)
    {
        readTitleMusicTracks = read;
        writeTitleMusic = write;
    }

    private bool CanSetTitleMusic => IsOpen && !IsFixtureContext && IsSettingsTitle?.Invoke() == true && readTitleMusicTracks is not null && writeTitleMusic is not null;
    private string TitleMusicSelection => Ff7Settings ? FontPreferences.Ff7TitleMusic : FontPreferences.Ff8TitleMusic;
    private string TitleMusicLabel => SystemText("settings.page." + TitleMusicScreen, "Title screen music");
    private string TitleMusicHelp => SystemText("settings.page." + TitleMusicScreen + ".help", "Choose the music for this game's title screen.");

    private string DefaultTitleMusicLabel => SystemText("settings.title-music.default", "Default");
    private string TitleMusicOffLabel => SystemText("setting.value.off", "Off");

    private IReadOnlyList<TitleMusicTrack> TitleMusicChoices() =>
    [
        new(TitleMusicTrack.Default, DefaultTitleMusicLabel),
        new(TitleMusicTrack.Off, TitleMusicOffLabel),
        .. readTitleMusicTracks!()
    ];

    private string CurrentTitleMusicLabel()
    {
        string selection = TitleMusicSelection;
        return selection switch
        {
            TitleMusicTrack.Default => DefaultTitleMusicLabel,
            TitleMusicTrack.Off => TitleMusicOffLabel,
            _ => readTitleMusicTracks!().FirstOrDefault(track => track.Key == selection)?.Label ?? DefaultTitleMusicLabel
        };
    }

    private IReadOnlyList<MenuEntry> TitleMusicEntries()
    {
        if (!CanSetTitleMusic)
        {
            return [];
        }
        string help = TitleMusicHelp;
        return TitleMusicChoices().Select(track => new MenuEntry(track.Key, track.Label, help, Action: new("title-music-select", Value: track.Key))).ToArray();
    }

    private bool ExecuteTitleMusicAction(MenuAction action)
    {
        switch (action.Kind)
        {
            case "title-music-open" when CanSetTitleMusic && ScreenId == "config-interface":
                Push(TitleMusicScreen);
                SelectEntry(TitleMusicScreen, Entries.Any(entry => entry.Id == TitleMusicSelection) ? TitleMusicSelection : TitleMusicTrack.Default);
                return true;
            case "title-music-select" when CanSetTitleMusic && ScreenId == TitleMusicScreen && Entries.Any(entry => entry.Id == action.Value):
                writeTitleMusic!(action.Value);
                return true;
            case "title-music-open" or "title-music-select":
                return true;
            default:
                return false;
        }
    }
}
