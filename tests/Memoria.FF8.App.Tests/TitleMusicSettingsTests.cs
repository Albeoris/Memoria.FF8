using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class TitleMusicSettingsTests
{
    [Fact]
    public void TitleMenusShowOnlyTheirTracksAndPersistIndependentSelections()
    {
        string path = TestResources.ArtifactFile("title-music-preferences.json");
        File.WriteAllText(path, "{}");
        UiPreferences preferences = UiPreferences.Load(path, defaultBorderlessWindow: false);
        Assert.Equal(TitleMusicTrack.Default, preferences.Ff7TitleMusic);
        Assert.Equal(TitleMusicTrack.Default, preferences.Ff8TitleMusic);

        bool isTitle = true;
        var ff7 = Setup(ff7: true, new TitleMusicTrack("track:tifa", "tifa"));
        var ff8 = Setup(ff7: false, new TitleMusicTrack("track:96", "096-successor"));

        OpenPicker(ff7);
        Assert.Equal([TitleMusicTrack.Default, TitleMusicTrack.Off, "track:tifa"], ff7.Entries.Select(entry => entry.Id));
        ff7.Execute(new("title-music-select", Value: "track:96"));
        Assert.Equal(TitleMusicTrack.Default, preferences.Ff7TitleMusic);
        ff7.Execute(ff7.Entries.Single(entry => entry.Id == "track:tifa").Action!);

        OpenPicker(ff8);
        Assert.Equal([TitleMusicTrack.Default, TitleMusicTrack.Off, "track:96"], ff8.Entries.Select(entry => entry.Id));
        ff8.Execute(ff8.Entries.Single(entry => entry.Id == TitleMusicTrack.Off).Action!);

        preferences = UiPreferences.Load(path, defaultBorderlessWindow: false);
        Assert.Equal("track:tifa", preferences.Ff7TitleMusic);
        Assert.Equal(TitleMusicTrack.Off, preferences.Ff8TitleMusic);
        OpenPicker(ff7);
        Assert.Equal("track:tifa", ff7.SelectedEntry?.Id);
        OpenPicker(ff8);
        Assert.Equal(TitleMusicTrack.Off, ff8.SelectedEntry?.Id);

        isTitle = false;
        ff8.Open("config-interface");
        Assert.DoesNotContain(ff8.Entries, entry => entry.Id == MenuController.TitleMusicScreen);

        MenuController Setup(bool ff7, TitleMusicTrack track)
        {
            var menu = new MenuController(() => new(), _ => throw new InvalidOperationException()) { Ff7Settings = ff7, IsSettingsTitle = () => isTitle };
            menu.ConnectPreferences(() => preferences);
            menu.ConnectTitleMusic(() => [track], selection =>
            {
                preferences = ff7 ? preferences with { Ff7TitleMusic = selection } : preferences with { Ff8TitleMusic = selection };
                preferences.Save(path);
            });
            return menu;
        }
    }

    [Fact]
    public void CatalogResolutionUsesExactAvailableTrackAndFallsBackForStalePreferences()
    {
        string[] names = ["unused", "KURAI", "TIFA", "missing", "tifa"];
        TitleMusicTrack[] ff7 = TitleMusicTrack.ReadFf7(names, name => name != "missing");
        Assert.Equal(["track:kurai", "track:tifa"], ff7.Select(track => track.Key));
        Assert.Equal("tifa", TitleMusicTrack.ResolveFf7("track:tifa", ff7, names));
        Assert.Equal("KURAI", TitleMusicTrack.ResolveFf7("track:missing", ff7, names));

        TitleMusicTrack[] ff8 = [new("track:17", "017-landing")];
        Assert.Equal(17, TitleMusicTrack.ResolveFf8("track:17", ff8));
        Assert.Equal(96, TitleMusicTrack.ResolveFf8("track:99", ff8));
        Assert.Null(TitleMusicTrack.ResolveFf8(TitleMusicTrack.Off, ff8));
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR")]
    public void Ff8ChoicesResolveInTheInstalledEdition(string variable)
    {
        string? directory = Environment.GetEnvironmentVariable(variable);
        Assert.SkipUnless(Directory.Exists(directory), $"Set {variable} to the installed FFVIII directory.");
        using IResourceSource source = GameDataSourceFactory.Open(directory!);
        TitleMusicTrack[] tracks = TitleMusicTrack.ReadFf8(new(source), new(0, [], []));
        Assert.True(tracks.Length > 40);
        Assert.Contains(tracks, track => track.Key == "track:96");
        Assert.Contains(tracks, track => track.Key == "track:17");
    }

    [Fact]
    public void Ff7ChoicesResolveInTheInstalledEdition()
    {
        const string variable = "MEMORIA_FF7_GAME_DIR";
        string? directory = Environment.GetEnvironmentVariable(variable);
        Assert.SkipUnless(Directory.Exists(directory), $"Set {variable} to the installed FFVII directory.");
        Ff7Installation installation = Ff7Installation.Discover(directory!);
        string music = installation.GetRequired(Ff7ResourceRole.Music).Path;
        TitleMusicTrack[] tracks = TitleMusicTrack.ReadFf7(Ff7PcExecutableData.Load(installation).MusicNames, name => File.Exists(Path.Combine(music, name + ".ogg")));
        Assert.True(tracks.Length > 40);
        Assert.Contains(tracks, track => track.Key == "track:kurai");
        Assert.Contains(tracks, track => track.Key == "track:tifa");
    }

    private static void OpenPicker(MenuController menu)
    {
        menu.Open("config-interface");
        menu.Execute(menu.Entries.Single(entry => entry.Id == MenuController.TitleMusicScreen).Action!);
        Assert.Equal(MenuController.TitleMusicScreen, menu.ScreenId);
    }
}
