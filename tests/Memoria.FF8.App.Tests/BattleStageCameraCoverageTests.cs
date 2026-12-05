using System.Buffers.Binary;
using System.Collections.Immutable;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleStageCameraCoverageTests
{
    [Theory]
    [InlineData(320, 240, false)]
    [InlineData(320, 180, false)]
    [InlineData(420, 180, false)]
    [InlineData(320, 180, true)]
    [InlineData(420, 180, true)]
    public void Balamb_grassland_preserves_stage_coverage_during_camera_motion(int width, int height, bool demaster)
    {
        const int formation = 512;
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(!demaster || Directory.Exists(Path.Combine(directory, "DEMASTER_EXP")), "Installed Demaster assets are required.");
        string settings = Directory.CreateTempSubdirectory("memoria-stage-coverage-").FullName;
        try
        {
            string mods = Directory.CreateDirectory(Path.Combine(settings, "mods")).FullName;
            File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), demaster ? "enabled = 1\n" : "enabled = 0\n");
            using GameResourceHost host = new(directory, applicationBaseDirectory: settings, watch: false, modLocations: new(mods, [mods], mods, mods));
            if (demaster)
            {
                var installed = Assert.Single(host.Mods.InstalledPackages, package => package.Id == ModRuntime.InstalledDemasterPackageId);
                Assert.Equal(ModEffectiveStatus.Active, installed.Status);
            }
            using GameAssets game = new(directory, resources: host.Resources);
            GameSession session = GameWorld.CreateColdProcess(directory);
            session.StartNewGame();
            NativeCharacterVitals party = game.ReadNewGameCharacterVitals().AcquireGuardianForce(0) with { CombatParty = [0, 3, 255] };
            session.SetCharacterVitals(party.RebuildParty().Rest());
            using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: game, modelOverrides: host);
            PixelBounds bounds = ViewportLayout.Fit(320, 240, width, height);
            using IDisposable scope = BattleSceneVisibleArea.Begin(BattleSceneVisibleArea.FromViewport(width, height, bounds.X, bounds.Y, bounds.Width, bounds.Height));
            BattleSession battle = world.StartDiagnosticBattle(new(formation, 0, 0, 0, 0) { BattleMusic = 5, PrimaryMusicChannel = -1 });
            BattleDefinition definition = battle.ReadDefinition();
            Assert.Equal(new[] { "Squall", "Quistis" }, definition.Combatants.Where(actor => actor.IsPlayer && actor.InitialActive).Select(actor => actor.Name));
            Assert.Contains(definition.Combatants, actor => !actor.IsPlayer && actor.InitialActive && actor.Name == "Bite Bug");
            BattleScenePresentation scene = new(world.BattleResources, definition) { SmoothCompatibleMotion = true };
            BattleScenePresentation endpoint = new(world.BattleResources, definition);
            string player = definition.Combatants.First(actor => actor.IsPlayer).Id;
            battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: player);
            int sampledIntervals = 0;
            int maximumExcess = 0;
            int previousBlack = 0;
            byte[]? previousPixels = null;
            int largestRun = 0;
            for (int step = 0; step < 100; step++)
            {
                battle.Tick();
                if (battle.PreparedPresentation is not { StageResourceId: not null, Callback: >= 45 and <= 72 } native)
                {
                    continue;
                }
                if (demaster && native.Callback == 45)
                {
                    Assert.True(scene.NativeModelReplacements(native).Any(page => page.SourceOwner?.StartsWith("battle/a0stg", StringComparison.Ordinal) == true), "The installed stage replacement pages must be active.");
                }
                byte[] endpointPixels = endpoint.Render(battle, width, height);
                (int black, int run) = Coverage(endpointPixels, width);
                byte[] earlier = scene.Render(battle, width, height, null, 0);
                if (previousPixels is not null)
                {
                    Assert.Equal(previousPixels, earlier);
                    foreach (float phase in new[] { 0.25f, 0.5f, 0.75f })
                    {
                        byte[] sample = scene.Render(battle, width, height, null, phase);
                        Assert.Equal(native.Callback, scene.PresentedNextNativeCallback);
                        Assert.Equal(phase, scene.PresentedInterpolationAlpha);
                        (int sampled, int sampledRun) = Coverage(sample, width);
                        maximumExcess = Math.Max(maximumExcess, sampled - Math.Max(previousBlack, black));
                        largestRun = Math.Max(largestRun, sampledRun - run);
                        Assert.True(sampled <= Math.Max(previousBlack, black) + 32, $"Stage clear-pixel count {sampled} at {native.Callback - 1}–{native.Callback} phase {phase}, endpoints {previousBlack} and {black}.");
                    }
                    Assert.Equal(endpointPixels, scene.Render(battle, width, height, null, 1));
                    sampledIntervals++;
                }
                previousPixels = endpointPixels.ToArray();
                previousBlack = black;
            }
            Assert.Equal(27, sampledIntervals);
            TestContext.Current.TestOutputHelper!.WriteLine($"{width}x{height}, Demaster {demaster}, largest sampled black-pixel excess {maximumExcess}, longest horizontal-run excess {largestRun}.");
        }
        finally
        {
            Directory.Delete(settings, recursive: true);
        }
    }

    [Fact]
    public void Panning_and_rolling_draws_a_stage_face_outside_both_endpoints_and_holds_on_stage_changes()
    {
        byte[] polygon = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(polygon, 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(polygon.AsSpan(10), 64);
        NativeBattleRawMesh mesh = new([new(new(-64, -64, 512), 0), new(new(64, -64, 512), 0), new(new(-64, 64, 512), 0)], [new(false, polygon.ToImmutableArray())]);
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess().Upload45BD30(0, 0, 1, 1, [1, 0]).Upload45BD30(0, 1, 2, 1, [0, 0, 31, 0]);
        NativeBattlePreparedPresentation earlier = Frame(1, -512, -256);
        NativeBattlePreparedPresentation later = Frame(2, 512, 256);
        BattleRenderer renderer = new(320, 216);
        Assert.True(renderer.CanSampleNativePilotInterval(earlier, later));
        byte[] before = renderer.RenderNativePilotPrimitiveFrame(earlier, later, 0).ToArray();
        byte[] after = renderer.RenderNativePilotPrimitiveFrame(earlier, later, 1).ToArray();
        Assert.Equal(before, after);
        Assert.Equal(320 * 216, Coverage(before, 320).Black);
        byte[] midpoint = renderer.RenderNativePilotPrimitiveFrame(earlier, later, 0.5f);
        const int sample = (98 * 320 + 150) * 4;
        Assert.True(midpoint[sample] > 200 && midpoint[sample + 1] == 0 && midpoint[sample + 2] == 0);

        PixelImage authored = new(512, 512);
        Array.Fill(authored.Pixels, new Rgba32(12, 72, 196, 255));
        NativeBattleTextureReplacement page = new(0, 64, 0, 0, 192, 256, authored, 48, [], [])
        {
            SourceOwner = "battle/a0stg001.x",
            ImageCanvasWidth = 256,
            ImageCanvasHeight = 256
        };
        BattleTextureTrace trace = new();
        BattleRenderer modded = new(320, 216) { TextureTrace = trace };
        byte[] replacementPixels = modded.RenderNativePilotPrimitiveFrame(earlier, later, 0.5f, replacements: [page]);
        Assert.Equal(new byte[] { 12, 72, 196 }, replacementPixels.AsSpan(sample, 3).ToArray());
        Assert.Equal(0, trace.ModelReplacementCalls);

        foreach (NativeBattlePreparedPresentation replacement in new[] { later with { StageResourceId = 2 }, later with { PilotStageGroups = [] } })
        {
            Assert.False(renderer.CanSampleNativePilotInterval(earlier, replacement));
            Assert.Equal(before, renderer.RenderNativePilotPrimitiveFrame(earlier, replacement, 0.5f));
        }

        NativeBattleSceneCapture copy = new(BattleSceneVisibleArea.Native, NativeBattleSceneCaptureKind.Copy) { X = 704, Y = 256, ReplaySourceId = 1 };
        NativeBattleEffectTextureState disjoint = textures with { SceneCopies = [new(copy, 704, 256, 1, 1, 0, 0)] };
        byte[] withUnrelatedCopy = renderer.RenderNativePilotPrimitiveFrame(earlier with { Textures = disjoint }, later with { Textures = disjoint }, 0.5f);
        Assert.True(withUnrelatedCopy[sample] > 200 && withUnrelatedCopy[sample + 1] == 0 && withUnrelatedCopy[sample + 2] == 0);
        NativeBattleEffectTextureState overlapping = textures with { SceneCopies = [new(copy with { X = 0, Y = 0 }, 0, 0, 1, 1, 0, 0)] };
        Assert.Equal(before, renderer.RenderNativePilotPrimitiveFrame(earlier with { Textures = overlapping }, later with { Textures = overlapping }, 0.5f));

        NativeBattlePreparedPresentation clipped = Frame(3, 0, 0, 400);
        NativeBattlePreparedPresentation unclipped = Frame(4, 0, 0, 320);
        Assert.Equal(before, renderer.RenderNativePilotPrimitiveFrame(clipped, unclipped, 0.125f));
        byte[] entersNearPlane = renderer.RenderNativePilotPrimitiveFrame(clipped, unclipped, 0.5f);
        Assert.True(entersNearPlane[sample] > 200 && entersNearPlane[sample + 1] == 0 && entersNearPlane[sample + 2] == 0);
        Assert.True(renderer.RenderNativePilotPrimitiveFrame(clipped, unclipped, 1)[sample] > 200);

        NativeBattlePreparedPresentation Frame(long callback, short x, short roll, short z = 0)
        {
            NativeBattleCameraPose camera = new(new(x, 0, z), new(x, 0, (short)(z + 512)), 256, roll);
            NativeBattleActionMatrix view = NativeBattlePoseMatrices.CameraView(camera);
            NativeBattleCameraProjection projection = new(view, 256, 160, 108);
            NativeBattlePilotModelPose pose = NativeBattlePilotModelPose.Capture([mesh], [view], projection, new(0, NativeBattlePilotStageGroup.StageRenderer, 0, 0, 0), 257, true, true);
            NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null);
            NativeBattlePrimitiveDrawMode mode = new(0) { TextureWindowBits = 0 };
            NativeBattleLogicalCommand setWindow = new(new("draw", 0, 0), 1, 0xE2, [0xE2000000], 1, [], null) { OrderingBucket = 4380 };
            List<NativeBattleLogicalResolvedCommand> executed = [new(setWindow, mode, 1)];
            foreach (NativeBattleGeometryPrimitive packet in NativeBattleRawGeometryPackets.Emit5099D0([mesh], [view], projection, 0x808080, uint.MaxValue, null, 4122, 14, null, pilotIdentity: new(0, NativeBattlePilotStageGroup.StageRenderer, 0, 0, 0)))
            {
                cache = cache.Preprocess462F90(0, 64).Prepare464BD0().Cache;
                NativeBattleLogicalCommand stage = new(new("test-stage", 0, 0), 1, (byte)(packet.Words[1] >> 24), packet.Words[1..], 0, packet.VertexPayload4, null)
                {
                    OrderingBucket = packet.Bucket,
                    TextureSourceOwner = "battle/a0stg001.x",
                    PilotGeometry = packet.PilotGeometry
                };
                executed.Add(new(stage, mode with { TextureSelection = cache.Resolve465CE0(0, 64, 0).Selection }, 1));
            }
            NativeBattlePreparedPrimitiveFrame commands = new(NativeBattleResolvedCommandList.From(executed), [])
            {
                LastDescriptorPerspective = false,
                LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
                LastColorState = NativeBattlePrimitiveColorState.FromColdProcess()
            };
            return new(callback, callback, callback, false, commands, textures, cache, null, camera, [], 1, 1, [], null)
            {
                SceneMotion = true,
                PilotCamera = camera,
                PilotProjection = projection,
                PilotStageGroups = [new(0, pose, 0x808080, null, 4122, 14, null)]
            };
        }
    }

    private static (int Black, int Run) Coverage(byte[] rgba, int width)
    {
        int black = 0;
        int longestRun = 0;
        int rowWidth = width * 4;
        for (int row = 0; row < rgba.Length; row += rowWidth)
        {
            int run = 0;
            for (int index = row; index < row + rowWidth; index += 4)
            {
                if ((rgba[index] | rgba[index + 1] | rgba[index + 2]) != 0)
                {
                    run = 0;
                    continue;
                }
                black++;
                run++;
                longestRun = Math.Max(longestRun, run);
            }
        }
        return (black, longestRun);
    }
}
