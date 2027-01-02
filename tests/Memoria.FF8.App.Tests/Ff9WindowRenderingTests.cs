using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9WindowRenderingTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(30, 1, 0)]
    [InlineData(31, 1, 1)]
    [InlineData(1800, 60, 59)]
    [InlineData(1801, 60, 60)]
    public void TimerDigitsUseWholeSecondsRemainingWithoutChangingTheScriptValue(int ticks, int script, int visible)
    {
        GameProgress progress = new() { TimerTicks = ticks };
        Assert.Equal(script, progress.TimerSeconds);
        Assert.Equal(visible, progress.DisplayedTimerSeconds);
    }

    [Theory]
    [InlineData(0, "00:00:00", 200, 200, 200)]
    [InlineData(359999, "99:59:59", 200, 200, 200)]
    [InlineData(360000, "00:00:00", 208, 96, 80)]
    [InlineData(720000, "00:00:00", 200, 176, 64)]
    [InlineData(1080000, "00:00:00", 104, 192, 216)]
    [InlineData(1440000, "00:00:00", 184, 128, 224)]
    [InlineData(1800000, "00:00:00", 120, 200, 64)]
    [InlineData(2160000, "99:59:59", 120, 200, 64)]
    public void PartyClockChangesColorEveryHundredHoursAndStopsAtTheLastGreenSecond(int seconds, string display, int red, int green, int blue)
    {
        Assert.Equal((display, new Color(red, green, blue)), Ff9Scene.PartyClock(seconds * Ff9Session.FieldTicksPerSecond));
    }

    [Fact]
    public void TutorialTextOffsetsResetEachLineAndThePanelIncludesTheIllustration()
    {
        DialogPage page = Assert.Single(DialogPage.Parse("[STRT=300,12][YSUB=5]A\n[YSUB=5]B\n[ICON=769][ENDN]"));
        Assert.Equal((300, 12), page.Window);
        MessagePart[] parts =
        [
            new(MessagePartKind.Vertical, "", -5),
            new(MessagePartKind.Text, "A\n"),
            new(MessagePartKind.Vertical, "", -5),
            new(MessagePartKind.Text, "B\n"),
            new(MessagePartKind.Icon, "", 769)
        ];
        Ff9MessageLayout layout = Ff9MessageLayout.Create(parts, null, 200, 1, 12, value => value.Length * 5, _ => 80, _ => 60);
        Assert.Equal([-5f, 7f, 24f], layout.Lines.Select(line => line.Position.Y));
        Assert.Equal(84, layout.Height);
        Assert.Equal(80, layout.Width);
    }

    [Fact]
    public void SlicedFramesKeepTheTrimmedMarginAndMeetTheTiledBodyAtTheAuthoredInset()
    {
        using Ff9Resources resources = Installed("US");
        UnityUiAtlas atlas = resources.ReadUiAtlas("Gray Atlas");
        using GpuTestDevice device = new();
        using UnitySpriteSheet sheet = new(device.Device, atlas);
        using RenderTarget2D target = device.CreateTarget(400, 200);
        using SpriteBatch batch = new(device.Device);
        BattleCommandHud commands = resources.BattleCommands;
        BattleMenuFrame[] menus = [commands.Commands, commands.Targets, resources.BattleItems.Frame, resources.BattleAbilities.Frame];
        foreach (BattleMenuFrame menu in menus)
        {
            Assert.Equal(resources.Windows.Body, menu.Body.Sprite);
            Assert.True(atlas.Sprites.ContainsKey(menu.Border.Sprite));
        }
        Assert.Equal(resources.Windows.Body, resources.BattleHud.MessageBody.Sprite);
        foreach (string border in new[] { "dialog_frame_chat", commands.Commands.Border.Sprite })
        {
            device.Device.SetRenderTarget(target);
            device.Device.Clear(Color.Transparent);
            Rectangle body = target.Bounds;
            body.Inflate(-(int)resources.Windows.DialogInset.X, -(int)resources.Windows.DialogInset.Y);
            batch.Begin(samplerState: SamplerState.PointClamp);
            sheet.DrawTiled(batch, resources.Windows.Body, body, 1);
            sheet.DrawSliced(batch, border, target.Bounds, 1);
            batch.End();
            Color[] pixels = GpuTestDevice.Read(target);
            UnityInsets padding = atlas.Sprites[border].Padding;
            for (int y = 0; y < body.Center.Y; y++)
            {
                Assert.Equal(y >= padding.Top, pixels[y * target.Width + body.Center.X].A > 0);
            }
            for (int x = 0; x < body.Center.X; x++)
            {
                Assert.Equal(x >= padding.Left, pixels[body.Center.Y * target.Width + x].A > 0);
            }
        }
    }

    [Fact]
    public void TitleChoicesUseTheirLocalizedSpritesAndRetainTheThirdHostAction()
    {
        using Ff9Resources resources = Installed("FR");
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 672);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        using Ff9GameStart start = new(".", "FR", Path.Combine(directory, "quick.ffsave"), Path.Combine(directory, "mods"));
        int requests = 0;
        start.OpenCrossWorld += () => requests++;
        Color[] first = Draw();
        Assert.Null(start.UpdateTitle(new Memoria.FF8.Runtime.InputFrame { MenuVertical = 1 }));
        Assert.True(start.ContinueSelected);
        Color[] second = Draw();
        Assert.False(first.AsSpan().SequenceEqual(second));
        Assert.Null(start.UpdateTitle(new Memoria.FF8.Runtime.InputFrame { MenuVertical = 1 }));
        Assert.True(start.CrossWorldSelected);
        Color[] third = Draw();
        Assert.False(second.AsSpan().SequenceEqual(third));

        KeyboardInput keyboard = new() { RecoveryNavigationEnabled = true };
        Ff9DebugRoom room = new(_ => Assert.Fail("Unexpected remap"), () => requests++, () => Assert.Fail("Unexpected save"), message => Assert.Fail(message));
        UiPreferences preferences = new();
        Viewport viewport = new(0, 0, target.Width, target.Height);
        KeyboardState keys = new(Keys.F2);
        HostMenuInput frame = new(keyboard, keyboard.Read(keys, true), keys, default, default, true, 1, 0);
        Assert.True(room.Update(frame, viewport, null, false, "FR", preferences));
        MenuController menu = Assert.IsType<MenuController>(room.Menu);
        device.Device.SetRenderTarget(target);
        scene.DrawDebugRoom(menu, target.Bounds, TimeSpan.Zero);
        Color[] debug = GpuTestDevice.Read(target);
        Assert.False(third.AsSpan().SequenceEqual(debug));
        Assert.Contains(debug, color => color.R > 150 && color.G > 150 && color.B > 150);
        keys = new KeyboardState(Keys.Escape);
        Assert.True(room.Update(frame with { Input = keyboard.Read(keys, true), Keys = keys, Frame = 2 }, viewport, null, false, "FR", preferences));
        Assert.Null(room.Menu);
        Assert.Equal(0, requests);
        Assert.True(third.AsSpan().SequenceEqual(Draw()));
        Assert.Null(start.UpdateTitle(new Memoria.FF8.Runtime.InputFrame { Confirm = true }));
        Assert.Equal(1, requests);

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.DrawTitle(target.Bounds, 1, start);
            return GpuTestDevice.Read(target);
        }
    }

    [Fact]
    public void WindowBodyRepeatsTheInnerTexelsFromTheLowerLeftAndClipsTheLastTile()
    {
        using Ff9Resources resources = Installed("US");
        UnityUiAtlas atlas = resources.ReadUiAtlas("Gray Atlas");
        using GpuTestDevice device = new();
        using UnitySpriteSheet sheet = new(device.Device, atlas);
        string body = resources.Windows.Body;
        using Texture2D texture = sheet.CopySprite(body);
        Color[] source = new Color[texture.Width * texture.Height];
        texture.GetData(source);
        UnityInsets border = atlas.Sprites[body].Border;
        int width = texture.Width - border.Left - border.Right;
        int height = texture.Height - border.Top - border.Bottom;
        using RenderTarget2D target = device.CreateTarget(width * 2 + 11, height * 2 + 7);
        device.Device.SetRenderTarget(target);
        using SpriteBatch batch = new(device.Device);
        batch.Begin(blendState: BlendState.Opaque, samplerState: SamplerState.PointClamp);
        sheet.DrawTiled(batch, body, target.Bounds, 1 / atlas.PixelSize);
        batch.End();
        Color[] pixels = GpuTestDevice.Read(target);
        for (int y = 0; y < target.Height; y++)
        {
            int row = border.Top + height - 1 - (target.Height - 1 - y) % height;
            for (int x = 0; x < target.Width; x++)
            {
                Assert.Equal(source[row * texture.Width + border.Left + x % width], pixels[y * target.Width + x]);
            }
        }
    }

    [Fact]
    public void WindowColorSwapsBothAtlasesInTheOpenScene()
    {
        using Ff9Resources resources = Installed("US");
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [0, -1, -1, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu { Page = PartyPage.Config };
        UiPreferences gray = new();
        UiPreferences blue = gray with { Ff9BlueWindows = true };
        using Frame frame = new(resources, blue);
        VerifyColors();
        session.State.Menu.Page = PartyPage.Main;
        VerifyColors();
        session.State.Menu = null;
        session.State.Shop = new ShopMenu();
        VerifyColors();
        session.State.Shop = null;
        session.State.SavePrompt = true;
        session.Progress.TimerVisible = true;
        VerifyColors();

        void VerifyColors()
        {
            Color[] original = frame.Draw(session);
            frame.ApplyPreferences(gray);
            Color[] changed = frame.Draw(session);
            Assert.True(original.Sum(pixel => pixel.B - pixel.R) > changed.Sum(pixel => pixel.B - pixel.R));
            frame.ApplyPreferences(blue);
            Assert.True(original.AsSpan().SequenceEqual(frame.Draw(session)));
        }
    }

    [Theory]
    [InlineData("US")]
    [InlineData("ES")]
    public void MenuBackgroundsPauseAndCountdownDrawFromTheirOwnPrefabs(string language)
    {
        using Ff9Resources resources = Installed(language);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [-1, 0, -1, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.Progress.Gil = 5000;
        session.Progress.AddItem(236, 1);
        using Frame frame = new(resources);
        session.State.Menu = new PartyMenu();
        Color[] main = frame.Draw(session);
        Color[] paused = frame.Draw(session, paused: true);
        Assert.False(main.AsSpan().SequenceEqual(paused));
        session.Configuration.Attack9999 = true;
        Assert.False(paused.AsSpan().SequenceEqual(frame.Draw(session, paused: true)));
        session.Configuration.Attack9999 = false;
        foreach (PartyPage page in new[] { PartyPage.Inventory, PartyPage.Status, PartyPage.Gear })
        {
            session.State.Menu.Page = page;
            Assert.False(main.AsSpan().SequenceEqual(frame.Draw(session)));
        }
        session.State.Menu = null;
        session.State.Shop = new ShopMenu();
        Color[] buy = frame.Draw(session);
        session.State.Shop.Selling = true;
        Assert.False(buy.AsSpan().SequenceEqual(frame.Draw(session)));
        session.State.Shop = new ShopMenu { Shop = resources.Party.Shops.Length };
        Assert.False(buy.AsSpan().SequenceEqual(frame.Draw(session)));
        session.State.Shop = null;
        session.State.SavePrompt = true;
        Color[] hidden = frame.Draw(session);
        session.Progress.TimerVisible = true;
        session.Progress.TimerRunning = true;
        session.Progress.TimerTicks = 1801;
        Color[] minute = frame.Draw(session);
        Assert.False(hidden.AsSpan().SequenceEqual(minute));
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.True(minute.AsSpan().SequenceEqual(frame.Draw(session)));
        session.Progress.TickTimer();
        Assert.False(minute.AsSpan().SequenceEqual(frame.Draw(session)));
        session.Progress.TimerRunning = false;
        session.Progress.Ticks = 0;
        Color[] blink = frame.Draw(session);
        session.Progress.Ticks = Ff9Session.FieldTicksPerSecond - 1;
        Assert.False(blink.AsSpan().SequenceEqual(frame.Draw(session)));
    }

    [Theory]
    [InlineData("US")]
    [InlineData("UK")]
    [InlineData("FR")]
    [InlineData("GR")]
    [InlineData("IT")]
    [InlineData("ES")]
    [InlineData("JP")]
    public void TetraMasterDrawsEachReachedPhaseWithoutAdvancingTheMatch(string language)
    {
        using Ff9Resources resources = Installed(language);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.AddItem(516, 5);
        session.State.QuadMist = QuadMistMatch.Open(session.Progress, resources.CardRules, 124);
        Ff9AutoPlayController auto = new(session);
        using Frame frame = new(resources);
        HashSet<(QuadMistPhase Phase, int Tutorial)> seen = [];
        for (int tick = 0; tick < 4096 && session.State.QuadMist is { } cards; tick++)
        {
            if (seen.Add((cards.Phase, cards.Tutorial)))
            {
                byte[] snapshot = session.Capture();
                Color[] view = frame.Draw(session);
                Assert.True(snapshot.AsSpan().SequenceEqual(session.Capture()));
                if (cards.Phase == QuadMistPhase.Confirm)
                {
                    cards.Yes = !cards.Yes;
                    Assert.False(view.AsSpan().SequenceEqual(frame.Draw(session)));
                    cards.Yes = !cards.Yes;
                }
                if (cards.Phase == QuadMistPhase.Place)
                {
                    session = Ff9Session.Restore(resources, snapshot);
                    auto = new Ff9AutoPlayController(session);
                    Assert.True(view.AsSpan().SequenceEqual(frame.Draw(session)));
                }
            }
            session.Tick(auto.NextInput());
        }
        Assert.Null(session.State.QuadMist);
        Assert.Contains((QuadMistPhase.Select, 1), seen);
        Assert.Contains((QuadMistPhase.Hand, 2), seen);
        Assert.Contains((QuadMistPhase.Hand, 3), seen);
        foreach (QuadMistPhase phase in new[] { QuadMistPhase.Select, QuadMistPhase.Confirm, QuadMistPhase.Coin, QuadMistPhase.Hand, QuadMistPhase.Place, QuadMistPhase.Score })
        {
            Assert.Contains((phase, 0), seen);
        }
    }

    [Fact]
    public void CardImpactAndPointCountdownResumeAtTheDisplayedFrame()
    {
        using Ff9Resources resources = Installed("US");
        Ff9Session session = Ff9Session.NewGame(resources);
        var deck = resources.CardRules.Decks.Cards;
        int strong = Enumerable.Range(0, deck.Count).MaxBy(index => deck[index].Attack);
        session.Progress.AddItem(512 + strong, 5);
        QuadMistMatch match = QuadMistMatch.Open(session.Progress, resources.CardRules, 124);
        session.State.QuadMist = match;
        Ff9AutoPlayController auto = new(session);
        for (int tick = 0; tick < 300 && match.Phase != QuadMistPhase.Coin; tick++)
        {
            session.Tick(auto.NextInput());
        }
        Assert.Equal(QuadMistPhase.Coin, match.Phase);
        Array.Fill(match.Board, QuadMistMatch.Empty);
        match.Phase = QuadMistPhase.Place;
        match.PlayerTurn = true;
        match.Delay = 0;
        match.Cursor = 5;
        match.HandSlot = 0;
        match.Pieces[0] = match.Pieces[0] with { Attack = deck[strong].Attack, Arrows = 4, Type = 0 };
        match.Pieces[5] = match.Pieces[5] with { Arrows = 64 };
        match.Board[6] = 5;
        match.Handle(Ff9Session.ConfirmButton, session.Progress, resources.CardRules);
        Assert.Equal(QuadMistPhase.Battle, match.Phase);
        Assert.Equal(6, match.Defender);
        using Frame frame = new(resources);
        Color[] opening = frame.Draw(session);
        Color[] impact = AdvanceTo(42);
        Assert.False(opening.AsSpan().SequenceEqual(impact));
        Color[] numbers = AdvanceTo(78);
        Assert.InRange(match.CardPoints(true), match.AttackRoll, match.AttackStart);
        Ff9Session restored = Ff9Session.Restore(resources, session.Capture());
        Assert.True(numbers.AsSpan().SequenceEqual(frame.Draw(restored)));
        Color[] result = AdvanceTo(93);
        Assert.Equal(match.AttackRoll, match.CardPoints(true));
        Assert.False(numbers.AsSpan().SequenceEqual(result));

        Color[] AdvanceTo(int tick)
        {
            while (match.DuelTick < tick && match.Phase == QuadMistPhase.Battle)
            {
                match.Handle(0, session.Progress, resources.CardRules);
            }
            Assert.Equal(QuadMistPhase.Battle, match.Phase);
            return frame.Draw(session);
        }
    }

    [Fact]
    public void TheFirstUnscriptedStreetFrameIsBlackThenTheFieldFillsTheAvailableWidth()
    {
        using Ff9Resources resources = Installed("US");
        Ff9Session session = Ff9Session.NewGame(resources);
        session.ChangeField(101);
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(1720, 720);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences { BlurFieldSideBars = false }, false);
        KeyboardInput keyboard = new();
        Assert.DoesNotContain(Draw(), pixel => pixel.R + pixel.G + pixel.B > 0);
        session.State.Frame = 1;
        session.Progress.Ticks++;
        Color[] street = Draw();
        foreach (int x in new[] { 1, target.Width / 2, target.Width - 2 })
        {
            int pixels = Enumerable.Range(0, target.Height).Count(y => street[y * target.Width + x].R > 10);
            Assert.True(pixels > 100, $"Visible pixels at x={x}: {pixels}");
        }

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    private static Ff9Resources Installed(string language)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX menu resources.");
        return new Ff9Resources(path, language);
    }

    private sealed class Frame : IDisposable
    {
        private readonly GpuTestDevice device = new();
        private readonly PcmAudioOutput output = new(new PcmMixer());
        private readonly KeyboardInput keyboard = new();
        private readonly RenderTarget2D target;
        private readonly Ff9Scene scene;

        public Frame(Ff9Resources resources, UiPreferences? preferences = null)
        {
            target = device.CreateTarget(960, 672);
            scene = new Ff9Scene(device.Device, output, resources, "", preferences ?? new UiPreferences(), false);
        }

        public void ApplyPreferences(UiPreferences preferences)
        {
            scene.ApplyPreferences(preferences);
        }

        public Color[] Draw(Ff9Session session, bool paused = false)
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, paused, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }

        public void Dispose()
        {
            scene.Dispose();
            target.Dispose();
            output.Dispose();
            device.Dispose();
        }
    }
}
