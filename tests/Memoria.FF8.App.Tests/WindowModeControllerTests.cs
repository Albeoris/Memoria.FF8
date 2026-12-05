using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class WindowModeControllerTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Transfer_restores_geometry_and_saved_windowed_placement(bool borderless, bool maximized)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows window geometry requires Windows.");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_WINDOW_MODE_TEST") == "1", "Set MEMORIA_FF8_WINDOW_MODE_TEST=1 to run the visible window mode check.");
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using Game source = new();
                using GraphicsDeviceManager sourceGraphics = new(source);
                source.RunOneFrame();
                Form sourceForm = (Form)Control.FromHandle(source.Window.Handle)!;
                source.Window.AllowUserResizing = true;
                sourceForm.Bounds = new System.Drawing.Rectangle(90, 110, 820, 640);
                sourceForm.Show();
                if (maximized)
                {
                    sourceForm.WindowState = FormWindowState.Maximized;
                }
                System.Drawing.Rectangle windowedBounds = maximized ? sourceForm.RestoreBounds : sourceForm.Bounds;
                WindowModeController sourceController = new(WindowModeController.CreatePlatform(source.Window, sourceGraphics));
                sourceController.Apply(borderless);
                WindowTransferState state = sourceController.CaptureTransfer();

                using Game child = new();
                using GraphicsDeviceManager childGraphics = new(child);
                WindowModeController childController = WindowModeController.PrepareTransferChild(child.Window, childGraphics);
                child.RunOneFrame();
                Form childForm = (Form)Control.FromHandle(child.Window.Handle)!;
                child.Window.AllowUserResizing = true;
                Assert.False(IsWindowVisible(child.Window.Handle));
                childController.RestoreTransfer(state);
                Assert.False(IsWindowVisible(child.Window.Handle));
                childController.RevealTransferChild();

                Assert.Equal(sourceForm.Bounds, childForm.Bounds);
                Assert.Equal(sourceForm.WindowState, childForm.WindowState);
                Assert.Equal(state.ClientWidth, childForm.ClientSize.Width);
                Assert.Equal(state.ClientHeight, childForm.ClientSize.Height);
                Assert.Equal(state.BackBufferWidth, child.GraphicsDevice.PresentationParameters.BackBufferWidth);
                Assert.Equal(state.BackBufferHeight, child.GraphicsDevice.PresentationParameters.BackBufferHeight);
                childController.Apply(false);
                Assert.Equal(maximized ? FormWindowState.Maximized : FormWindowState.Normal, childForm.WindowState);
                Assert.Equal(windowedBounds, maximized ? childForm.RestoreBounds : childForm.Bounds);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Window transfer check timed out.");
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Borderless_covers_monitor_and_restores_windowed_geometry(bool maximized)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows window geometry requires Windows.");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_WINDOW_MODE_TEST") == "1", "Set MEMORIA_FF8_WINDOW_MODE_TEST=1 to run the visible window mode check.");
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using Game game = new();
                using GraphicsDeviceManager graphics = new(game);
                game.RunOneFrame();
                Form form = (Form)Control.FromHandle(game.Window.Handle)!;
                game.Window.AllowUserResizing = true;
                form.Bounds = new System.Drawing.Rectangle(80, 100, 800, 600);
                form.Show();
                if (maximized)
                {
                    form.WindowState = FormWindowState.Maximized;
                }
                System.Drawing.Rectangle bounds = maximized ? form.RestoreBounds : form.Bounds;
                FormWindowState state = form.WindowState;
                System.Drawing.Rectangle monitor = Screen.FromHandle(game.Window.Handle).Bounds;
                WindowModeController controller = new(game.Window);
                controller.Apply(true);
                Assert.True(game.Window.IsBorderless);
                Assert.Equal(FormBorderStyle.None, form.FormBorderStyle);
                Assert.Equal(monitor, form.Bounds);
                Assert.Equal(form.ClientSize.Width, game.GraphicsDevice.PresentationParameters.BackBufferWidth);
                Assert.Equal(form.ClientSize.Height, game.GraphicsDevice.PresentationParameters.BackBufferHeight);
                controller.Apply(true);
                controller.Apply(false);
                Assert.False(game.Window.IsBorderless);
                Assert.Equal(FormBorderStyle.Sizable, form.FormBorderStyle);
                Assert.Equal(state, form.WindowState);
                Assert.Equal(bounds, maximized ? form.RestoreBounds : form.Bounds);
                Assert.Equal(form.ClientSize.Width, game.GraphicsDevice.PresentationParameters.BackBufferWidth);
                Assert.Equal(form.ClientSize.Height, game.GraphicsDevice.PresentationParameters.BackBufferHeight);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Window mode check timed out.");
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    [Fact]
    public void GameWindowIconSwitchesBetweenGamesAndRestoresTheOriginal()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows icons require Windows.");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_WINDOW_MODE_TEST") == "1", "Set MEMORIA_FF8_WINDOW_MODE_TEST=1 to run the visible window icon check.");
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using Game game = new();
                using GraphicsDeviceManager graphics = new(game);
                game.Window.Title = "Memoria window icon test";
                game.RunOneFrame();
                (nint Large, nint Small) original = ReadIcons(game.Window);
                using (ApplicationWindowIcon icon = new())
                {
                    icon.Apply(game.Window, ApplicationWindowIcon.SilverCrest);
                    (nint Large, nint Small) lion = ReadIcons(game.Window);
                    icon.Apply(game.Window, ApplicationWindowIcon.Meteor);
                    (nint Large, nint Small) meteor = ReadIcons(game.Window);
                    Assert.NotEqual(0, meteor.Large);
                    Assert.NotEqual(0, meteor.Small);
                    Assert.NotEqual(lion.Large, meteor.Large);
                    Assert.NotEqual(lion.Small, meteor.Small);
                    icon.Apply(game.Window, ApplicationWindowIcon.Meteor);
                    Assert.Equal(meteor, ReadIcons(game.Window));
                    icon.Apply(game.Window, ApplicationWindowIcon.SilverCrest);
                    (nint Large, nint Small) restoredLion = ReadIcons(game.Window);
                    Assert.NotEqual(meteor.Large, restoredLion.Large);
                    Assert.NotEqual(meteor.Small, restoredLion.Small);
                }
                Assert.Equal(original, ReadIcons(game.Window));
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Window icon check timed out.");
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static (nint Large, nint Small) ReadIcons(GameWindow window) =>
        (SendMessage(window.Handle, 0x007F, 1, 0), SendMessage(window.Handle, 0x007F, 0, 0));

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nuint parameter, nint value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);
}
