using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

public sealed class AchievementProgressSettingsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Interface_choice_applies_and_persists_all_modes_from_title_and_active_game(bool activeGame)
    {
        string path = Path.GetTempFileName();
        try
        {
            UiPreferences preferences = new();
            MenuData data = new();
            data.Settings["Achievement progress"] = preferences.AchievementNotifications.ToString();
            data.SupportedActions.Add("config:Achievement progress");
            MenuController menus = new(() => data, action =>
            {
                preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame);
                preferences.Save(path);
                data.Settings[action.SubjectId] = action.Value;
            });
            menus.Open("config-interface");
            foreach (AchievementNotificationMode expected in new[] { AchievementNotificationMode.Progress, AchievementNotificationMode.Off, AchievementNotificationMode.Unlocks })
            {
                MenuEntry choice = Assert.Single(menus.Entries, entry => entry.Id == "Achievement progress");
                Assert.Equal(expected.ToString(), choice.Action!.Value);
                menus.Execute(choice.Action);
                Assert.Equal(expected, preferences.AchievementNotifications);
                Assert.Equal(expected, UiPreferences.Load(path).AchievementNotifications);
            }
            Assert.Throws<ArgumentException>(() => preferences.WithSetting("Achievement progress", "Sometimes"));
            SettingPlacement placement = Assert.Single(SettingsPlacement.All, item => item.LegacyKey == "Achievement progress");
            Assert.Equal("config-interface", placement.Page);
            Assert.Equal("Global", placement.Scope);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Unlock_only_notifications_are_the_default()
    {
        string path = Path.GetTempFileName();
        try
        {
            Assert.Equal(AchievementNotificationMode.Unlocks, new UiPreferences().AchievementNotifications);
            File.WriteAllText(path, "{}");
            Assert.Equal(AchievementNotificationMode.Unlocks, UiPreferences.Load(path).AchievementNotifications);
            File.Delete(path);
            Assert.Equal(AchievementNotificationMode.Unlocks, UiPreferences.Load(path).AchievementNotifications);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_progress_notification_preference_survives_other_settings_changes(bool enabled)
    {
        string path = Path.GetTempFileName();
        AchievementNotificationMode expected = enabled ? AchievementNotificationMode.Progress : AchievementNotificationMode.Unlocks;
        try
        {
            File.WriteAllText(path, enabled ? "{\"ShowAchievementProgress\":true}" : "{\"ShowAchievementProgress\":false}");
            UiPreferences preferences = UiPreferences.Load(path);
            Assert.Equal(expected, preferences.AchievementNotifications);
            preferences.WithSetting("Music volume", "25%").Save(path);
            UiPreferences reloaded = UiPreferences.Load(path);
            Assert.Equal(expected, reloaded.AchievementNotifications);
            Assert.Equal(25, reloaded.MusicVolume);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
