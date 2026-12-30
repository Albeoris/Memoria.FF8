using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9TitleTests
{
    [Fact]
    public void InteractiveLaunchShowsTheTitleAndExistingDirectRunsKeepTheirEntryPoint()
    {
        Assert.True(ShowTitle());
        Assert.True(ShowTitle("--language", "JP", "--output", "quick.ffsave"));
        Assert.False(ShowTitle("--new-game"));
        Assert.False(ShowTitle("--resume", "save"));
        Assert.False(ShowTitle("--auto-play"));
        Assert.False(Ff9Command.Parse(["--game-dir", ".", "--max-steps", "2"], headless: true).ShowTitle);
        Assert.False(ShowTitle("--frames", "2"));
        Assert.False(ShowTitle("--exit-after", "1"));
        Assert.False(ShowTitle("--capture-frame", "frame.png"));
        Assert.True(ShowTitle("--title", "--capture-frame", "frame.png", "--frames", "5"));
        Assert.Throws<ArgumentException>(() => ShowTitle("--title", "--resume", "save"));
        Assert.Throws<ArgumentException>(() => ShowTitle("--title", "--new-game"));
        Assert.Throws<ArgumentException>(() => ShowTitle("--title", "--auto-play"));
        Assert.Throws<ArgumentException>(() => ShowTitle("--new-game", "--resume", "save"));

        static bool ShowTitle(params string[] args)
        {
            return Ff9Command.Parse(["--game-dir", ".", .. args], headless: false).ShowTitle;
        }
    }

    [Fact]
    public void CrossWorldIsAnIndependentTitleActionAndContinueStillOpensTheSave()
    {
        using Ff9GameStart start = new(".", "US", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        int requested = 0;
        start.OpenCrossWorld += () => requested++;
        Assert.Null(start.UpdateTitle(new InputFrame { MenuVertical = -1 }));
        Assert.True(start.CrossWorldSelected);
        Assert.Null(start.UpdateTitle(new InputFrame { Confirm = true }, out Ff9TitleSound? sound));
        Assert.Equal(Ff9TitleSound.Select, sound);
        Assert.Equal(1, requested);
        start.ShowNotice("World transfer failed.");
        Assert.Null(start.UpdateTitle(default));
        Assert.Equal("World transfer failed.", start.Notice);
        Assert.Null(start.UpdateTitle(new InputFrame { MenuVertical = -1 }));
        Assert.Null(start.Notice);
        Assert.True(start.ContinueSelected);
        Assert.Null(start.UpdateTitle(new InputFrame { Confirm = true }));
        Assert.NotNull(start.Notice);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrUnreadableContinueStaysOnTitleAndCanBeDismissed(bool gamepad)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        string path = Path.Combine(directory.FullName, "quick.ffsave");
        try
        {
            using Ff9GameStart start = new(directory.FullName, "US", path);
            KeyboardInput input = new() { RecoveryNavigationEnabled = true };
            Assert.False(start.ContinueSelected);
            Press(Keys.Down, Buttons.DPadDown);
            Assert.True(start.ContinueSelected);
            Press(Keys.Enter, Buttons.A);
            Assert.NotNull(start.Notice);
            Assert.False(File.Exists(path));
            Press(Keys.Escape, Buttons.B);
            Assert.Null(start.Notice);
            File.WriteAllText(path, "{");
            Press(Keys.Enter, Buttons.A);
            Assert.NotNull(start.Notice);
            Assert.Equal("{", File.ReadAllText(path));
            Press(Keys.Up, Buttons.DPadUp);
            Assert.False(start.ContinueSelected);
            Assert.Null(start.Notice);

            void Press(Keys key, Buttons button)
            {
                Assert.Null(start.UpdateTitle(input.Read(default, gamepad ? Pad(Buttons.None) : default, true), out Ff9TitleSound? idle));
                Assert.Null(idle);
                Assert.Null(start.UpdateTitle(input.Read(gamepad ? default : new KeyboardState(key), gamepad ? Pad(button) : default, true), out Ff9TitleSound? sound));
                Assert.Equal(key switch
                {
                    Keys.Enter => Ff9TitleSound.Unavailable,
                    Keys.Escape => Ff9TitleSound.Cancel,
                    _ => Ff9TitleSound.Select
                }, sound);
            }

            static GamePadState Pad(Buttons button)
            {
                return new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, button);
            }
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    [Theory]
    [InlineData("FR")]
    [InlineData("US")]
    public void NewGameStartsAtTheOpeningAndContinueResumesTheQuickSaveInItsOwnLanguage(string newGameLanguage)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        string save = Path.Combine(directory.FullName, "quick.ffsave");
        try
        {
            string mods = Path.Combine(directory.FullName, "Mods");
            using Ff9GameStart first = new(path, "FR", save, mods);
            InputFrame confirm = new() { Confirm = true };
            Ff9Session game = Assert.IsType<Ff9Session>(first.UpdateTitle(confirm, out Ff9TitleSound? startSound));
            Assert.Equal(Ff9TitleSound.NewGame, startSound);
            Assert.Equal(0, game.Progress.Ticks);
            Assert.False(game.State.OpeningSkipRequested);
            for (int tick = 0; tick < 12; tick++)
            {
                game.Tick();
            }
            game.Save(save);
            byte[] original = File.ReadAllBytes(save);
            using Ff9GameStart next = new(path, newGameLanguage, save, mods);
            Assert.Equal(newGameLanguage, next.Resources.Language);
            Assert.Null(next.UpdateTitle(new InputFrame { MenuVertical = -1 }));
            Ff9Session resumed = Assert.IsType<Ff9Session>(next.UpdateTitle(confirm, out Ff9TitleSound? resumeSound));
            Assert.Equal(Ff9TitleSound.Continue, resumeSound);
            Assert.Equal("FR", next.Resources.Language);
            Assert.Equal(game.Progress.Ticks, resumed.Progress.Ticks);
            game.Tick();
            resumed.Tick();
            Assert.Equal(game.Capture(), resumed.Capture());
            CheckReturnToTitle();

            PlayerSaveStore store = new(save, directory.FullName, discoverOriginalSaves: false, gameDirectory: path, game: Memoria.FF7.Runtime.SessionGame.Ff9);
            first.Open(null, headless: true).Save(store.GetPath(1));
            Ff9Session slot = next.LoadSlot(store, 1);
            Assert.Equal("FR", next.Resources.Language);
            slot.Tick();
            CheckReturnToTitle();
            Assert.Equal(original, File.ReadAllBytes(save));

            void CheckReturnToTitle()
            {
                var previous = next.Resources;
                next.ReturnToTitle();
                Assert.Equal(newGameLanguage, next.Resources.Language);
                if (newGameLanguage == "FR")
                {
                    Assert.Same(previous, next.Resources);
                }
                else
                {
                    Assert.Throws<ObjectDisposedException>(() => previous.ReadWorldMap(false));
                }
                Ff9Session fresh = Assert.IsType<Ff9Session>(next.UpdateTitle(confirm));
                fresh.Tick();
                using MemoryStream payload = new(fresh.Capture());
                Assert.Equal(newGameLanguage, Ff9Session.ReadSaveLanguage(payload));
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
