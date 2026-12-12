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
    }

    [Fact]
    public void Installed_visual_body_equipment_and_arena_reach_real_battle_callbacks_and_the_scene_renderer()
    {
        string directory = TestResources.GameDirectory;
        DirectoryInfo temp = Directory.CreateTempSubdirectory("battle-visual-");
        try
        {
            using GameAssets game = new(directory);
            using BattleAssets stock = new(directory);
            int weaponId = stock.WeaponDefinitions.First(weapon => weapon.CharacterId == 0).Id;
            BattleModel body = stock.LoadPlayer(0);
            BattleModel weapon = stock.ResolvePlayerRenderWeapon(0, weaponId, body)!;
            int stageId = stock.StageIds.First();
            EditableModel actor = Triangle("battle", 4);
            string key = ModelAssetExchange.VisualNodeKey(actor, 0)!;
            ModelVisualMapping playerMapping = new([new(0, key)], []) { Sockets = [new("weapon", key) { OffsetX = 1 }] };
            string stageName = $"battle/a0stg{stageId:000}.x";
            ModelModInstallPlan plan = ModelModInstaller.Plan([new($"battle/{body.Name}", actor, true, []) { VisualMapping = playerMapping }, new($"battle/{weapon.Name}", Triangle("battle", 2), true, []) { VisualMapping = new([], [], true) }, new(stageName, Triangle("stage", 15), true, []) { VisualMapping = new([], [], true) }]);
            string mods = Path.Combine(temp.FullName, "Mods");
            string packages = Path.Combine(mods, "Memoria");
            string package = Path.Combine(packages, "Visual");
            Directory.CreateDirectory(packages);
            using GameResourceHost host = new(directory, temp.FullName, watch: false, modsDirectory: mods);
            ModelModInstaller.Install(packages, package, plan);
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1");
            host.Mods.Refresh();
            Assert.True(host.Pump(force: true), string.Join(Environment.NewLine, host.Mods.Diagnostics));
            using BattleAssets assets = new(directory, host.Resources, host);
            BattleDefinition scenario = new() { StageId = stageId, Combatants = [new() { Id = "party-0", Name = "Player", IsPlayer = true, ModelId = 0, WeaponId = weaponId, MaximumHp = 1000, CurrentHp = 1000, NativeLimitFamilies = [] }, new() { Id = "enemy-0", Name = "Enemy", ModelId = 1, MaximumHp = 1000, CurrentHp = 1000 }] };
            BattleSession session = InstalledBattlePractice.Create(scenario, BattleAtbMode.TurnBased, game, assets);
            BattleSession baseline = InstalledBattlePractice.Create(scenario, BattleAtbMode.TurnBased, game, stock);
            session.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: "party-0");
            baseline.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: "party-0");
            BattleScenePresentation scene = new(assets, scenario);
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
                        var player = session.Presentation.Graphics.ActorModels.Entries.Single(entry => entry.Owner is BattlePartyActorModel).State;
                        var native = nativePresentation.Graphics.ActorModels.Entries.Single(entry => entry.Owner is BattlePartyActorModel).State;
                        if (player.SequenceState?.PoseFrame114 is not null && player.CurrentBodyBoneMatrices is { } current && native.CurrentBodyBoneMatrices is { } stockBones)
                        {
                            Assert.Equal(native.SequenceState?.Pose, player.SequenceState.Pose);
                            Assert.Equal(native.SequenceState?.PoseFrame114, player.SequenceState.PoseFrame114);
                            Assert.Equal(stockBones.Matrices.Length, current.Matrices.Length);
                            for (int bone = 0; bone < current.Matrices.Length; bone++)
                            {
                                NativeBattleActionMatrix a = stockBones.Matrices[bone];
                                NativeBattleActionMatrix b = current.Matrices[bone];
                                Assert.Equal((a.X, a.Y, a.Z), (b.X, b.Y, b.Z));
                                Assert.True(a.Rotation.AsSpan().SequenceEqual(b.Rotation.AsSpan()));
                            }
                            phases.Add((player.SequenceState.Pose, player.SequenceState.PoseFrame114));
                        }
                    }
                }
                Assert.Contains(0x500FD0u, families);
                Assert.Contains(0x502D40u, families);
                Assert.Contains(weapon.NativeWeaponUsesBodySkeleton == true ? 0x507E20u : 0x507BF0u, families);
                Assert.True(phases.Count >= 3);
                Assert.Equal(320 * 216 * 4, scene.Render(session, 320, 216).Length);
                Assert.True(body.NativePoseSource!.Skeleton.AsSpan().SequenceEqual(assets.LoadPlayer(0).NativePoseSource!.Skeleton.AsSpan()));
                output.WriteLine($"Stage {stageId}, body {body.Name}, equipment {weapon.Name}, {callbacks} callbacks, {phases.Count} distinct matching native phases, {body.Bones.Count} source joints.");
                Advance(session, () => session.NativeEntryReady);
                session.Combatants.Single(actor => actor.IsPlayer).Atb = BattleSession.AtbMaximum;
                Advance(session, () => session.CanChoosePlayerCommand("party-0"));
                using MemoryStream saved = new();
                JsonSerializer.Serialize(saved, session.Capture());
                saved.Position = 0;
                BattleSession restored = InstalledBattlePresentation.Restore(JsonSerializer.Deserialize<BattleSnapshot>(saved)!, game, assets);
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
