using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyPalettePreferencesTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"ChocoboPalette\":null}")]
    [InlineData("{\"ChocoboPalette\":[true]}")]
    public void Missing_or_malformed_palette_uses_defaults(string json)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            UiPreferences loaded = UiPreferences.Load(path);
            Assert.Equal(ChocoboAudioPreset.Classic, loaded.ChocoboAudio.Preset);
            ChocoboPaletteSettings settings = loaded.ChocoboPalette;
            Assert.False(settings.Custom);
            Assert.True(settings.DayNight);
            Assert.Equal(ChocoboPalettePreset.Realistic, settings.Preset);
            Assert.Equal(new ChocoboPaletteSettings(), settings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("\"Automatic\"", "Classic")]
    [InlineData("\"Classic\"", "Classic")]
    [InlineData("\"Memoria\"", "Memoria")]
    [InlineData("\"Custom\"", "Custom")]
    [InlineData("0", "Classic")]
    [InlineData("1", "Classic")]
    [InlineData("2", "Memoria")]
    [InlineData("3", "Custom")]
    [Trait("Category", "GameplayRegression")]
    public void Legacy_audio_presets_preserve_custom_tracks_palette_and_host_volumes(string storedPreset, string expectedPreset)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $$"""
                {
                  "ChocoboAudio": { "Preset": {{storedPreset}}, "Tracks": { "Travel": 13, "MogArrival": 59 } },
                  "ChocoboPalette": { "Custom": true, "Preset": "Seaside", "DayNight": false },
                  "MusicVolume": 37,
                  "SoundVolume": 62
                }
                """);
            UiPreferences loaded = UiPreferences.Load(path);
            Assert.Equal(37, loaded.MusicVolume);
            Assert.Equal(62, loaded.SoundVolume);
            Assert.Equal(new ChocoboPaletteSettings { Custom = true, DayNight = false }.WithPreset(ChocoboPalettePreset.Seaside), loaded.ChocoboPalette);

            loaded.Save(path);
            UiPreferences restored = UiPreferences.Load(path);
            Assert.Equal(loaded.ChocoboPalette, restored.ChocoboPalette);
            Assert.Equal(loaded.MusicVolume, restored.MusicVolume);
            Assert.Equal(loaded.SoundVolume, restored.SoundVolume);
            Assert.Equal(expectedPreset, restored.ChocoboAudio.Preset.ToString());
            Assert.Equal(expectedPreset == "Custom" ? 13 : (int?)null, restored.ChocoboAudio.Track(ChocoboAudioCue.Travel));
            ChocoboAudioSettings custom = restored.ChocoboAudio with { Preset = ChocoboAudioPreset.Custom };
            Assert.Equal(13, custom.Track(ChocoboAudioCue.Travel));
            Assert.Equal(59, custom.Track(ChocoboAudioCue.MogArrival));
            Assert.Null(custom.Track(ChocoboAudioCue.Battle));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Save_round_trips_every_override_and_the_selected_preset()
    {
        ChocoboPaletteSettings palette = new() { Custom = true, DayNight = false };
        palette = palette.WithPreset(ChocoboPalettePreset.Seaside);
        foreach (ChocoboPixelRole role in Enum.GetValues<ChocoboPixelRole>())
        {
            palette = palette.WithColor(role, (uint)role * 0x11223u);
        }
        UiPreferences preferences = new() { ChocoboPalette = palette, MusicVolume = 37 };

        string path = Path.GetTempFileName();
        try
        {
            preferences.Save(path);
            UiPreferences loaded = UiPreferences.Load(path);
            Assert.Equal(preferences, loaded);
            Assert.True(loaded.ChocoboPalette.Custom);
            Assert.False(loaded.ChocoboPalette.DayNight);
            Assert.Equal(ChocoboPalettePreset.Seaside, loaded.ChocoboPalette.Preset);
            foreach (ChocoboPixelRole role in Enum.GetValues<ChocoboPixelRole>())
            {
                Assert.Equal((uint)role * 0x11223u, loaded.ChocoboPalette.GetColor(role));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Malformed_fields_fall_back_independently_of_valid_overrides_and_other_preferences()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                {
                  "MusicVolume": 37,
                  "ChocoboPalette": {
                    "Custom": true,
                    "DayNight": "false",
                    "Preset": "Unknown",
                    "Colors": { "Sky": 16777216, "Chocobo": 0, "Enemy": -1, "Cactuar": "green", "Sun": null }
                  }
                }
                """);
            UiPreferences loaded = UiPreferences.Load(path);
            ChocoboPaletteSettings defaults = new();
            Assert.Equal(37, loaded.MusicVolume);
            Assert.Equal(defaults.WithColor(ChocoboPixelRole.Chocobo, 0) with { Custom = true }, loaded.ChocoboPalette);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Selecting_a_preset_applies_its_colors_and_keeps_custom_and_day_night_switches()
    {
        ChocoboPaletteSettings palette = new ChocoboPaletteSettings { Custom = true, DayNight = false }.WithColor(ChocoboPixelRole.Sky, 0);
        ChocoboPaletteSettings meadow = palette.WithPreset(ChocoboPalettePreset.Meadow);

        Assert.True(meadow.Custom);
        Assert.False(meadow.DayNight);
        Assert.Equal(ChocoboPalettePreset.Meadow, meadow.Preset);
        Assert.False(meadow.HasColorOverrides);
        var changed = meadow.WithColor(ChocoboPixelRole.Sky, 0x123456);
        Assert.True(changed.HasColorOverrides);
        Assert.Equal(meadow, changed.WithColor(ChocoboPixelRole.Sky, meadow.GetColor(ChocoboPixelRole.Sky)));
        Assert.Equal(new ChocoboPaletteSettings().WithPreset(ChocoboPalettePreset.Meadow).GetColor(ChocoboPixelRole.Sky), meadow.GetColor(ChocoboPixelRole.Sky));
        Assert.NotEqual(meadow.GetColor(ChocoboPixelRole.Sky), meadow.WithPreset(ChocoboPalettePreset.Seaside).GetColor(ChocoboPixelRole.Sky));
        Assert.NotEqual(meadow.GetColor(ChocoboPixelRole.Sky), meadow.WithPreset(ChocoboPalettePreset.Realistic).GetColor(ChocoboPixelRole.Sky));
    }
}
