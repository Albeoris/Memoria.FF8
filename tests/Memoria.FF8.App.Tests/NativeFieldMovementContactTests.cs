using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeFieldMovementContactTests
{
    [Theory]
    [InlineData(50)]
    [InlineData(75)]
    [InlineData(100)]
    [InlineData(150)]
    [InlineData(200)]
    [InlineData(300)]
    public void HeldDirectionReachesOriginalPushDialogueAndScriptedBattle(int percent)
    {
        string directory = TestResources.GameDirectory;
        string source = TestResources.FixturePath("App.Tests.NativeFieldMovementContactTests.1");
        byte[] sourceHash = SHA256.HashData(File.ReadAllBytes(source));
        using GameAssets assets = new(directory);
        GameSession session = new(PlayerStateLoader.Load(source, directory, sharedAssets: assets));
        using GameWorld world = new(session, directory, sharedAssets: assets, validateWorldPresentation: false);
        world.EnsureField();
        world.ConfigureMovementSpeeds(percent, 100);
        Assert.Equal((570, 60L), (world.Events.FieldId, world.Events.Frame));

        PlayerAction move = new(PlayerActionKind.Move, Vertical: -1);
        for (int tick = 0; tick < 100 && !world.Events.Actors[6].NativePushContactPending; tick++)
        {
            PlayerActionResult result = world.Apply(move);
            Assert.True(result.Accepted);
            Assert.Equal(PlayerTriggerKind.Playable, result.Trigger.Kind);
        }

        Assert.True(world.Events.Actors[6].NativePushContactPending);
        Assert.Equal(new FieldFixedPosition(-619514, 8796572, 4521984), world.Events.Scene.NativePlayerPosition);
        Assert.False(world.HasPendingBattle);
        Assert.Equal(0, world.Events.Variables.GetValueOrDefault(372) & 1);

        if (percent == 150)
        {
            string save = TestResources.ArtifactFile("pending-field-contact.ff8save");
            session.SetEventState(world.Events.Capture());
            session.Save(save, compact: true);
            string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_CONTACT_SAVE_OUTPUT");
            if (output is not null)
            {
                File.Copy(save, output, overwrite: false);
            }
            using GameWorld restored = new(new GameSession(GameSession.Load(save)), directory, sharedAssets: assets, validateWorldPresentation: false);
            restored.EnsureField();
            restored.ConfigureMovementSpeeds(percent, 100);
            Assert.Equal(world.Apply(move), restored.Apply(move));
            Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        }
        else
        {
            world.Apply(move);
        }

        DialogueState dialogue = Assert.IsType<DialogueState>(world.Events.CurrentDialogue);
        Assert.Equal((6, 27, 119, 3), (dialogue.ObjectId, dialogue.ScriptId, dialogue.Operation, dialogue.MessageId));
        Assert.False(world.Events.IsUserControlEnabled);
        Assert.False(world.Events.Actors[6].NativePushContactPending);
        Assert.True(world.Apply(new(PlayerActionKind.Confirm) { DialogueTextPresented = true }).Accepted);
        for (int tick = 0; tick < 24 && !world.HasPendingBattle; tick++)
        {
            Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
        }

        NativeBattleCompletion battle = Assert.IsType<NativeBattleCompletion>(world.Events.PendingHostedBattle);
        Assert.Equal((570, 6, 27, 124, (ushort)363, (ushort)0), (battle.FieldId, battle.ObjectId, battle.ScriptId, battle.Operation, battle.Encounter, battle.Flags));
        Assert.Equal(NativeBattleBackend.Interactive, battle.Backend);
        if (percent == 150)
        {
            world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: session.State.GameplayPreferences.AtbMode, NativeSeed: 0));
            Assert.NotNull(world.Battle);
            Assert.Equal(363, session.State.PendingBattleEncounter!.Formation);
        }
        Assert.Null(world.Events.LastFault);
        Assert.Equal(sourceHash, SHA256.HashData(File.ReadAllBytes(source)));
        Console.WriteLine($"Field 570 at {percent}%: original push/dialogue followed by encounter {battle.Encounter} at frame {world.Events.Frame}.");
    }

    [Fact]
    public void OriginalSideRouteCanStillReachTheGatewayWithoutTouchingTheActor()
    {
        string directory = TestResources.GameDirectory;
        string source = TestResources.FixturePath("App.Tests.NativeFieldMovementContactTests.1");
        using GameAssets assets = new(directory);
        GameSession session = new(PlayerStateLoader.Load(source, directory, sharedAssets: assets));
        using GameWorld world = new(session, directory, sharedAssets: assets, validateWorldPresentation: false);
        world.EnsureField();
        world.ConfigureMovementSpeeds(150, 100);
        for (int tick = 0; tick < 100 && world.Events.NextTrigger.Kind == PlayerTriggerKind.Playable; tick++)
        {
            ActorState player = world.Events.PlayerActor!;
            float dx = player.Y < 1840 && MathF.Abs(80 - player.X) > 6 ? Math.Clamp(80 - player.X, -100, 100) : 0;
            PlayerAction move = HeadlessPlayer.FieldGuideAction(dx, 100, world.Events.InputAxisDirection + world.Events.PlayerInputDirectionOffset);
            Assert.True(world.Apply(move).Accepted);
            Assert.False(world.Events.Actors[6].NativePushContactPending);
        }

        Assert.Equal(PlayerTriggerKind.FieldTransition, world.Events.NextTrigger.Kind);
        Assert.Equal(577, session.State.FieldId);
        Assert.False(world.HasPendingBattle);
        Assert.Equal(0, world.Events.Variables.GetValueOrDefault(372) & 1);
    }
}
