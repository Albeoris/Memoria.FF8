using System.Numerics;
using System.Text.Json;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleWorldVisualBindingTests(ITestOutputHelper output)
{
    [Fact]
    public void Battle_authored_action_and_weapon_socket_sample_the_native_action_phase()
    {
        EditableAnimation clip = new("reach", [new(0, "translation", [0, 3], [Vector4.Zero, new(6, 0, 0, 0)])]);
        EditableModel visual = Triangle("battle") with { Animations = [clip] };
        ModelVisualMapping mapping = new([], [new(0, ModelAssetExchange.VisualClipKey(visual, 0)!)], true) { Sockets = [new("weapon", ModelAssetExchange.VisualNodeKey(visual, 0)!) { OffsetX = 1 }] };
        byte[] skeleton = new byte[64];
        skeleton[0] = 1;
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(skeleton.AsSpan(2), 4096);
        BattlePose rest = new(Vector3.Zero, [Vector3.Zero], [Vector3.One]);
        BattleModel native = new("body", [new(-1, 0)], [], [], [new([rest, rest, rest, rest, rest])], 24) { NativePoseSource = new([.. skeleton], []) };
        BattleModel battle = ModelVisualTargets.Battle(native, Target(visual, "battle/c0m001.dat", mapping), "embedded");
        Vector3 first = battle.Pose(0, 0, false)[0][0];
        Vector3 mid = battle.Pose(0, 2, false)[0][0];
        Vector3 final = battle.Pose(0, 4, false)[0][0];
        Assert.InRange(mid.X - first.X, 2.99f, 3.01f);
        Assert.InRange(final.X - first.X, 5.99f, 6.01f);
        BattleVisualPose pose = BattleVisualSurfaces.Actor(battle)!;
        BattleVisualSample a = pose([NativeBattleForeignModelGeometry.Identity], 0, 0, 5);
        BattleVisualSample b = pose([NativeBattleForeignModelGeometry.Identity], 0, 2, 5);
        BattleVisualSample c = pose([NativeBattleForeignModelGeometry.Identity], -1, 2, 5);
        float units = 2048f / 24;
        Assert.InRange(a.WeaponSocket!.Value.Translation.X, -units - 0.01f, -units + 0.01f);
        Assert.InRange(b.WeaponSocket!.Value.Translation.X, -4 * units - 0.01f, -4 * units + 0.01f);
        Assert.Equal(a.WeaponSocket, c.WeaponSocket);
        Assert.InRange(Assert.Single(b.Triangles).A.X - Assert.Single(a.Triangles).A.X, -3 * units - 0.01f, -3 * units + 0.01f);
    }

    [Fact]
    public void World_avatar_samples_its_own_native_root_and_static_shape_keeps_its_authored_material()
    {
        FieldModel source = new("avatar", [new(-1, 1)], [], [], [], [new([new(Vector3.Zero, [Vector3.Zero]), new(new(16, 0, 0), [new(0, 0, MathF.PI / 2)])])]);
        EditableModel visual = Triangle("world");
        visual = Target(visual, "world/1", new([new(0, ModelAssetExchange.VisualNodeKey(visual, 0)!)], []));
        FieldModel avatar = ModelVisualTargets.World(source, visual);
        Vector3[] start = WorldModelPose.Pose(avatar, 0, 0, MathF.PI);
        Vector3[] end = WorldModelPose.Pose(avatar, 0, 1, MathF.PI);
        Assert.Equal(3, start.Length);
        Assert.Same(source.Animations, avatar.Animations);
        Assert.True(Vector3.Distance(start[0], end[0]) > 10);
        Assert.True(Vector3.Distance(end[1] - end[0], start[1] - start[0]) > 0.1f);
        WorldStaticModel original = new(7, 9, 0x20, [], [], []);
        WorldStaticModel world = ModelVisualTargets.World(original, Target(visual, "world/static/7", new([], [], true) { Scale = 2, OffsetX = 12 }));
        Assert.Equal(original.ShapeId, world.ShapeId);
        Assert.True(world.UsesVisualMaterials);
        Assert.Equal(3, world.NativeVertices.Count);
        Assert.InRange(world.NativeVertices[0].X, 9.99f, 10.01f);
        Assert.Equal(visual.Textures[0], world.Textures[0]);
    }

    [Fact]
    public void Installed_world_avatar_and_vehicle_render_their_published_visuals()
    {
        string directory = TestResources.GameDirectory;
        DirectoryInfo temp = Directory.CreateTempSubdirectory("world-visual-");
        try
        {
            using WorldAssets stock = new(directory);
            string avatarId = "world/0";
            string vehicleId = $"world/static/{stock.ExamCar.ShapeId}";
            EditableAnimation clip = new("stride", [new(0, "translation", [0, 1], [Vector4.Zero, new(125, 0, 0, 0)])]);
            EditableModel avatar = Triangle("field", 180) with { Animations = [clip] };
            int slot = Enumerable.Range(0, stock.Squall.Animations.Count).First(index => stock.Squall.Animations[index].Frames.Count > 1);
            ModelVisualMapping mapping = new([], [new(slot, ModelAssetExchange.VisualClipKey(avatar, 0)!)], true);
            ModelModInstallPlan plan = ModelModInstaller.Plan([new(avatarId, avatar, true, []) { VisualMapping = mapping }, new(vehicleId, Triangle("world", 180), true, []) { VisualMapping = new([], [], true) }]);
            string mods = Path.Combine(temp.FullName, "Mods");
            string packages = Path.Combine(mods, "Memoria");
            string package = Path.Combine(packages, "Visual");
            Directory.CreateDirectory(packages);
            using GameResourceHost host = new(directory, temp.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            ModelModInstaller.Install(packages, package, plan);
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1");
            host.Mods.Refresh();
            Assert.True(host.Pump(force: true), string.Join(Environment.NewLine, host.Mods.Diagnostics));
            using WorldAssets world = new(directory, host.Resources, host);
            Assert.NotNull(world.Squall.VisualRig);
            Assert.True(world.ExamCar.UsesVisualMaterials);
            Assert.Equal(stock.ExamCar.ShapeId, world.ExamCar.ShapeId);
            Assert.Equal(stock.Squall.Animations[slot].Frames.Count, world.Squall.Animations[slot].Frames.Count);
            Vector3 position = new(24576, 850, -29406);
            WorldCamera camera = new(0, 120, 160, 10, MathF.PI / 3, 900);
            WorldTerrainRenderer renderer = new(world, 320, 224);
            byte[] empty = renderer.Render(position, MathF.PI, slot, 0, camera, avatarVisible: false).ToArray();
            byte[] idle = renderer.Render(position, MathF.PI, slot, 0, camera).ToArray();
            byte[] moved = renderer.Render(position, MathF.PI, slot, world.Squall.Animations[slot].Frames.Count - 1, camera).ToArray();
            NativeWorldStaticModelDraw vehicle = new(world.ExamCar, new(position, new(0, 0, 0)) { Rotation = Matrix4x4.Identity });
            byte[] car = renderer.Render(position, MathF.PI, slot, 0, camera, avatarVisible: false, staticModels: [vehicle]);
            int Difference(byte[] first, byte[] second) => Enumerable.Range(0, 320 * 224).Count(i => !first.AsSpan(i * 4, 4).SequenceEqual(second.AsSpan(i * 4, 4)));
            int actorPixels = Difference(empty, idle);
            int movedPixels = Difference(idle, moved);
            int vehiclePixels = Difference(empty, car);
            Assert.True(actorPixels > 3 && movedPixels > 3 && vehiclePixels > 3, $"World avatar {actorPixels}, authored action {movedPixels}, vehicle {vehiclePixels} pixels.");
            output.WriteLine($"World avatar {avatarId}, slot {slot}, {world.Squall.Animations[slot].Frames.Count} frames, {actorPixels} visible pixels, {movedPixels} changed by the action; vehicle {vehicleId}, {vehiclePixels} visible pixels.");
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Fact]
    public void Visual_geometry_uses_native_depth_and_updates_only_the_presentation_command_stream()
    {
        NativeBattleActionMatrix identity = NativeBattleForeignModelGeometry.Identity;
        NativeBattleCameraProjection camera = new(identity, 100, 160, 108);
        BattleVisualGeometry builder = new();
        BattleVisualMaterial material = new(new(1, 1, [new Rgba32(250, 40, 20)]));
        NativeBattleForeignSurface surface = new(material, [Vector2.Zero, Vector2.Zero, Vector2.Zero], [Vector4.One, Vector4.One, Vector4.One]);
        builder.Draw([new(new(-80, -80, 200), new(80, -80, 200), new(0, 80, 200), surface, true, false)], identity, camera, 0x808080, "actor", new(0, 10, 0, 0, 0));
        NativeBattlePrimitiveDrawMode mode = new(0);
        NativeBattleLogicalCommand stock = new(new("body", 0, 20), 0, 0x20, [0x200000FF, 0, 0, 0], 0, [200, 200, 200, 0], null) { OrderingBucket = 100 };
        NativeBattleResolvedCommandList original = [new(stock, mode, 1)];
        builder.Hide(stock.Packet, stock.Packet.ByteOffset + 16);
        NativeBattleResolvedCommandList display = builder.Present(original, mode);
        Assert.Equal(stock.Packet, original[0].Command.Packet);
        NativeBattleLogicalResolvedCommand presented = Assert.Single(display);
        Assert.Equal(29, presented.Command.OrderingBucket);
        Assert.Same(material, presented.Command.Pilot.ForeignSurface!.Material);
        NativeBattlePreparedPrimitiveFrame frame = new(display, []) { LastDescriptorPerspective = true, LastColorState = NativeBattlePrimitiveColorState.FromColdProcess(), LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess() };
        BattleRenderer renderer = new(320, 216);
        byte[] pixels = renderer.RenderNativePrimitiveFrame(frame, null);
        Assert.Equal(1, renderer.DrawnTriangles);
        int center = (108 * 320 + 160) * 4;
        Assert.True(pixels[center] > 200 && pixels[center + 1] < 60 && pixels[center + 2] < 40);
        BattleVisualGeometry crossing = new();
        crossing.Draw([new(new(-4, 0, 0), new(80, -80, 200), new(0, 80, 200), surface, true, true)], identity, camera, 0x808080, null, new(0, 10, 0, 0, 0));
        NativeBattleResolvedCommandList clipped = crossing.Present([], mode);
        Assert.Equal(2, clipped.Count);
        Assert.All(clipped, triangle => Assert.Equal(2, triangle.Pass));
        Assert.All(clipped.SelectMany(triangle => triangle.Command.VertexPayload4.Take(3)), depth => Assert.True(depth >= 50));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Installed_visual_body_equipment_and_arena_reach_real_battle_callbacks_and_the_scene_renderer(int player, bool authoredWeapon)
    {
        string directory = TestResources.GameDirectory;
        DirectoryInfo temp = Directory.CreateTempSubdirectory("battle-visual-");
        try
        {
            using GameAssets game = new(directory);
            using BattleAssets stock = new(directory);
            int weaponId = stock.WeaponDefinitions.First(weapon => weapon.CharacterId == player).Id;
            BattleModel body = stock.LoadPlayer(player);
            BattleModel weapon = stock.ResolvePlayerRenderWeapon(player, weaponId, body)!;
            int stageId = stock.StageIds.First();
            EditableAnimation Action(string name, float offset) => new(name, [new(0, "translation", [0, 3], [new(offset, 0, 0, 0), new(offset + 4, 0, 0, 0)]), new(0, "rotation", [0], [new(0, 0, 0, 1)])]);
            EditableModel actor = Triangle("battle", 4) with { Animations = [Action("idle", 0), Action("salute", 5)] };
            string key = ModelAssetExchange.VisualNodeKey(actor, 0)!;
            int victory = ModelExternalBankCatalog.VictorySections(game.ReadNativeMemory(), player).FirstOrDefault(-1);
            string external = victory >= 0 ? $"victory-{victory}" : "entry";
            ModelVisualMapping playerMapping = new([new(0, key)], [new(0, ModelAssetExchange.VisualClipKey(actor, 0)!), new(0, ModelAssetExchange.VisualClipKey(actor, 1)!, external)]) { Sockets = [new("weapon", key) { OffsetX = 1 }] };
            string stageName = $"battle/a0stg{stageId:000}.x";
            List<ModelModReplacement> replacements = [new($"battle/{body.Name}", actor, true, []) { VisualMapping = playerMapping }, new(stageName, Triangle("stage", 15), true, []) { VisualMapping = new([], [], true) }];
            if (authoredWeapon)
            {
                replacements.Add(new($"battle/{weapon.Name}", Triangle("battle", 2), true, []) { VisualMapping = new([], [], true) });
            }
            ModelModInstallPlan plan = ModelModInstaller.Plan(replacements);
            string mods = Path.Combine(temp.FullName, "Mods");
            string packages = Path.Combine(mods, "Memoria");
            string package = Path.Combine(packages, "Visual");
            Directory.CreateDirectory(packages);
            using GameResourceHost host = new(directory, temp.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            ModelModInstaller.Install(packages, package, plan);
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1");
            host.Mods.Refresh();
            Assert.True(host.Pump(force: true), string.Join(Environment.NewLine, host.Mods.Diagnostics));
            using BattleAssets assets = new(directory, host.Resources, host);
            BattleDefinition scenario = new() { StageId = stageId, Combatants = [new() { Id = "party-0", Name = "Player", IsPlayer = true, ModelId = player, WeaponId = weaponId, MaximumHp = 1000, CurrentHp = 1000, NativeLimitFamilies = [] }, new() { Id = "enemy-0", Name = "Enemy", ModelId = 1, MaximumHp = 1000, CurrentHp = 1000 }] };
            string bodyId = $"battle/{body.Name}";
            ModelCatalogEntry entry = game.ModelTargetEntry(bodyId);
            EditableModel installed = assets.LoadPlayer(player).VisualRig!.Model;
            NativeBattleGraphicsResource graphics = assets.ReadNativeGraphicsResource(scenario.Combatants[0]);
            Vector3 idleOrigin = CompareBank("embedded");
            Vector3 externalOrigin = CompareBank(external);
            Assert.InRange(Vector3.Distance(idleOrigin, externalOrigin), 4.999f, 5.001f);

            Vector3 CompareBank(string bank)
            {
                CatalogVisualPose preview = game.PrepareCatalogVisualPose(entry, installed, bank, host);
                NativeBattlePoseSource source = game.LoadCatalogBattleModel(entry, bank).NativePoseSource!;
                NativeBattleGraphicsResource bound = bank == "embedded" ? graphics : (graphics with { PoseSource = source }).ApplyAnimationBankOverrides(bank);
                Assert.True(bound.UsesBodyVisualSlots);
                int count = preview.FrameCounts[0];
                Assert.Equal(count, bound.AnimationFrames[0]);
                Assert.True(count >= 2);
                float units = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(source.Skeleton.AsSpan(2, 2)) * (2048f / 4096f) / body.Scale;
                Vector3 first = default;
                float error = 0;
                foreach (int frame in new[] { 0, count / 2, count - 1 }.Distinct())
                {
                    NativeBattleDecodedPose sample = NativeBattlePoseDecoder.Sample(source.Animations.AsSpan(), source.BoneCount, 0, checked((byte)(frame + 1)), false);
                    var bones = NativeBattlePoseMatrices.StageBoneMatrices(source, sample);
                    BattleVisualTriangle triangle = Assert.Single(bound.VisualBody!(bones, 0, frame, count).Triangles);
                    Vector3[] displayed = Assert.Single(preview.Sample(0, frame, false));
                    Vector3[] native = [triangle.A, triangle.B, triangle.C];
                    for (int corner = 0; corner < 3; corner++)
                    {
                        Vector3 point = native[corner];
                        error = Math.Max(error, Vector3.Distance(displayed[corner], new Vector3(point.X, -point.Y, -point.Z) / units));
                    }
                    if (frame == 0)
                    {
                        first = displayed[0];
                    }
                    if (frame == count - 1)
                    {
                        Assert.InRange(Vector3.Distance(first, displayed[0]), 3.999f, 4.001f);
                    }
                }
                Assert.InRange(error, 0, 0.001f);
                output.WriteLine($"Preview and native visual callback, {body.Name} {bank} slot 0, {count} frames, max authoring-space vertex difference {error:G6}.");
                return first;
            }
            BattleSession session = InstalledBattlePractice.Create(scenario, BattleAtbMode.TurnBased, game, assets);
            BattleSession baseline = InstalledBattlePractice.Create(scenario, BattleAtbMode.TurnBased, game, stock);
            session.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: "party-0");
            baseline.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: "party-0");
            BattleScenePresentation scene = new(assets, scenario);
            BattleScenePresentation stockScene = new(stock, scenario);
            try
            {
                HashSet<uint> families = [];
                HashSet<(byte? Slot, byte? Frame)> phases = [];
                int callbacks = 0;
                for (; callbacks < 600 && (families.Count < 3 || phases.Count < 3); callbacks++)
                {
                    session.Tick();
                    baseline.Tick();
                    if (session.Presentation?.PreparedPresentation is not { } prepared)
                    {
                        continue;
                    }
                    foreach (NativeBattleLogicalResolvedCommand row in prepared.Primitives.LastCommands.Values)
                    {
                        if (row.Command.Pilot.ForeignSurface?.Material is BattleVisualMaterial)
                        {
                            families.Add(row.Command.Pilot.Identity.Bank);
                        }
                    }
                    if (families.Contains(0x502D40u) && baseline.Presentation is { } nativePresentation)
                    {
                        var currentPlayer = session.Presentation.Graphics.ActorModels.Entries.Single(entry => entry.Owner is BattlePartyActorModel).State;
                        var native = nativePresentation.Graphics.ActorModels.Entries.Single(entry => entry.Owner is BattlePartyActorModel).State;
                        if (currentPlayer.SequenceState?.PoseFrame114 is not null && currentPlayer.CurrentBodyBoneMatrices is { } current && native.CurrentBodyBoneMatrices is { } stockBones)
                        {
                            Assert.Equal(native.SequenceState?.Pose, currentPlayer.SequenceState.Pose);
                            Assert.Equal(native.SequenceState?.PoseFrame114, currentPlayer.SequenceState.PoseFrame114);
                            Assert.Equal(stockBones.Matrices.Length, current.Matrices.Length);
                            for (int bone = 0; bone < current.Matrices.Length; bone++)
                            {
                                NativeBattleActionMatrix a = stockBones.Matrices[bone];
                                NativeBattleActionMatrix b = current.Matrices[bone];
                                Assert.Equal((a.X, a.Y, a.Z), (b.X, b.Y, b.Z));
                                Assert.True(a.Rotation.AsSpan().SequenceEqual(b.Rotation.AsSpan()));
                            }
                            phases.Add((currentPlayer.SequenceState.Pose, currentPlayer.SequenceState.PoseFrame114));
                        }
                    }
                }
                Assert.Contains(0x500FD0u, families);
                Assert.Contains(0x502D40u, families);
                Assert.Contains(weapon.NativeWeaponUsesBodySkeleton == true ? 0x507E20u : 0x507BF0u, families);
                Assert.True(phases.Count >= 3);
                byte[] visible = scene.Render(session, 320, 216);
                byte[] stockPixels = stockScene.Render(baseline, 320, 216);
                Assert.Equal(320 * 216 * 4, visible.Length);
                int changed = Enumerable.Range(0, 320 * 216).Count(i => !visible.AsSpan(i * 4, 4).SequenceEqual(stockPixels.AsSpan(i * 4, 4)));
                Assert.True(changed > 3);
                Assert.True(body.NativePoseSource!.Skeleton.AsSpan().SequenceEqual(assets.LoadPlayer(player).NativePoseSource!.Skeleton.AsSpan()));
                output.WriteLine($"Stage {stageId}, body {body.Name}, equipment {weapon.Name}, {callbacks} callbacks, {phases.Count} distinct matching native phases, {body.Bones.Count} source joints, {changed} changed scene pixels.");
                Advance(session, () => session.NativeEntryReady);
                session.Combatants.Single(actor => actor.IsPlayer).Atb = BattleSession.AtbMaximum;
                Advance(session, () => session.CanChoosePlayerCommand("party-0"));
                BattleSession restored = InstalledBattlePresentation.Restore(session.CaptureForContinuation(), game, assets);
                restored.Tick();
                Assert.Contains(restored.Presentation!.PreparedPresentation!.Primitives.LastCommands, row => row.Command.Pilot.ForeignSurface?.Material is BattleVisualMaterial && row.Command.Pilot.Identity.Bank == 0x500FD0);
                Assert.True(restored.CanChoosePlayerCommand("party-0"));
                restored.QueueAttack("party-0", "enemy-0");
                Advance(restored, () => restored.Events.Any(evt => evt.Kind == "ActionComplete" && evt.ActorId == "party-0") && restored.ActiveAction is null && restored.Presentation?.HasActiveAction != true);
                Assert.Contains(restored.Events, evt => evt.Kind == "Damage" && evt.ActorId == "party-0" && evt.Amount > 0);

                static void Advance(BattleSession battle, Func<bool> reached)
                {
                    for (int tick = 0; tick < 1800 && !reached(); tick++)
                    {
                        battle.Tick();
                    }
                    Assert.True(reached());
                }
            }
            finally
            {
                scene.ReleaseBattleContent();
                stockScene.ReleaseBattleContent();
            }
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private static EditableModel Target(EditableModel visual, string id, ModelVisualMapping mapping) => visual with { ImportTarget = new(4, id, "geometry") { VisualMapping = mapping } };

    private static EditableModel Triangle(string kind, float size = 1)
    {
        EditableVertex Vertex(float x, float y, float z) => new(new Vector3(x, y, z) * size, Vector3.UnitZ, Vector2.Zero, Vector4.Zero, Vector4.Zero, Vector4.One);
        EditableMesh mesh = new("cloth", [Vertex(-1, 0, -1), Vertex(1, 0, 0), Vertex(0, 1, 1)], [0, 1, 2], 0, Matrix4x4.Identity) { Node = 0, DoubleSided = true };
        return new("visual", kind, [new("attachment", -1, Vector3.Zero, Quaternion.Identity, Vector3.One)], [mesh], [new(1, 1, [new Rgba32(245, 40, 20)])], [], JsonSerializer.SerializeToElement(new { }));
    }
}
