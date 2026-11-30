using Avalonia;
using Avalonia.Controls;
using Avalonia.Themes.Fluent;

namespace Memoria.Launcher.Tests;

[Collection("Incident dialog UI")]
public sealed class LauncherDialogsTests(LauncherHeadlessFixture fixture)
{
    [Fact]
    public async Task UpdateRestartConfirmationStaysCompactWithMaximizedOwner()
    {
        await fixture.Session.Dispatch(() =>
        {
            Application.Current!.Styles.Add(new FluentTheme());
            Window owner = new() { Width = 1100, Height = 700, WindowState = WindowState.Maximized };
            owner.Show();
            try
            {
                Task<bool> result = LauncherDialogs.ConfirmAsync(owner, Ui.Get("Updates.RestartTitle"), Ui.Get("Updates.RestartLauncher"));
                Window dialog = Assert.Single(owner.OwnedWindows);
                try
                {
                    Assert.Equal(WindowState.Normal, dialog.WindowState);
                    Assert.Equal(WindowStartupLocation.CenterOwner, dialog.WindowStartupLocation);
                    Assert.False(dialog.CanResize);
                    Assert.False(dialog.CanMaximize);
                    Assert.False(dialog.CanMinimize);
                    Assert.InRange(dialog.ClientSize.Width, 360, 500);
                    Assert.InRange(dialog.ClientSize.Height, 100, 300);
                }
                finally
                {
                    dialog.Close();
                }

                Assert.True(result.IsCompletedSuccessfully);
                Assert.False(result.Result);
            }
            finally
            {
                owner.Close();
            }
        }, CancellationToken.None);
    }
}
