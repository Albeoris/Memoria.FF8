using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
[SupportedOSPlatform("windows")]
public sealed class WindowModeControllerTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Transfer_restores_geometry_and_saved_windowed_placement(bool borderless, bool maximized)
    {
        RunWindowTest(() =>
        {
            WindowTransferState sourceState;
            WindowTransferPlacement windowedPlacement;
            using (Game source = new())
            {
                source.Window.Title = "Memoria window transfer source";
                source.Window.AllowUserResizing = true;
                GraphicsDeviceManager graphics = CreateGraphics(source);
                source.RunOneFrame();
                nint handle = NativeWindowsGameWindow.ResolveHandle(source.Window.Title);
                IGameWindowPlatform platform = WindowModeController.CreatePlatform(source.Window, graphics);
                if (maximized)
                {
                    platform.Maximize();
                }
                WindowModeController sourceController = new(platform);
                windowedPlacement = sourceController.CaptureTransfer().Placement;
                sourceController.Apply(borderless);
                using NativeWindowBackBufferSynchronizer synchronizer = new(source.Window, graphics, handle);
                synchronizer.Synchronize();
                sourceState = sourceController.CaptureTransfer();
                Assert.Equal(borderless, sourceState.Borderless);
            }
            using Game child = new();
            child.Window.Title = "Memoria window transfer child";
            child.Window.AllowUserResizing = true;
            GraphicsDeviceManager childGraphics = CreateGraphics(child);
            WindowModeController childController = WindowModeController.PrepareTransferChild(child.Window, childGraphics);
            child.RunOneFrame();
            nint childHandle = NativeWindowsGameWindow.ResolveHandle(child.Window.Title);
            Assert.False(IsWindowVisible(childHandle));
            childController.RestoreTransfer(sourceState);
            Assert.False(IsWindowVisible(childHandle));
            childController.RevealTransferChild();
            Assert.True(IsWindowVisible(childHandle));

            using NativeWindowBackBufferSynchronizer childSynchronizer = new(child.Window, childGraphics, childHandle);
            childSynchronizer.Synchronize();
            WindowTransferState restored = childController.CaptureTransfer();
            Assert.Equal(sourceState.Bounds, restored.Bounds);
            Assert.Equal(sourceState.Borderless, restored.Borderless);
            Assert.Equal(sourceState.ClientWidth, restored.ClientWidth);
            Assert.Equal(sourceState.ClientHeight, restored.ClientHeight);
            Assert.Equal(sourceState.BackBufferWidth, restored.BackBufferWidth);
            Assert.Equal(sourceState.BackBufferHeight, restored.BackBufferHeight);

            childController.Apply(false);
            WindowTransferPlacement placement = childController.CaptureTransfer().Placement;
            Assert.Equal(maximized, placement.Maximized);
            Assert.Equal(windowedPlacement.NormalBounds, placement.NormalBounds);
        });
    }

    [Fact]
    public void GameWindowIconSwitchesBetweenGamesAndRestoresTheOriginal()
    {
        RunWindowTest(() =>
        {
            using Game game = new();
            _ = CreateGraphics(game);
            game.Window.Title = "Memoria window icon test";
            game.RunOneFrame();
            nint handle = NativeWindowsGameWindow.ResolveHandle(game.Window.Title);
            (nint Large, nint Small) original = ReadIcons(handle);
            using (ApplicationWindowIcon icon = new())
            {
                icon.Apply(game.Window, ApplicationWindowIcon.SilverCrest);
                (nint Large, nint Small) lion = ReadIcons(handle);
                icon.Apply(game.Window, ApplicationWindowIcon.Meteor);
                (nint Large, nint Small) meteor = ReadIcons(handle);
                Assert.NotEqual(0, meteor.Large);
                Assert.NotEqual(0, meteor.Small);
                Assert.NotEqual(lion.Large, meteor.Large);
                Assert.NotEqual(lion.Small, meteor.Small);
                icon.Apply(game.Window, ApplicationWindowIcon.Meteor);
                Assert.Equal(meteor, ReadIcons(handle));
                icon.Apply(game.Window, ApplicationWindowIcon.SilverCrest);
                (nint Large, nint Small) restoredLion = ReadIcons(handle);
                Assert.NotEqual(meteor.Large, restoredLion.Large);
                Assert.NotEqual(meteor.Small, restoredLion.Small);
            }
            Assert.Equal(original, ReadIcons(handle));
        });
    }

    private static GraphicsDeviceManager CreateGraphics(Game game)
    {
        return new(game) { PreferredBackBufferWidth = 640, PreferredBackBufferHeight = 480, GraphicsProfile = GraphicsProfile.HiDef };
    }

    private static void RunWindowTest(Action validate)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows window geometry requires Windows.");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_WINDOW_MODE_TEST") == "1", "Set MEMORIA_FF8_WINDOW_MODE_TEST=1 to run this visible window check.");
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                validate();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Native window check timed out.");
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static (nint Large, nint Small) ReadIcons(nint window)
    {
        return (SendMessage(window, 0x007F, 1, 0), SendMessage(window, 0x007F, 0, 0));
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nuint parameter, nint value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);
}
