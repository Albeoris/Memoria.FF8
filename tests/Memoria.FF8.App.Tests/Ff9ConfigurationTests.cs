using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9ConfigurationTests
{
    [Fact]
    public void ConfigurationKeepsAllPcRowsInDisplayOrder()
    {
        PartySetting[] expected =
        [
            PartySetting.Sound, PartySetting.SoundEffect, PartySetting.Controller, PartySetting.Cursor,
            PartySetting.Atb, PartySetting.BattleCamera, PartySetting.SkipBattleCamera, PartySetting.Movement,
            PartySetting.FieldMessage, PartySetting.BattleSpeed, PartySetting.HereIcon, PartySetting.WindowColor,
            PartySetting.Vibration, PartySetting.ControlTutorial, PartySetting.CombatTutorial, PartySetting.Title, PartySetting.QuitGame
        ];
        Assert.Equal(expected, PartyMenu.ConfigurationRows.ToArray());
    }

    [Fact]
    public void MovieVolumeCommandsAndLiveEffectMuteKeepTheirOwnLevels()
    {
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9FieldAudio field = new(output, (_, _) => null, (_, _) => throw new InvalidOperationException(), error => Assert.Fail(error.Message));
        UiPreferences preferences = new() { SoundVolume = 61 };
        field.Dispatch(new FieldSound(0x620a, -1, 32, 0, 0));
        Ff9Configuration.ApplyAudio(preferences, output, field);
        Assert.Equal(0.61 * 32 / 127, output.Movie.Gain, 10);
        Ff9Configuration.ApplyAudio(preferences with { Ff9MuteEffects = true }, output, field);
        field.Dispatch(new FieldSound(0x620a, -1, 64, 0, 0));
        Assert.Equal(0d, output.Movie.Gain);
        Ff9Configuration.ApplyAudio(preferences, output, field);
        Assert.Equal(0.61 * 64 / 127, output.Movie.Gain, 10);
    }

    [Fact]
    public void MutingPreservesTheSavedLevelsAndControllerOptions()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            GlobalSettingsPaths paths = new(isolatedDirectory: directory.FullName);
            UiPreferences preferences = new() { MusicVolume = 37, SoundVolume = 61 };
            ControlsProfile profile = ControlsProfile.CreateDefault().WithControllerSettings(0.25f, 0.3f, 0.75f, ControllerPresentation.Xbox, vibrationIntensityPercent: 70);
            PartySettings initial = Ff9Configuration.Read(preferences, profile);
            using PcmAudioOutput output = new(new PcmMixer());
            PartySettings muted = initial with { Music = false, Effects = false, Run = true, CursorMemory = true, BattleSpeedPercent = 300, FieldMessageSpeed = 6, BlueWindows = true, HideHereIcon = true, ActiveTime = true, FixedCamera = true, SkipBattleCamera = true };
            Ff9Configuration.Save(paths, preferences, profile, muted);
            preferences = UiPreferences.Load(paths.UiPreferencesPath);
            Assert.Equal(muted, Ff9Configuration.Read(preferences, profile));
            Ff9Configuration.ApplyAudio(preferences, output);
            Assert.Equal(0d, output.Music.Gain);
            Assert.Equal(0d, output.Effects.Gain);
            Assert.Equal(0d, output.Movie.Gain);
            Ff9Configuration.Save(paths, preferences, profile, muted with { Vibration = false });
            ControlsProfile saved = ControlsProfile.Load(paths.ControlsPreferencesPath);
            Assert.Equal(profile.Controller with { VibrationEnabled = false }, saved.Controller);
            Ff9Configuration.Save(paths, preferences, saved, initial with { Vibration = false });
            preferences = UiPreferences.Load(paths.UiPreferencesPath);
            Ff9Configuration.ApplyAudio(preferences, output);
            Assert.Equal(0.37, output.Music.Gain);
            Assert.Equal(0.61, output.Effects.Gain);
            Assert.Equal(0.61, output.Movie.Gain);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false, "config-keyboard")]
    [InlineData(true, "config-controller")]
    public void BothControlChoicesReachTheWritableHostRemapper(bool controller, string screen)
    {
        KeyboardInput keyboard = new();
        ControlsProfile? saved = null;
        Ff9DebugRoom room = new(profile => saved = profile, () => Assert.Fail(), () => Assert.Fail(), _ => Assert.Fail());
        room.OpenControls(keyboard, controller, "US", new UiPreferences(), default);
        MenuController menu = Assert.IsType<MenuController>(room.Menu);
        Assert.Equal(screen, menu.ScreenId);
        menu.SelectEntry(screen, nameof(ControlAction.QuickSave));
        menu.Navigate(GameUi.MenuInput.Alternate);
        Assert.Contains(menu.Entries, entry => entry.Id == "capture");
        menu.Navigate(GameUi.MenuInput.Cancel);
        menu.Navigate(GameUi.MenuInput.Confirm);
        Assert.True(menu.IsCapturingControls);
        menu.UpdateControlsCapture(default, default, true);
        GamePadState neutral = controller ? new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, []) : default;
        if (controller)
        {
            menu.UpdateControlsCapture(default, new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, [Buttons.LeftStick]), true);
        }
        else
        {
            menu.UpdateControlsCapture(new KeyboardState(Keys.F3), default, true);
        }
        menu.UpdateControlsCapture(default, neutral, true);
        Assert.Same(saved, keyboard.Profile);
        Assert.Equal(screen, menu.ScreenId);
        InputChord binding = Assert.Single(keyboard.Profile.GetBindings(ControlAction.QuickSave, controller ? ControlDevice.Controller : ControlDevice.Keyboard));
        if (controller)
        {
            Assert.Equal(Buttons.LeftStick, Assert.Single(binding.Buttons));
        }
        else
        {
            Assert.Equal(Keys.F3, Assert.Single(binding.Keys));
        }
        menu.Navigate(GameUi.MenuInput.Cancel);
        Assert.False(menu.IsOpen);
    }

    [Theory]
    [InlineData(0, 8)]
    [InlineData(1, 14)]
    [InlineData(2, 20)]
    [InlineData(3, 32)]
    [InlineData(4, 48)]
    [InlineData(5, 80)]
    [InlineData(6, 128)]
    public void FieldMessageSpeedPreservesExplicitRatesAndResetsAfterTheOverride(int speed, int expected)
    {
        DialogPage page = DialogPage.Parse("ABC[SPED=2]D[SPED=-1][NUMB=0][INCS]")[0];
        DialogStep timing = Assert.Single(page.ResolveTiming(_ => 5, speed));
        Assert.Equal([expected, 4, expected], timing.Runs.Select(run => run.Speed));
        Assert.Equal(8d / expected + 0.25, Assert.Single(timing.Signals).Seconds, 10);
    }

    [Fact]
    public void RestoredMessageKeepsItsSignalDeadlineAndTheNextPageUsesTheHostChoice()
    {
        using Ff9Resources resources = Installed("US");
        Ff9Session session = CreateSession(resources);
        DialogContext context = new(session.Progress, resources, session.Field, session.State.MessageValues, -1, 0);
        DialogPage page = DialogPage.Parse("ABCDEFGH[INCS]")[0];
        DialogState dialog = new();
        int signal = 0;
        int choice = 0;
        int buttons = 0;
        dialog.BeginPage(page, context, ref signal, ref choice);
        dialog.Advance(page, context, ref buttons, ref signal, ref choice);
        DialogState restored = System.Text.Json.JsonSerializer.Deserialize<DialogState>(System.Text.Json.JsonSerializer.Serialize(dialog))!;
        context = context with { MessageSpeed = 6 };
        restored.Restore(page, context);
        for (int i = 1; i < Ff9Session.FieldTicksPerSecond; i++)
        {
            Assert.Equal(0, signal);
            restored.Advance(page, context, ref buttons, ref signal, ref choice);
        }
        Assert.Equal(1, signal);
        restored.BeginPage(page, context, ref signal, ref choice);
        Assert.Equal(128, restored.Timing![0].Runs[0].Speed);
    }

    [Fact]
    public void ConfigRestoresItsSelectionWithoutImportingThePreviousHostsSettings()
    {
        using Ff9Resources resources = Installed("US");
        Ff9Session session = CreateSession(resources);
        Press(0x10);
        Assert.Equal(PartyAction.Config, session.State.Menu!.Action);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(PartyPage.Config, session.State.Menu.Page);
        session.Configuration.Save = _ => false;
        Press(0x20);
        Assert.True(session.Configuration.Settings.Music);
        session.Configuration.Save = _ => true;
        Press(0x80);
        Assert.False(session.Configuration.Settings.Music);
        Press(0x40);
        Press(0x20);
        Assert.False(session.Configuration.Settings.Effects);
        Press(0x40);
        List<bool> devices = [];
        session.Configuration.OpenControls = devices.Add;
        Press(Ff9Session.ConfirmButton);
        Press(0x20);
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.Equal(new PartySettings(), session.Configuration.Settings);
        session.Configuration.OpenControls = devices.Add;
        Press(Ff9Session.ConfirmButton);
        Assert.Equal([false, true], devices);
        Press(0x40);
        Press(0x20);
        Assert.True(session.Configuration.Settings.CursorMemory);
        Press(0x40);
        Press(0x20);
        Assert.True(session.Configuration.Settings.ActiveTime);
        Press(0x40);
        Press(0x20);
        Assert.True(session.Configuration.Settings.FixedCamera);
        Press(0x40);
        Press(0x20);
        Assert.True(session.Configuration.Settings.SkipBattleCamera);
        Press(0x40);
        Press(0x20);
        Assert.True(session.Configuration.IsRunning(0));
        Assert.False(session.Configuration.IsRunning(Ff9Session.CancelButton));
        Press(0x40);
        Press(0x20);
        Assert.Equal(4, session.Configuration.Settings.FieldMessageSpeed);
        Press(0x40);
        Press(0x20);
        Assert.Equal(300, session.Configuration.Settings.BattleSpeedPercent);
        Press(0x80);
        Press(0x80);
        Assert.Equal(50, session.Configuration.Settings.BattleSpeedPercent);
        Press(0x40);
        Press(0x20);
        Assert.True(session.Configuration.Settings.HideHereIcon);
        Press(0x40);
        Press(0x20);
        Assert.True(session.Configuration.Settings.BlueWindows);
        Press(0x40);
        Press(0x20);
        Assert.False(session.Configuration.Settings.Vibration);
        Press(Ff9Session.CancelButton);
        Assert.Equal(PartyPage.Main, session.State.Menu!.Page);
        session.Tick(new FieldInput(Ff9Session.CancelButton));
        Assert.Null(session.State.Menu);
        Press(Ff9Session.MenuButton);
        Assert.Equal(PartyAction.Config, session.State.Menu!.Action);

        void Press(int button)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
        }
    }

    [Theory]
    [InlineData("US")]
    [InlineData("UK")]
    [InlineData("FR")]
    [InlineData("GR")]
    [InlineData("IT")]
    [InlineData("ES")]
    [InlineData("JP")]
    public void InstalledPanelAnimatesInBothDirectionsAndDisplaysEverySetting(string language)
    {
        using Ff9Resources resources = Installed(language);
        Ff9Session session = CreateSession(resources);
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Press(0x10);
        Color[] opening = Render(0.04);
        Color[] main = Render(0.3);
        Assert.False(opening.AsSpan().SequenceEqual(main));
        scene.FastForward = true;
        Color[] acceleratedMain = Render(0);
        Assert.False(main.AsSpan().SequenceEqual(acceleratedMain));
        scene.FastForward = false;
        Press(Ff9Session.ConfirmButton);
        Color[] entering = Render(0.07);
        Color[] config = Render(0.3);
        Assert.False(entering.AsSpan().SequenceEqual(config));
        foreach (PartySetting setting in PartyMenu.ConfigurationRows)
        {
            Assert.Equal(setting, session.State.Menu!.Setting);
            if (setting is PartySetting.Title or PartySetting.QuitGame)
            {
                Press(Ff9Session.ConfirmButton);
                Assert.False(config.AsSpan().SequenceEqual(Render(0.01)));
                Press(Ff9Session.CancelButton);
            }
            else if (setting is not (PartySetting.ControlTutorial or PartySetting.CombatTutorial))
            {
                Press(0x20);
                Assert.False(config.AsSpan().SequenceEqual(Render(0.01)));
            }
            Press(0x40);
            config = Render(0.01);
        }
        foreach (PartyBooster booster in Enum.GetValues<PartyBooster>())
        {
            Assert.Equal(booster, session.State.Menu!.Booster);
            Press(Ff9Session.ConfirmButton);
            Assert.False(config.AsSpan().SequenceEqual(Render(0.01)));
            Press(Ff9Session.CancelButton);
            Press(0x20);
            config = Render(0.01);
        }
        Press(Ff9Session.CancelButton);
        scene.FastForward = true;
        Assert.False(acceleratedMain.AsSpan().SequenceEqual(Render(0.04)));
        Color[] returned = Render(0.07);
        // The elapsed-time label advances during navigation. Compare the command and character panels above it.
        int upperHalf = target.Width * (target.Height / 2);
        Assert.True(acceleratedMain.AsSpan(0, upperHalf).SequenceEqual(returned.AsSpan(0, upperHalf)));
        Assert.True(returned.AsSpan().SequenceEqual(Render(0.2)));

        void Press(int button)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
        }

        Color[] Render(double seconds)
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.FromSeconds(seconds));
            return GpuTestDevice.Read(target);
        }
    }

    [Theory]
    [InlineData(PartySetting.Title, PartyExit.Title)]
    [InlineData(PartySetting.QuitGame, PartyExit.Quit)]
    public void ExitRequiresExplicitConfirmationAndFiresOnlyOnce(PartySetting setting, PartyExit expected)
    {
        using Ff9Resources resources = Installed("US");
        Ff9Session session = CreateSession(resources);
        session.State.Menu = new PartyMenu { Page = PartyPage.Config, Action = PartyAction.Config, Cursor = (int)setting };
        Press(Ff9Session.ConfirmButton);
        Assert.True(session.State.Menu.Confirming);
        Assert.False(session.State.Menu.AcceptWarning);
        Press(Ff9Session.ConfirmButton);
        Assert.Null(session.Configuration.TakeExit());
        Press(Ff9Session.ConfirmButton);
        Press(0x10);
        Press(Ff9Session.CancelButton);
        Assert.Null(session.Configuration.TakeExit());
        Press(Ff9Session.ConfirmButton);
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.True(session.State.Menu!.Confirming);
        Press(0x10);
        Assert.Null(session.Configuration.TakeExit());
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(expected, session.Configuration.TakeExit());
        Assert.Null(session.Configuration.TakeExit());
        if (expected == PartyExit.Title)
        {
            using Ff9GameStart start = new(resources.RootDirectory, "US", Path.GetRandomFileName());
            start.UpdateTitle(new Memoria.FF8.Runtime.InputFrame { MenuVertical = 1 });
            Assert.True(start.ContinueSelected);
            start.ShowNotice("Test");
            start.ReturnToTitle();
            Assert.False(start.ContinueSelected);
            Assert.Null(start.Notice);
            Ff9Session fresh = Assert.IsType<Ff9Session>(start.UpdateTitle(new Memoria.FF8.Runtime.InputFrame { Confirm = true }));
            Assert.Null(fresh.State.Menu);
        }

        void Press(int button)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
        }
    }

    [Fact]
    public void BoostersRequireConsentPreservePartyChangesAndLearnNewGear()
    {
        using Ff9Resources resources = Installed("US");
        Ff9Session session = CreateSession(resources);
        Press(0x10);
        Press(Ff9Session.ConfirmButton);
        Press(0x10);
        Assert.Equal(PartyBooster.MasterAbilities, session.State.Menu!.Booster);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.CancelButton);
        Assert.False(session.Progress.MasterAbilities);
        Activate();
        Assert.True(session.Progress.MasterAbilities);
        PartyMember hero = session.Progress.Party.Members[0];
        Assert.Contains(hero.AbilityPoints, ap => ap > 0);
        var missing = (from item in Enumerable.Range(0, resources.Party.Items.Length)
                       where (resources.Party.Items[item].Type & 0xf8) != 0
                       from ability in resources.Party.Items[item].Abilities
                       where ability > 0 && hero.Learning(resources.Party, ability) is { Required: > 0, Mastered: false }
                       select (item, ability)).First();
        Press(Ff9Session.CancelButton);
        session.Tick(new FieldInput(Ff9Session.CancelButton));
        Assert.Null(session.State.Menu);
        session.Progress.AddItem(missing.item, 1);
        Press(Ff9Session.MenuButton);
        Assert.True(hero.Learning(resources.Party, missing.ability)!.Value.Mastered);
        Press(0x10);
        Press(Ff9Session.ConfirmButton);
        Press(0x10);
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.True(session.Progress.MasterAbilities);
        Press(Ff9Session.ConfirmButton);
        Assert.False(session.Progress.MasterAbilities);
        Assert.True(session.Progress.Party.Members[0].Learning(resources.Party, missing.ability)!.Value.Mastered);
        Press(0x20);
        Assert.Equal(PartyBooster.MaxLevel, session.State.Menu!.Booster);
        var before = session.Progress.Party.Members.Select(m => (m.Hp, m.Mp, m.EquippedSupport)).ToArray();
        Activate();
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.All(session.Progress.Party.Members, m =>
        {
            Assert.Equal(99, m.Level);
            Assert.Equal(resources.Party.Experience[98], m.Experience);
            Assert.Equal(99, m.MaxCapacity);
            Assert.Equal(before[m.Slot], (m.Hp, m.Mp, m.EquippedSupport));
        });
        Press(0x20);
        Assert.Equal(PartyBooster.MaxGil, session.State.Menu!.Booster);
        int gil = session.Progress.Gil;
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(gil, session.Progress.Gil);
        Activate();
        Assert.Equal(9999999, Ff9Session.Restore(resources, session.Capture()).Progress.Gil);

        void Activate()
        {
            Press(Ff9Session.ConfirmButton);
            Assert.True(session.State.Menu!.Confirming);
            Assert.False(session.State.Menu.AcceptWarning);
            Press(0x10);
            Press(Ff9Session.ConfirmButton);
            Assert.False(session.State.Menu.Confirming);
        }

        void Press(int button)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
        }
    }

    private static Ff9Session CreateSession(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        session.State.UserControl = true;
        session.State.MenuEnabled = true;
        session.Progress.Party.Slots = [1, -1, 0, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu();
        return session;
    }

    private static Ff9Resources Installed(string language)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX menu resources.");
        return new Ff9Resources(path, language);
    }
}
