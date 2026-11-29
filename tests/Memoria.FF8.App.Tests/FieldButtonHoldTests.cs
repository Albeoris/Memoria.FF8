using System.Text.Json.Nodes;
using Memoria.FF8.Events;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class FieldButtonHoldTests
{
    [Fact]
    public void SustainedButtonsBelongOnlyToTheCurrentFieldAndReleaseWithTheModifier()
    {
        KeyboardInput input = new();
        SceneEventState field = new();
        input.Read(new KeyboardState(Keys.RightControl, Keys.X, Keys.A, Keys.Left), default, true, field);
        Assert.Equal(0x8840, input.HeldFieldButtons);
        var sustained = input.Read(new KeyboardState(Keys.RightControl), default, true, field);
        Assert.Equal(0x40, input.HeldFieldButtons);
        Assert.Equal(0, input.HeldControlButtons);
        Assert.False(sustained.Confirm);
        Assert.False(input.PauseRequested);

        input.Read(new KeyboardState(Keys.RightControl, Keys.S), default, true, field);
        Assert.Equal(0xC0, input.HeldFieldButtons);
        input.Read(new KeyboardState(Keys.S), default, true, field);
        Assert.Equal(0x80, input.HeldFieldButtons);
        input.Read(new KeyboardState(Keys.RightControl, Keys.S), default, true, field);
        input.Read(new KeyboardState(Keys.RightControl), default, true, new SceneEventState());
        Assert.Equal(0, input.HeldFieldButtons);
    }

    [Fact]
    public void MenusAndFocusLossReleaseTheChordAndOrdinaryInputStillAcceptsFourKeys()
    {
        KeyboardInput input = new();
        SceneEventState field = new();
        var held = new KeyboardState(Keys.RightControl, Keys.X, Keys.C, Keys.S, Keys.V);
        input.Read(held, default, true, field);
        Assert.Equal(0xF0, input.HeldFieldButtons);
        input.Read(new KeyboardState(Keys.RightControl), default, true);
        input.Read(new KeyboardState(Keys.RightControl), default, true, field);
        Assert.Equal(0, input.HeldFieldButtons);
        input.Read(held, default, true, field);
        input.Read(held, default, false, field);
        input.Read(held, default, true, field);
        Assert.Equal(0, input.HeldFieldButtons);
        input.Read(default, default, true, field);
        input.Read(new KeyboardState(Keys.X, Keys.C, Keys.S, Keys.V), default, true, field);
        Assert.Equal(0xF0, input.HeldFieldButtons);
    }

    [Fact]
    public void OlderProfilesGainTheFreeBindingAndRetainCustomAssignments()
    {
        string path = Path.Combine(Path.GetTempPath(), $"field-controls-{Guid.NewGuid():N}.json");
        try
        {
            var unbound = ControlsProfile.CreateDefault().WithoutBinding(ControlAction.HoldFieldButtons, ControlDevice.Keyboard);
            void SaveOldProfile(ControlsProfile profile)
            {
                profile.Save(path);
                JsonNode document = JsonNode.Parse(File.ReadAllText(path))!;
                document["Version"] = 2;
                File.WriteAllText(path, document.ToJsonString());
            }

            SaveOldProfile(unbound);
            var upgraded = ControlsProfile.Load(path);
            Assert.Equal(Keys.RightControl, Assert.Single(upgraded.GetBindings(ControlAction.HoldFieldButtons, ControlDevice.Keyboard)).Keys.Single());

            SaveOldProfile(unbound.WithBinding(ControlAction.CameraLeft, ControlDevice.Keyboard, new InputChord([Keys.RightControl], [])));
            upgraded = ControlsProfile.Load(path);
            Assert.Empty(upgraded.GetBindings(ControlAction.HoldFieldButtons, ControlDevice.Keyboard));
            Assert.Equal(Keys.RightControl, Assert.Single(upgraded.GetBindings(ControlAction.CameraLeft, ControlDevice.Keyboard)).Keys.Single());

            unbound.Save(path);
            Assert.Empty(ControlsProfile.Load(path).GetBindings(ControlAction.HoldFieldButtons, ControlDevice.Keyboard));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
