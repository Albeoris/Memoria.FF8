using System.Reflection;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class AchievementNoticeTests
{
    [Theory]
    [InlineData("Off", false, "Quick Saved")]
    [InlineData("Off", true, "Quick Saved")]
    [InlineData("Unlocks", false, "Quick Saved")]
    [InlineData("Unlocks", true, "Achievement unlocked: Test achievement")]
    [InlineData("Progress", false, "Test achievement: 1/100")]
    [InlineData("Progress", true, "Achievement unlocked: Test achievement")]
    public void In_game_notices_respect_each_mode(string mode, bool unlocked, string expected)
    {
        string directory = Path.Combine(Path.GetTempPath(), "memoria-achievement-notice-" + Guid.NewGuid().ToString("N"));
        try
        {
            using RecreateGame game = new(new LaunchOptions { MuteAudio = true, AchievementsLocalOnly = true, SettingsDirectory = directory }, new GameSession(new GameState()));
            typeof(RecreateGame).GetField("uiPreferences", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(game, new UiPreferences().WithSetting("Achievement progress", mode));
            typeof(RecreateGame).GetMethod("ShowSaveNotice", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(string), typeof(double)])!.Invoke(game, ["Quick Saved", 5d]);
            AchievementSnapshot previous = new(new("test-progress"), 0, 100, false, Name: "Test achievement");
            AchievementSnapshot current = previous with { Counter = unlocked ? 100 : 1, Unlocked = unlocked };

            typeof(RecreateGame).GetMethod("PresentAchievementChange", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(game, [new AchievementChange(previous, current)]);

            NoticeWindow notice = (NoticeWindow)typeof(RecreateGame).GetField("noticeWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(game)!;
            Assert.Equal(expected, notice.Text);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
