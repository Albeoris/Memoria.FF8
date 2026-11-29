using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayJuliaInvitationTests
{
    [Fact]
    public void RestoredHotelVisitWalksBackToTheBarAndAcceptsJuliasInvitation()
    {
        string? manifest = Environment.GetEnvironmentVariable("MEMORIA_FF8_JULIA_INVITATION_RUN");
        Assert.SkipUnless(File.Exists(manifest), "Configure the original hotel run bundle.");
        string directory = TestResources.GameDirectory;
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-julia-invitation-");
        GameSession session = GameSession.CreateColdProcess();
        GameWorld? world = null;
        try
        {
            using GameResourceHost resources = new(directory, output.FullName, watch: false, modsDirectory: output.FullName);
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            void Restore(GameState state)
            {
                world?.Dispose();
                world = null;
                session.Restore(state);
            }
            GameWorld ReadWorld()
            {
                return world ??= new GameWorld(session, directory, resources: resources.Resources, sharedAssets: assets, validateWorldPresentation: false);
            }

            AutoPlayController controller = new(session, ReadWorld, Restore, Path.Combine(output.FullName, "run"));
            controller.ResumeFrom(manifest!);
            ReadWorld().EnsureField();
            Assert.True(controller.State.ForwardOnlyDialogue);
            Assert.Equal(736, session.State.FieldId);
            Assert.Equal(4063, world!.Events.Frame);
            Assert.Equal(223, session.State.WorldEntryMemory!.StoryWord);
            string[] results = session.State.AppliedBattleResultIds;
            Assert.Equal(77, results.Length);
            Assert.Equal(0u, session.State.Economy!.PastGil);
            bool entered = false;
            for (int step = 0; step < 500; step++)
            {
                controller.Advance(1);
                Assert.True(controller.Error is null, controller.Error);
                entered |= session.State.FieldId == 717;
                if (entered && session.State.WorldEntryMemory!.StoryWord == 224)
                {
                    break;
                }
            }
            Assert.True(entered);
            Assert.Equal(224, session.State.WorldEntryMemory!.StoryWord);
            Assert.Contains(controller.State.DialogueSelections, choice => choice.Key.StartsWith("717:223:6:", StringComparison.Ordinal) && choice.Value == 1);
            Assert.Equal(0u, session.State.Economy!.PastGil);
            Assert.Equal(results, session.State.AppliedBattleResultIds);
        }
        finally
        {
            world?.Dispose();
            output.Delete(recursive: true);
        }
    }
}
