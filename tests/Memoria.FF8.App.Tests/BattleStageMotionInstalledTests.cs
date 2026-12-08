using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleStageMotionInstalledTests
{
    [Fact]
    public void SelectedStageMotionReachesTheInstalledStageCallbackAndSurvivesItsContinuation()
    {
        string directory = TestResources.GameDirectory;
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-stage-motion-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "StageMotion");
            string payload = Path.Combine(package, NativeBattleStageMotionResources.DocumentPath);
            Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"stage-motion-fixture","name":"Stage motion","package":"Fixtures","description":{"en":"Original stage pacing fixture."}}""");
            File.WriteAllText(payload, """{"schemaVersion":1,"motion":{"skyRotationShift":4,"textureFrameShift":4,"shakePhaseBit":1,"pulseAngleStep":64,"colorTransitionTicks":10,"colorTransitionShift":11,"windDurationUnit":60,"windCameraAngleStep":4,"vertexSineScale":2,"vertexBias":9216}}""");
            using GameResourceHost host = new(directory, applicationBaseDirectory: temporary.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            Assert.Equal(ModEffectiveStatus.Active, Assert.Single(host.Mods.Catalog.Packages, package => package.Id == "Memoria/stage-motion-fixture").Status);
            using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
            NativeBattleStageMotion motion = Assert.IsType<NativeBattleStageMotion>(assets.ReadNativeBattleGraphicsRules().StageMotion);
            Assert.Equal(0x2400, motion.VertexBias);
            GameSession session = GameWorld.CreateColdProcess(directory);
            session.StartNewGame();
            session.SetCharacterVitals(assets.ReadNewGameCharacterVitals());
            using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host, validateWorldPresentation: false);
            BattleSession battle = world.StartDiagnosticBattle(new(104, 0, 0, 0, 0) { BattleMusic = 5, PrimaryMusicChannel = -1, Fixture = new([], [], true) });
            Assert.Equal(19, battle.ReadDefinition().StageId);
            for (int callback = 0; callback < 600 && !battle.NativeEntryReady; callback++)
            {
                battle.Tick();
            }
            Assert.True(battle.NativeEntryReady);
            BattleSession restored = battle.ForkForContinuation();
            int verified = 0;
            for (int callback = 0; callback < 32 && verified < 4; callback++)
            {
                int before = battle.Presentation!.Stage.Specialized!.Counter19;
                battle.Tick();
                restored.Tick();
                int after = battle.Presentation!.Stage.Specialized!.Counter19;
                Assert.Equal(after, restored.Presentation!.Stage.Specialized!.Counter19);
                if (after != before)
                {
                    Assert.Equal(before + 1, after);
                    short expected = (short)((after & 2) == 0 ? 107 : 108);
                    Assert.Equal(expected, battle.Presentation.Camera.Projection?.OffsetY);
                    Assert.Equal(expected, restored.Presentation.Camera.Projection?.OffsetY);
                    verified++;
                }
            }
            Assert.Equal(4, verified);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }
}
