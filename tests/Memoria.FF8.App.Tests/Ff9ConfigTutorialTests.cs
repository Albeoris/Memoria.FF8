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
public sealed class Ff9ConfigTutorialTests
{
    [Fact]
    public void AssignedSpriteOccupiesOneButtonAndKeepsTheNextTab()
    {
        MessagePart[] parts =
        [
            new(MessagePartKind.ButtonSprite, "pad"),
            new(MessagePartKind.Tab, "", 30),
            new(MessagePartKind.Button, "K")
        ];
        Ff9MessageLayout layout = Ff9MessageLayout.Create(parts, null, 150, 2, 20, value => value.Length * 10, _ => throw new InvalidOperationException());
        Assert.Equal(2, layout.Lines.Count);
        DialogueRun sprite = Assert.Single(layout.Lines[0].Line.Runs).Run;
        Assert.True(sprite.IsInlineObject);
        Assert.Equal("pad", sprite.ButtonSprite);
        Assert.Equal(60, layout.Lines[1].Position.X);
        Assert.Equal("K", Assert.Single(layout.Lines[1].Line.Runs).Run.Text);
    }

    [Theory]
    [InlineData("US")]
    [InlineData("UK")]
    [InlineData("FR")]
    [InlineData("GR")]
    [InlineData("IT")]
    [InlineData("ES")]
    [InlineData("JP")]
    public void InstalledTutorialsUseDeviceAssignmentsAndReturnToTheirOwnRow(string language)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX menu resources.");
        using Ff9Resources resources = new(path, language);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.State.UserControl = true;
        session.State.MenuEnabled = true;
        session.Progress.Party.Slots = [1, -1, 0, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu { Page = PartyPage.Config, Action = PartyAction.Config, Cursor = (int)PartySetting.ControlTutorial };
        KeyboardInput keyboard = new();
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(800, 540);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        Color[] config = Render();
        Press(Ff9Session.ConfirmButton);
        AssertTutorial(PartySetting.ControlTutorial, 0);
        Color[] controller = Render();
        Assert.False(config.AsSpan().SequenceEqual(controller));
        Assert.Equal(new MessagePart(MessagePartKind.ButtonSprite, resources.Catalog.JoystickIcons["JoystickButton0"]), FirstBinding(0));
        keyboard.Profile = keyboard.Profile.WithBinding(ControlAction.Confirm, ControlDevice.Controller, new InputChord([], [Buttons.X]), true)
            .WithBinding(ControlAction.Card, ControlDevice.Controller, new InputChord([], [Buttons.A]));
        Assert.Equal(new MessagePart(MessagePartKind.ButtonSprite, resources.Catalog.JoystickIcons["JoystickButton2"]), FirstBinding(0));
        Assert.False(controller.AsSpan().SequenceEqual(Render()));
        Press(Ff9Session.CancelButton);
        Press(0x40);
        AssertTutorial(PartySetting.ControlTutorial, 0);
        Press(Ff9Session.ConfirmButton);
        Restore();
        AssertTutorial(PartySetting.ControlTutorial, 1);
        Color[] keys = Render();
        Assert.False(keys.AsSpan().SequenceEqual(controller));
        keyboard.Profile = keyboard.Profile.WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new InputChord([Keys.Q], []), true);
        Assert.Equal(new MessagePart(MessagePartKind.Button, "Q"), FirstBinding(1));
        Assert.False(keys.AsSpan().SequenceEqual(Render()));
        Press(Ff9Session.ConfirmButton);
        AssertTutorial(PartySetting.ControlTutorial, 2);
        Assert.False(keys.AsSpan().SequenceEqual(Render()));
        Press(Ff9Session.ConfirmButton);
        AssertConfig(PartySetting.ControlTutorial);
        Press(0x40);
        AssertConfig(PartySetting.CombatTutorial);
        Color[] beforeCombat = Render();
        Press(Ff9Session.ConfirmButton);
        Color[] opening = Render(0.08);
        Color[] combat = Render(0.08);
        Assert.False(opening.AsSpan().SequenceEqual(combat));
        Assert.False(beforeCombat.AsSpan().SequenceEqual(combat));
        Restore();
        AssertTutorial(PartySetting.CombatTutorial, 0);
        Assert.True(combat.AsSpan().SequenceEqual(Render(0.01)));
        Press(Ff9Session.CancelButton);
        AssertTutorial(PartySetting.CombatTutorial, 0);
        Press(Ff9Session.ConfirmButton);
        AssertConfig(PartySetting.CombatTutorial);
        Assert.True(opening.AsSpan().SequenceEqual(Render(0.08)));
        Assert.True(beforeCombat.AsSpan().SequenceEqual(Render(0.08)));

        MessagePart FirstBinding(int page)
        {
            string source = resources.InterfaceText[$"PCBasicControlTutorial{page}"];
            return session.Progress.MessageParts(resources, null, source, session.State.MessageValues, assignedButton: (code, joystick) => Ff9Scene.TutorialButton(resources, keyboard, code, joystick)).First(part => part.Kind is MessagePartKind.ButtonSprite or MessagePartKind.Button);
        }

        void AssertTutorial(PartySetting setting, int page)
        {
            Assert.True(session.State.Menu!.TutorialOpen);
            Assert.Equal(setting, session.State.Menu.Setting);
            Assert.Equal(page, session.State.Menu.TutorialPage);
        }

        void AssertConfig(PartySetting setting)
        {
            Assert.Equal(PartyPage.Config, session.State.Menu!.Page);
            Assert.False(session.State.Menu.TutorialOpen);
            Assert.Equal(0, session.State.Menu.TutorialPage);
            Assert.Equal(setting, session.State.Menu.Setting);
        }

        void Restore()
        {
            if (language == "US")
            {
                session = Ff9Session.Restore(resources, session.Capture());
            }
        }

        void Press(int buttons)
        {
            session.Tick(new FieldInput(buttons));
            session.Tick();
        }

        Color[] Render(double seconds = 0.3)
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.FromSeconds(seconds));
            return GpuTestDevice.Read(target);
        }
    }
}
