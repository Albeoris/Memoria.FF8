using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeSealedOffGameplayTests
{
    [Theory]
    [InlineData(false, 4, 8, 247)]
    [InlineData(true, 7, 64, 191)]
    public void OriginalSphinxRewardChoiceReleasesOnlyTheSelectedSealAndRestoresBothAliases(bool strategic, int expectedChoice, int mask, int remaining)
    {
        string game = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(game), "Installed original resources are required.");
        string source = TestResources.FixturePath("App.Tests.NativeSealedOffGameplayTests.1");
        byte[] original = File.ReadAllBytes(source);
        GameSession session = new(GameSession.Load(source));
        using GameWorld world = new(session, game);
        world.EnsureField();
        Assert.Equal(98, world.Events.FieldId);
        Assert.Equal(29, world.Events.Frame);
        Assert.Equal((byte)255, session.InputConfiguration!.CommandRestrictions);
        DialogueState dialogue = Assert.IsType<DialogueState>(world.Events.CurrentDialogue);
        string? program = world.ReadAutoPlayFieldProgramHash(98);
        Assert.Null(AutoPlayTraversalPolicy.CastleSealChoice(AutoPlayTraversalPolicy.SphinxMagicProgram, dialogue, NativeCommandSeal.Resurrection));
        Assert.Null(AutoPlayTraversalPolicy.CastleSealChoice(program, dialogue with { Operation = 203 }, NativeCommandSeal.Resurrection));
        Assert.Null(AutoPlayTraversalPolicy.CastleSealChoice(program, dialogue, NativeCommandSeal.None));
        Assert.Equal(4, AutoPlayTraversalPolicy.CastleSealChoice(program, dialogue, NativeCommandSeal.Draw | NativeCommandSeal.Save));
        int? choice = strategic ? AutoPlayTraversalPolicy.CastleSealChoice(program, dialogue, session.InputConfiguration.CommandSeals) : 4;
        Assert.Equal(expectedChoice, choice);
        bool executed = false;
        world.Events.CommandExecuted += command =>
        {
            if (command.Name == "SEALEDOFF")
            {
                Assert.Equal(strategic ? 323 : 269, command.Operation);
                Assert.Equal(new[] { mask }, command.Arguments);
                executed = true;
            }
        };
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Choose, choice!.Value)).Accepted);
        for (int callback = 0; callback < 60 && !executed; callback++)
        {
            Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
        }
        Assert.True(executed);
        Assert.Null(world.Events.LastFault);
        Assert.Equal(remaining, session.EventMemory.Read(243, 1).RequireExact());
        Assert.Equal(mask, session.EventMemory.Read(334, 1).RequireExact());
        Assert.Equal((byte)remaining, session.InputConfiguration!.CommandRestrictions);
        world.EnsureField();
        GameSession resumedSession = new(session.State with { EventState = world.Events.Capture() });
        using GameWorld resumed = new(resumedSession, game);
        resumed.EnsureField();
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), resumed.Events.Capture()));
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
        Assert.True(resumed.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), resumed.Events.Capture()));
        Assert.Equal((byte)remaining, resumedSession.InputConfiguration!.CommandRestrictions);
        Assert.Equal(original, File.ReadAllBytes(source));
    }
}
