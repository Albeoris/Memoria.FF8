using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class CastleOrganInputTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Four_notes_open_the_passage_and_survive_leaving_the_organ(bool useHoldBinding)
    {
        string directory = TestResources.GameDirectory;
        string source = TestResources.FixturePath("castle-organ-input-source");
        GameState initial = PlayerStateLoader.Load(source, directory);
        GameSession baseline = new(initial);
        using (GameWorld waterway = new(baseline, directory))
        {
            AssertWaterwayGate(baseline, waterway, open: false);
        }
        GameSession session = new(initial);
        using GameWorld world = new(session, directory);
        Assert.True(world.EnsureField());
        EventEngine events = world.Events;
        Assert.Equal(594, events.FieldId);
        Assert.True(events.IsUserControlEnabled);
        Assert.Equal(0, events.EventMemory.Read(377, 1).RequireExact());

        ControlsProfile profile = ControlsProfile.CreateDefault()
            .WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new([Keys.NumPad4], []))
            .WithBinding(ControlAction.Card, ControlDevice.Keyboard, new([Keys.NumPad6], []))
            .WithBinding(ControlAction.Cancel, ControlDevice.Keyboard, new([Keys.NumPad5], []))
            .WithBinding(ControlAction.Menu, ControlDevice.Keyboard, new([Keys.NumPad8], []))
            .WithBinding(ControlAction.Pause, ControlDevice.Keyboard, new([Keys.Pause], []));
        KeyboardInput keyboard = new() { Profile = profile };
        FieldDialogueInput dialogueInput = new();
        int selectedChoice = 0;

        InputFrame Sample(params Keys[] keys)
        {
            InputFrame frame = keyboard.Read(new KeyboardState(keys), default, true, events.IsScriptedInterface ? events.Scene : null);
            bool automaticDialogue = (frame.Confirm || frame.CardChallenge) && events.HasConfirmableAutomaticDialogue;
            var routed = dialogueInput.Route(events.CurrentDialogue, automaticDialogue, frame, keyboard.HeldFieldButtons, _ => throw new InvalidOperationException("The organ instructions consumed an action button."), ref selectedChoice, "");
            Assert.Null(routed.Action);
            Assert.Equal(keyboard.HeldFieldButtons, routed.HeldButtons);
            Assert.True(world.Apply(new(PlayerActionKind.FieldButtons, routed.HeldButtons)).Accepted);
            return frame;
        }

        void Step()
        {
            events.Step();
            Assert.Null(events.LastFault);
        }

        Assert.True(Sample(Keys.NumPad4).Confirm);
        Assert.True(world.Apply(new(PlayerActionKind.Confirm)).Accepted);
        for (int tick = 0; tick < 30 && events.IsUserControlEnabled; tick++)
        {
            Step();
        }
        Assert.False(events.IsUserControlEnabled);
        Sample();
        for (int tick = 0; tick < 180 && events.EventMemory.Read(1025, 1).RequireExact() == 0; tick++)
        {
            Step();
        }
        Assert.Equal(1, events.EventMemory.Read(1025, 1).RequireExact());
        Assert.Contains(events.Dialogues, dialogue => dialogue.Channel == 4 && dialogue.MessageId == 3 && !dialogue.CanConfirm);
        Assert.True(events.IsScriptedInterface);
        Assert.True(world.CanPresentCurrentField);
        Assert.False(world.HasPendingBattle);
        Assert.False(events.CanOpenFieldMenu);
        Assert.NotEqual(15, events.EventMemory.Read(377, 1).RequireExact());

        Keys[] notes = [Keys.NumPad4, Keys.NumPad6, Keys.NumPad5, Keys.NumPad8];
        if (useHoldBinding)
        {
            foreach (Keys note in notes)
            {
                Sample(Keys.RightControl, note);
                Step();
                Sample(Keys.RightControl);
                Step();
            }
        }
        else
        {
            Sample(notes);
        }
        Assert.Equal((ushort)0xF0, keyboard.HeldFieldButtons);
        for (int tick = 0; tick < 60 && events.EventMemory.Read(377, 1).RequireExact() != 15; tick++)
        {
            Step();
        }
        Assert.Equal(15, events.EventMemory.Read(377, 1).RequireExact());

        Sample();
        Assert.Equal((ushort)0, keyboard.HeldFieldButtons);
        for (int tick = 0; tick < 12; tick++)
        {
            Step();
        }
        Assert.Equal(15, events.EventMemory.Read(377, 1).RequireExact());
        Sample(Keys.Pause);
        Assert.Equal((ushort)0x800, keyboard.HeldFieldButtons);
        Assert.True(keyboard.PauseRequested && events.TryPressScriptedStart());
        Sample();
        Assert.Equal((ushort)0, keyboard.HeldFieldButtons);
        for (int tick = 0; tick < 180 && !events.IsUserControlEnabled; tick++)
        {
            Step();
        }
        Assert.True(events.IsUserControlEnabled);
        Assert.False(events.IsScriptedInterface);
        Assert.DoesNotContain(events.Dialogues, dialogue => dialogue.Channel == 4);
        Assert.Equal(0, events.EventMemory.Read(1025, 1).RequireExact());
        Assert.Equal(15, session.EventMemory.Read(377, 1).RequireExact());
        AssertWaterwayGate(session, world, open: true);
    }

    private static void AssertWaterwayGate(GameSession session, GameWorld world, bool open)
    {
        // Use the courtyard gateway's destination to run the waterway's original field scripts.
        session.RequestField(new FieldTransition(589, 2403, -273, 77, 64));
        Assert.True(world.EnsureField());
        EventEngine events = world.Events;
        Assert.Equal(589, events.FieldId);
        // Triangle 138 is the last IDLOCK and can execute in the next callback.
        for (int tick = 0; tick < 60 && (!events.Decisions.Any(branch => branch.ObjectId == 8 && branch.ScriptId == 33) || !open && !events.Scene.LockedTriangles.Contains(138)); tick++)
        {
            events.Step();
            Assert.Null(events.LastFault);
        }
        Assert.Contains(events.Decisions, branch => branch.ObjectId == 8 && branch.ScriptId == 33);
        int[] gateTriangles = [119, 125, 126, 127, 128, 129, 130, 131, 132, 133, 134, 135, 137, 138, 139, 140];
        Assert.All(gateTriangles, triangle => Assert.Equal(!open, events.Scene.LockedTriangles.Contains(triangle)));
    }
}
