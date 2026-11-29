using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayDrawPointTests
{
    [Fact]
    public void RestoredFieldDrawPointStocksThroughAnEligibleNativeBody()
    {
        string? manifest = Environment.GetEnvironmentVariable("MEMORIA_FF8_DRAW_POINT_RUN");
        Assert.SkipUnless(File.Exists(manifest), "Configure the original field Draw Point run bundle.");
        string directory = TestResources.GameDirectory;
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-field-draw-point-");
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
            Assert.True(controller.State.StrategicCombat);
            ReadWorld().EnsureField();
            Assert.Equal(330, session.State.FieldId);
            Assert.Equal(6, world!.Events.Frame);
            Assert.Null(world.Events.FindDrawPointChoiceWithNativeBody());
            var resultIds = session.State.AppliedBattleResultIds.ToArray();
            NativeCharacterVitals before = session.State.CharacterVitals!;
            List<(int MagicId, int Acquired, int Stock)> acquisitions = [];
            world.Events.DrawPointMagicAcquired += acquisitions.Add;
            NativeDrawPointInteraction? request = null;
            bool nativeParticleEffect = false;
            for (int step = 0; step < 2000 && (request is null || world.Events.Scene.DrawPointInteraction is not null); step++)
            {
                controller.Advance(1);
                Assert.Null(controller.Error);
                Assert.Equal(330, session.State.FieldId);
                request ??= world.Events.Scene.DrawPointInteraction;
                nativeParticleEffect |= world.Events.Scene.NativeDrawPointParticles?.AcquisitionActive == true;
            }

            Assert.NotNull(request);
            Assert.Equal((11, 83, 1082, 10, 9, 234, 7), (request.ObjectId, request.ScriptId, request.Operation, request.RawArgument, (int)request.PointIndex, (int)request.PointByte, (int)request.EligibleCombatSlots));
            Assert.Equal(9, request.Quantity);
            Assert.True(nativeParticleEffect);
            Assert.Null(world.Events.Scene.DrawPointInteraction);
            Assert.Null(world.Events.LastFault);
            Assert.Equal(resultIds, session.State.AppliedBattleResultIds);
            Assert.Equal(2, session.State.EventRandom!.DrawPoints!.GetDepletion(request.PointIndex));
            NativeCharacterVitals after = session.State.CharacterVitals!;
            Assert.Equal(before.CombatParty, after.CombatParty);
            Assert.Equal(before.GetMagicCount(6, 42), after.GetMagicCount(6, 42));
            Assert.Equal(before.GetMagicCount(0, 42) + 9, after.GetMagicCount(0, 42));
            Assert.Equal((42, 9, after.GetMagicCount(0, 42)), Assert.Single(acquisitions));
        }
        finally
        {
            world?.Dispose();
            output.Delete(recursive: true);
        }
    }
}
