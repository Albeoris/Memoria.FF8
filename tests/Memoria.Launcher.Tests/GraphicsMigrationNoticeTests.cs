using Avalonia.Controls;
using Memoria.FF8.Platform;

namespace Memoria.Launcher.Tests;

[Collection("Incident dialog UI")]
public sealed class GraphicsMigrationNoticeTests(LauncherHeadlessFixture fixture)
{
    [Fact]
    public async Task OnlyTheLauncherThatMigratedSettingsShowsTheNotice()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, """{"Graphics":{"Backend":"Direct3D11"}}""");
            await fixture.Session.Dispatch(async () =>
            {
                LauncherWindow original = new();
                try
                {
                    TextBlock notice = FindNotice(original);
                    Assert.False(notice.IsVisible);
                    await original.LoadGraphicsBackendAsync(path);
                    GraphicsBackend replacement = GraphicsBackendPreferences.Read(path);
                    Assert.Equal(Ui.Get("Core.GraphicsMigrationNotice", replacement.ToString()), notice.Text);
                    Assert.True(notice.IsVisible);
                    await original.LoadGraphicsBackendAsync(path);
                    Assert.True(notice.IsVisible);
                }
                finally
                {
                    original.Close();
                }

                LauncherWindow reopened = new();
                try
                {
                    await reopened.LoadGraphicsBackendAsync(path);
                    Assert.False(FindNotice(reopened).IsVisible);
                }
                finally
                {
                    reopened.Close();
                }
            }, TestContext.Current.CancellationToken);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static TextBlock FindNotice(LauncherWindow window)
    {
        return Assert.Single(Assert.IsType<Grid>(window.Content).Children.OfType<TextBlock>());
    }
}
