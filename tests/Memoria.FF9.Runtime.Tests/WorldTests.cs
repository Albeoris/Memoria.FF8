using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    public static void Run(string? gameRoot)
    {
        TestTerrain();
        TestCameraTilt();
        TestRain();
        TestPackedFormats();
        TestSpriteOrientation();
        TestTitleTiming();
        TestStormRotation();
        if (gameRoot is not null)
        {
            using Ff9Resources resources = new(gameRoot);
            TestWorldPrefabs(gameRoot);
            WorldResources world = resources.LoadWorld();
            TestGrid(world, 268565);
            TestEntry(world);
            TestProfiles(resources, world);
            TestNavigationGraphics(resources, gameRoot);
            TestControllers(resources);
            TestLowCamera(resources);
            TestVehicleSteering(resources);
            TestVehicleEffects(resources);
            TestBank(resources);
            TestRider(resources);
            TestPilot(resources);
            TestLandmarks(resources);
            TestLanding(resources);
            TestUnderpass(resources);
            TestScenery(resources);
            TestFieldAnimations(resources);
            TestFieldVisibility(resources);
            TestFieldTurns(resources);
            TestScriptedCameras(resources);
            TestGrid(resources.LoadWorld(9000, 4), 269709);
            TestSpecialEncounterFlags(resources);
            TestWorldTitleProgress(resources);
            TestSession(resources);
            TestCavernExit(resources);
        }
    }

    private static void TestRain()
    {
        Vector3 center = new Vector3(30986, 101, -23243) / 32;
        Require(WorldState.RainAt(center, 0) == 64 && WorldState.RainAt(center, 8) == 64, "world downpour maximum");
        Require(WorldState.RainAt(center, 1) == 0, "scenario suppresses rain");
        Require(WorldState.RainAt(center + Vector3.UnitZ * 1131 / 32, 0) == 1, "rain at inner boundary");
        Require(WorldState.RainAt(center + Vector3.UnitY * 1132 / 32, 0) == 0, "altitude at outer boundary");
    }

    private static void TestTerrain()
    {
        WorldTerrain code = new(0xC52B);
        Require(code is { EventId: 3, AreaId: 5, Topography: 10, Flags: 3 }, "polygon components");
        Require(new WorldTerrain(0x00E4).Topography == 57, "sea topography");
        Require(WorldGrid.Wrap(-1, 1) == new Vector2(1535, -1279) && WorldGrid.Wrap(1536, -1280) == Vector2.Zero, "seam wrapping");

        Vector3[] vertices = [new(0, 1, 0), new(4, 5, 0), new(0, 1, -4)];
        Vector4[] tangents = [new(4078, 0, 0, 0), new(0xC52B, 0, 0, 0), Vector4.Zero];
        WorldMesh mesh = new("plane", vertices, new Vector2[3], [0, 1, 2, 1, 2, 0], tangents);
        Require(mesh.Terrain[1] == code && mesh.TryProject(1, -1, out int index, out float y) && index == 1 && y == 2, "first indexed tangent, collision mask and interpolation");
        Require(mesh.TryProject(1, -1, out index, out y, verifyPlacement: true) && index == 0 && y == 2, "placement mask");
        Require(!mesh.TryProject(3, -3, out _, out _), "triangle boundary");
        WorldMesh underside = new("underside", vertices, new Vector2[3], [1, 0, 2], tangents);
        Require(!underside.TryProject(1, -1, out _, out _) && underside.TryProject(1, -1, out _, out _, verifyPlacement: true), "surface orientation");
        tangents[0].X = 0.5f;
        RejectInvalid(() => new WorldMesh("malformed", vertices, new Vector2[3], [0, 1, 2], tangents));
        RejectInvalid(() => WorldEntry.FromGlobals(new byte[72]));
        RejectInvalid(() => WorldEncounter.ReadImage(new byte[15]));
        RejectInvalid(() => WorldEmitter.ReadImage(new byte[15]));
        RejectInvalid(() => new WorldSpriteBank(new byte[15]));
        RejectInvalid(() => new WorldSpriteBank(new byte[16]));
        byte[] image = new byte[4096];
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(12), 1);
        RejectInvalid(() => WorldEncounter.ReadImage(image));
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), 1);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(2048), 67);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(2064), 272);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(2068), 2048);
        RejectInvalid(() => WorldEncounter.ReadImage(image));

        byte[] globals = new byte[2048];
        globals[64] = 7;
        globals[66] = 1;
        globals[67] = 255;
        globals[68] = 255;
        globals[71] = 255;
        globals[72] = 201;
        Require(WorldEntry.FromGlobals(globals) == new WorldEntry(65543, -1, -65536, 201), "signed world entry globals");
    }

    private static void TestWorldPrefabs(string root)
    {
        using UnityArchive archive = UnityArchive.Open(Path.Combine(root, "StreamingAssets", "p0data3.bin"));
        int blocks = 0;
        HashSet<UnityReference> transforms = [];
        foreach (UnityObject component in archive.Objects.Values.Where(item => item.ClassId == 114))
        {
            UnityMonoBehaviour behaviour = archive.ReadMonoBehaviour(component);
            if (behaviour.Script.FileId != 0 || archive.ReadMonoScript(archive.Objects[behaviour.Script.PathId]).ClassName != "WMBlockPrefab")
            {
                continue;
            }

            WorldBlockPrefab prefab = WorldBlockPrefab.Read(archive.ReadTree(component));
            Require(behaviour.Enabled && archive.ReadGameObject(archive.Objects[behaviour.Owner.PathId]).Active, "active world block prefab");
            Require(prefab.Transforms.Count == 23, "world block transform slots");
            foreach (UnityReference slot in prefab.Transforms.Where(slot => !slot.IsNull))
            {
                Require(slot.FileId == 0 && archive.Objects[slot.PathId].ClassId == 4 && transforms.Add(slot), "unique local world block transform");
            }
            blocks++;
        }
        Require(blocks == 962 && transforms.Count == 2922, "installed world block prefabs and layers");
    }

    private static void TestGrid(WorldResources world, int expectedTriangles)
    {
        Require(world.Scene.Fog is { Enabled: true, HeightFog: true, Distance: true, Radial: false, Height: 29, Density: 0.07f, StartDistance: 55.5f, Shader: "Hidden/GlobalFog" }, "camera global fog component");
        Require(world.Scene.Settings.WrapWorld && world.Scene.Rain.Enabled && world.Scene.Lights.Count == 3, "world scene settings and light rig");
        Require(world.Scene.Lights.All(light => light is { Type: 1, Enabled: true, Intensity: 1 }), "installed directional lights");
        WorldWeather original = world.Weather[0];
        WorldScene dim = world.Scene with { Lights = [world.Scene.Lights[0] with { Enabled = false }, world.Scene.Lights[1] with { Intensity = 0.5f }, world.Scene.Lights[2]] };
        Require(dim.ApplyLights(original) == (original with { Light0 = Vector3.Zero, Light1 = original.Light1 * 0.5f }), "weather preserves scene light intensities");
        WorldSceneComponents components = world.Scene.Components;
        Require(!components.Root.Disc.IsNull && !components.Root.Settings.IsNull && components.Root.SeaPrefab.IsNull, "serialized world root and runtime ocean allocation");
        Require(components.Root.Effects.Thunder1.Count == WorldStorm.Count && components.Root.Effects.Thunder2.Count == WorldStorm.Count && components.Root.Effects.Arches.Count == WorldStorm.Count, "scene effect slots");
        Require(components.Root.Transform is { ScreenDistance: 220, ClipDistance: 300000 } && components.Root.Transform.Rotation == Quaternion.Identity, "initial projection state");
        Require(components.Director.ForceTwenty && !components.Tweaks.CustomCamera && !components.Watcher.Eye.IsNull && !components.ShowMenu, "world scene presentation controls");
        Require(components.Animations.Zidane.Idle.IsNull && components.Animations.Ship.Moving.IsNull && components.Aspect.Size == Vector2.Zero, "runtime-assigned animation and camera links");
        WorldTextureBank bank = world.Scene.Textures;
        Require(bank.Sequences.Count == 10 && bank.Targets.Count == 4 && bank.Beaches.Count == 2 && bank.Layers.Count == 2, "world texture bank channels");
        Require(bank.Sea.Limit == 6 && bank.River.Limit == 6 && bank.Sea6.Limit == 4 && bank.Sequences["Sea_11_192_64"].Textures.Count == 6, "world texture bank palette bounds");
        Require(bank.Sequences.Values.All(s => s.Enabled && s.Material.IsNull && s.Textures.All(t => t.IsNull)), "world texture slots are populated at load time");
        Require(world.Scene.Blocks.Count == 480 && world.Scene.Blocks.Count(b => b.Features.HasSpecialObject) == 65, "world block placements");
        int triangles = 0;
        int sea = 0;
        int switchable = 0;
        HashSet<int> areas = [];
        Dictionary<string, WorldMaterial> materials = [];
        for (int row = 0; row < WorldGrid.Rows; row++)
        {
            for (int column = 0; column < WorldGrid.Columns; column++)
            {
                WorldBlock block = world.Block(column, row);
                Require(block.Placement.Number == row * WorldGrid.Columns + column && block.Column == column && block.Row == row, "block coordinates come from the scene");
                if (block.IsSea)
                {
                    Require(block.FirstForm.Count == 1 && world.Material(block.FirstForm[0]).Name == "Sea4" && block.Prefab[WorldLayerSlot.Sea6].IsNull, "shared ocean fragment avoids duplicate event polygons");
                    Require(world.TryProject(block.Origin.X + 61, block.Origin.Z - 46, out WorldLocation water) && water.Terrain.Code == 0x40E4, "shared ocean keeps the event tag on Sea4");
                    sea++;
                }
                if (block.Switchable)
                {
                    switchable++;
                }
                foreach (WorldMesh layer in block.FirstForm.Concat(block.SecondForm))
                {
                    WorldMaterial material = world.Material(layer);
                    materials.TryAdd(material.Name, material);
                }
                foreach (WorldMesh layer in block.FirstForm)
                {
                    triangles += layer.Terrain.Length;
                    foreach (WorldTerrain surface in layer.Terrain)
                    {
                        areas.Add(surface.AreaId);
                    }
                }
                Require(world.TryProject(block.Origin.X + 32, block.Origin.Z - 32, out WorldLocation hit) && hit.BlockIndex == row * WorldGrid.Columns + column, "block center projection");
            }
        }
        TestMaterials(materials);
        TestPackedWorld(world);
        Require(triangles == expectedTriangles && areas.Count == 64 && switchable == 26 && sea == 205 && world.Map.Count == 480, $"disc {world.Disc} world geometry");
    }

    private static void TestEntry(WorldResources world)
    {
        Require(world.Zones.Count == 64 && world.AreaNames.Count == 64 && world.Zones[0] == 0 && world.Zones[2] == 1, "zone and area tables");
        Require(world.SelectEncounter(new WorldTerrain(0), true, 0) == 358 && world.SelectEncounter(new WorldTerrain(0), true, 255) == 362 && world.SelectEncounter(new WorldTerrain(0), false, 0) == 360, "terrain, fog and weighted encounter tables");
        Require(world.TryProject(453, -75, out WorldLocation first) && first.Terrain.Code == 0x00E8, "default form");
        Require(world.TryProject(453, -75, out WorldLocation second, secondForm: true) && second.Terrain.Code == 0x386C, "alternate form");
        Require(world.Controllers[0].Supports(new WorldTerrain(0xC52B)), "on-foot terrain mask");
        Require(!world.TryLand(new WorldEntry(0, 0, 0, 0), out _), "on-foot landing at sea");
        Require(world.TryLand(new WorldEntry(0, 0, 0, 0), out _, controller: 7), "ship landing at sea");

        WorldEntry forest = new(311341, -864, -191812, 28);
        Require(world.TryLand(forest, out WorldLocation landing) && landing is { BlockIndex: 283, CellX: 38, CellY: 23, EventTag: 0 } && Math.Abs(landing.Position.Y * WorldGrid.FixedPointScale + forest.Y) < 1, "Evil Forest landing");
        WorldCamera camera = new WorldState { Scenario = 2400 }.GetCamera(world, landing.Position, landing.Terrain);
        Require(camera.Eye.Z > landing.Position.Z && camera.FieldOfView is > 41 and < 42, "first landing camera orientation");
        for (int i = 1; i <= 16; i++)
        {
            Vector3 point = Vector3.Lerp(camera.Eye, landing.Position + Vector3.UnitY, i / 16f);
            Require(!world.TryProject(point.X, point.Z, out WorldLocation surface, verifyPlacement: true) || surface.Position.Y < point.Y, "forest ridge does not hide the actor");
        }

        Require(world.TryLand(new WorldEntry(306800, -737, -203454, 132), out WorldLocation cave) && cave is { BlockIndex: 306, CellX: 37, CellY: 24, EventTag: 0 }, "Ice Cavern landing");
        Require(world.TryProject(1215, -747, out WorldLocation west) && west.EventTag == 0x9795, "west entrance cell");
        Require(world.TryProject(1219, -749, out WorldLocation east) && east.EventTag == 0x9799, "east entrance cell");
        Require(world.TryProject(1198, -795, out WorldLocation ice) && ice.EventTag == 0x9895, "Ice Cavern entrance");

        EventMachine machine = new(EventProgram.Parse(world.Script), new InitializationHost(), new byte[2048]);
        machine.Tick();
        EventObject root = machine.Find(0)!;
        Require(root.HasTag(west.EventTag) && root.HasTag(ice.EventTag), "installed world transfer functions");
        Require(!landing.RequestEvent(machine) && east.RequestEvent(machine) && root.Tag == east.EventTag && root.Level == 1, "cell event dispatch");
        Require(!ice.RequestEvent(machine), "running transfer priority");
    }

    private static void TestSession(Ff9Resources resources)
    {
        Ff9Session session = StartField(resources, 262, 2400);
        for (int i = 0; i < 180 && session.World == null; i++)
        {
            session.Tick(Aim(session, 1130, 2900));
        }

        Require(session.World?.EventId == 9000 && session.State.Frame == 0, "walk out of the field into the installed world event");
        Require(WorldEntry.FromGlobals(session.Machine.Globals) == new WorldEntry(311341, -864, -191812, 28), "script-authored landing coordinates");
        session = Ff9Session.Restore(resources, session.Capture());
        Advance(session, game => game.State.Dialogs.ContainsKey(3), 24);
        Require(session.State.Dialogs[3].TextId == 70 && !session.State.UserControl && session.Machine.ControlId == 11, "first-visit navigation guide");
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Advance(session, game => game.State.UserControl && game.State.Dialogs.Count == 0, 12);
        Require(BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals) == 2411 && session.WorldPosition?.BlockIndex == 283, "continuation after the guide");
        byte[] ready = session.Capture();
        TestSpriteRestore(resources, ready);
        TestWorldContact(resources, ready);
        TestWorldWeather(resources, ready);
        Ff9Session camera = Ff9Session.Restore(resources, ready);
        Advance(camera, game => game.Progress.World!.Clock >= 10, 4);
        camera.Tick(new FieldInput(0xb00));
        Require(camera.Progress.World is { CameraYaw: 32, CameraRaise: 256, CameraLocked: true }, "world shoulder controls");
        byte[] tilted = camera.Capture();
        Require(camera.TryWorldCamera(out WorldCamera pose) && camera.TryWorldCamera(out WorldCamera same) && pose == same && camera.Capture().AsSpan().SequenceEqual(tilted), "redrawing does not advance the camera");
        Ff9Session raised = Ff9Session.Restore(resources, tilted);
        Advance(raised, game => game.Progress.World!.CameraRaise == 4096, 32);
        Require(raised.Progress.World is { CameraYaw: 32, CameraRaiseRate: 0 }, "camera input survives restoration");
        Require(raised.TryWorldCamera(out WorldCamera high) && high.Eye.Y > pose.Eye.Y, "world camera height response");
        float? elevation = raised.Progress.World!.CameraEyeHeight;
        raised.Progress.World.Parameters[5] = 1;
        for (int i = 0; i < 6; i++)
        {
            raised.Tick(new FieldInput(0x200));
        }
        Require(elevation != null && raised.Progress.World.CameraEyeHeight == elevation && raised.Progress.World.CameraRaise < 4096, "world camera vertical lock");
        raised.Progress.World!.CameraYaw = 4096;
        RejectInvalid(() => Ff9Session.Restore(resources, raised.Capture()));

        Ff9Session invalid = Ff9Session.Restore(resources, ready);
        invalid.Progress.World!.Clock = Ff9Session.FieldTicksPerSecond;
        RejectInvalid(() => Ff9Session.Restore(resources, invalid.Capture()));

        // The script checks the title phase before reporting the blocked forest entrance.
        Ff9Session forest = Ff9Session.Restore(resources, ready);
        Advance(forest, game => game.State.Frame >= 210, 330);
        byte[] afterTitle = forest.Capture();
        TestNavigation(resources, ready, afterTitle);
        for (int i = 0; i < 16 && !forest.State.Dialogs.ContainsKey(6); i++)
        {
            forest.Tick(forest.Progress.World!.Steer(0, 1));
        }
        Require(forest.State.Dialogs.GetValueOrDefault(6)?.TextId == 82 && forest.State.UserControl, "petrified forest entrance");

        for (int i = 0; i < 230 && !session.State.Dialogs.ContainsKey(7); i++)
        {
            if (i == 47)
            {
                Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
                FieldInput step = Aim(session, 306700, -203720);
                session.Tick(step);
                resumed.Tick(step);
                Require(resumed.Capture().AsSpan().SequenceEqual(session.Capture()), "movement and script clock after restore");
                session = resumed;
                continue;
            }
            session.Tick(Aim(session, 306700, -203720));
        }
        Require(session.WorldPosition?.EventTag == 0x9895 && session.State.Dialogs.GetValueOrDefault(7)?.TextId == 40, "walk to the Ice Cavern prompt");
        session = Ff9Session.Restore(resources, session.Capture());
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Advance(session, game => game.World == null, 64);
        Require(session.State.Map == 300 && session.Progress.World == null && session.State.Frame == 0, "world script chose the Ice Cavern field");
        Advance(session, game => game.Machine.ControlId != 0, 8);
        Require(session.State.Actors[session.Machine.ControlId].Model >= 0, "destination field initialized the player");

        // A separate continuation after the title exercises the distance counter and a seeded encounter.
        Ff9Session walk = Ff9Session.Restore(resources, afterTitle);
        walk.Progress.Random.State = 1685;
        walk.Progress.RainStrength = 24;
        for (int i = 0; i < 64 && walk.Battle == null; i++)
        {
            walk.Tick(Aim(walk, 306700, -203720));
        }
        Require(walk.Battle?.Resources.Id == 358 && walk.Progress.World?.LastEncounter == 358, "world encounter selected from the current terrain");
        Require(walk.RandomEncounter && walk.Battle?.RainStrength == 0, "dry world battle clears field precipitation");
        walk.Tick();
        Require(walk.Battle?.Resources.Scene.Monsters.Count > 0, "installed encounter initialized");
    }

    private static void TestFieldModelShifts(Ff9Resources resources)
    {
        FieldActorDisplay profile = resources.FieldActors;
        Require(profile.RootShift(951, 294, -1) == -Vector3.UnitZ * 240 && profile.RootShift(1402, 306, -1) == -Vector3.UnitZ * 190, "gargant variants have distinct local displacements");
        Require(profile.RootShift(116, 22, -1) == new Vector3(0, 40, 25) && profile.RootShift(115, 22, -1) == Vector3.Zero, "ladder correction is scoped to the authored background");
        Require(profile.RootShift(2458, 488, -0.5f) == Vector3.Zero, "intermediate model scale selects neither reflection");
        for (int model = 235; model <= 237; model++)
        {
            Require(profile.RootShift(1606, model, -1) == -Vector3.UnitZ * 20 && profile.RootShift(1607, model, -1) == Vector3.Zero, "field prop variants");
        }

        Ff9Session harbor = StartField(resources, 2458, 10200);
        Advance(harbor, game => game.State.Frame == 5, 5);
        CheckRoot(harbor, 6, 220, 8.70f);
        CheckRoot(harbor, 9, 130, -5.14f);
        Ff9Session dock = StartField(resources, 551, 3140);
        Advance(dock, game => game.State.Frame == 5, 5);
        CheckRoot(dock, 12, 650, -24.62f);

        void CheckRoot(Ff9Session game, int id, float length, float vertical)
        {
            FieldActor actor = game.State.Actors[id];
            FieldActorPose pose = new FieldActorPoses().Resolve(resources, game.Field, game.State, id, game.State.Frame);
            int root = pose.Model.FindNode("bone000");
            UnityAnimationClip clip = game.Field.Motions!.Read(actor.Animation.Clip);
            Matrix4x4 sampled = pose.Model.TransformNode(root, clip, actor.Animation.SampleTime(clip, game.State.Frame));
            Vector3 from = (sampled * pose.World).Translation;
            Vector3 to = (pose.Transforms[root] * pose.World).Translation;
            Require(pose.World.Translation == actor.Position && Math.Abs(Vector3.Distance(from, to) - length) < 0.001f, "translation moves only the animated root and descendants");
            FieldCamera camera = game.Field.Background!.Cameras[game.State.Camera];
            Require(camera.TryProject(from, out Vector3 start) && camera.TryProject(to, out Vector3 end) && Math.Abs(end.Y - start.Y - vertical) < 0.01f, "projected displacement follows the animated local axis");
        }
    }

    private static void TestFieldRiderPose(Ff9Resources resources)
    {
        Ff9Session riding = StartField(resources, 2951, 11600);
        Advance(riding, game => game.State.Actors.GetValueOrDefault(29)?.AnimationLeader == 9, 10);
        FieldActor rider = riding.State.Actors[29];
        Require(rider.Animation is { Clip: 12750, FrameCount: 40 }, "rider starts on the idle clip");
        CheckSeat(riding);
        Advance(riding, game => game.State.Actors[29].Animation.Clip == 12782, 10);
        Require(rider.Animation.Frame == 1 && rider.Animation.FrameCount == 24, "rider starts the new clip on its own first step");
        Ff9Session resumed = Ff9Session.Restore(resources, riding.Capture());
        CheckSeat(resumed);
        for (int i = 0; i < 10; i++)
        {
            riding.Tick();
            resumed.Tick();
            CheckSeat(resumed);
            Require(resumed.State.Actors[29].Animation.Frame == riding.State.Actors[29].Animation.Frame, "restored rider frame follows its own clock");
        }

        void CheckSeat(Ff9Session game)
        {
            FieldActorPoses poses = new();
            Vector3 rider = Root(29);
            Vector3 carrier = Root(9);
            Require(Vector3.Distance(rider, carrier - Vector3.UnitY * 105) < 0.001f, "animated rider root follows the moving carrier in field space");

            Vector3 Root(int id)
            {
                FieldActorPose pose = poses.Resolve(resources, game.Field, game.State, id, game.State.Frame);
                return (pose.Transforms[pose.Model.FindNode("bone000")] * pose.World).Translation;
            }
        }
    }

    private static void TestFieldAttachmentOrigin(Ff9Resources resources)
    {
        byte[] globals = new byte[2048];
        globals[2] = 8;
        globals[0x43e / 8] = 1 << (0x43e % 8);
        globals[0x413 / 8] = 1 << (0x413 % 8);
        Ff9Session game = StartField(resources, 2954, 11600, globals);
        // Wait for the map-index branch that assigns a different animation leader on frame seven.
        Advance(game, scene => scene.State.Frame == 8, 8);
        Require(game.State.Actors[11].Model == 220 && game.State.Actors[26].Model == 98, "installed Chocobo's Paradise carrier and rider");
        Ff9Session alternate = Ff9Session.Restore(resources, game.Capture());
        alternate.Machine.Globals[2] = 7;
        alternate.State.Actors[11].ParentOffset = Vector3.UnitZ;
        Require(alternate.Machine.Request(11, 25, 0), "alternate attachment request");
        alternate.Tick();
        Require(alternate.State.Actors[26].ParentOffset == Vector3.UnitZ, "ordinary attachment inherits its carrier's offset");

        Require(game.Machine.Request(11, 25, 0), "installed attachment request");
        game.Tick();
        Vector3 offset = new(30, 150, 0);
        Require(game.State.Actors[26] is { ParentId: 11, ParentBone: 30 } rider && rider.ParentOffset == offset, "map index selects a local bone offset");
        game.Machine.Globals[2] = 7;
        Ff9Session restored = Ff9Session.Restore(resources, game.Capture());
        restored.Tick();
        FieldActorPoses poses = new();
        FieldActorPose child = poses.Resolve(resources, restored.Field, restored.State, 26, restored.State.Frame);
        FieldActorPose carrier = poses.Resolve(resources, restored.Field, restored.State, 11, restored.State.Frame);
        Require(restored.State.Actors[26].AnimationLeader == null && child.World == carrier.Attachment(30, offset) && restored.State.Actors[11].ParentOffset == Vector3.Zero, "the stored offset survives restore without moving its carrier");
    }

    private static void TestFieldVisibility(Ff9Resources resources)
    {
        TestFieldAttachmentOrigin(resources);
        TestFieldRiderPose(resources);
        TestFieldModelShifts(resources);
        Ff9Session session = StartField(resources, 2924, 11000);
        Advance(session, game => game.State.Frame == 8, 8);
        FieldActor actor = session.State.Actors[8];
        Require(actor.RenderQueue == 2000 && actor.CameraVisible, "actor queue before field light shafts");
        FieldCamera camera = session.Field.Background!.Cameras[session.State.Camera];
        Matrix4x4 projection = camera.WorldToCamera;
        Vector3 position = actor.Position;
        actor.Position += new Vector3(projection.M13, projection.M23, projection.M33) * 32000;
        session.Tick(default);
        Require(actor.CameraVisible && actor.FrontCamera == false, "late update records the next camera flag");
        session = Ff9Session.Restore(resources, session.Capture());
        actor = session.State.Actors[8];
        actor.Position = position;
        session.Tick(default);
        Require(!actor.CameraVisible && actor.FrontCamera == true, "event pass consumes the previous camera flag after restore");
        session.Tick(default);
        Require(actor.CameraVisible, "camera visibility resumes on the next frame");
        actor.RenderQueue = null;
        actor.FrontCamera = null;
        session = Ff9Session.Restore(resources, session.Capture());
        Require(session.State.Actors[8] is { CameraVisible: true, FrontCamera: true, RenderQueue: 2000 }, "absent presentation state derives from the restored actor");

        Ff9Session street = StartField(resources, 2052, 9400);
        Advance(street, game => game.State.Frame == 2, 2);
        FieldActor carried = street.State.Actors[4];
        Require(carried is { ParentId: 22, ParentBone: 16, Model: 555 }, "street prop attachment");
        FieldActorPoses poses = new();
        FieldActorPose prop = poses.Resolve(resources, street.Field, street.State, 4, street.State.Frame);
        FieldCamera streetCamera = street.Field.Background!.Cameras[street.State.Camera];
        float Depth(Vector3 point) => Vector3.Transform(point, streetCamera.WorldToCamera).Z / 4 + streetCamera.DepthOffset;
        Require(Depth(carried.Position) < 0 && Depth(prop.World.Translation) is > 2343 and < 2345 && carried.FrontCamera == true, "visibility uses the carrier bone instead of the off-camera event coordinate");
        street = Ff9Session.Restore(resources, street.Capture());
        street.Tick(default);
        poses.Clear();
        FieldActorPose next = poses.Resolve(resources, street.Field, street.State, 4, street.State.Frame);
        Require(street.State.Actors[4].CameraVisible && Depth(next.World.Translation) is > 2349 and < 2351, "attached actor advances on the restored pose");
    }

    private static void TestFieldAnimations(Ff9Resources resources)
    {
        Ff9Session dali = StartField(resources, 403, 2700);
        Advance(dali, game => game.State.Frame == 8, 8);
        Require(dali.State.Animations[0].Wait[3] == -1 && dali.State.Animations[1].Wait[3] == -1, "both play ranges have terminal frames");
        dali.Tick(default);
        Require(dali.State.Animations[0].Wait[3] == 0 && dali.State.Animations[1].Wait[3] == -1 && dali.State.Animations[3].Cursor == 672, "first terminal frame ends the animation service");
        dali = Ff9Session.Restore(resources, dali.Capture());
        dali.Tick(default);
        Require(dali.State.Animations[1].Wait[3] == 0 && dali.State.Animations[3].Cursor == 672, "second terminal frame resumes independently");
        dali.Tick(default);
        Require(dali.State.Animations[3].Cursor == 784 && dali.State.Animations[4].Cursor == 742, "later layers resume after the last terminal frame");

        foreach (int field in new[] { 1053, 1103 })
        {
            Ff9Session session = StartField(resources, field, 4200);
            Advance(session, game => game.State.Frame == 7, 8);
            Require(session.State.Animations.Length == (field == 1053 ? 1 : 2), "field water layers");
            Require(session.State.Animations.All(a => a is { Cursor: 640, Rate: 128 }), "field script selects half-speed water animation");
            Ff9Session restored = Ff9Session.Restore(resources, session.Capture());
            Advance(restored, game => game.State.Frame == 12, 6);
            Require(restored.State.Animations.All(a => a.Cursor == 0), "water cycle wraps after restoration");
            Advance(restored, game => game.State.Frame == 13, 1);
            Require(restored.State.Animations.All(a => a.Cursor == 128), "next water frame after wrap");
        }
    }

    private static void TestCavernExit(Ff9Resources resources)
    {
        Ff9Session session = StartField(resources, 311, 2540);
        for (int i = 0; i < 120 && session.World == null; i++)
        {
            session.Tick(Aim(session, -325, -1090));
        }

        Require(session.World?.EventId == 9011 && session.State.Frame == 0, "Ice Cavern exit selected the later world event");
        Advance(session, game => game.State.Frame >= 12, 24);
        Require(session.State.UserControl && session.Machine.ControlId == 14 && session.WorldPosition?.Terrain.AreaId == 2, "cavern exit landing and controller");
        Vector3 airship = session.State.Actors[8].Position;
        session = Ff9Session.Restore(resources, session.Capture());
        for (int i = 0; i < 20 && !session.State.Dialogs.ContainsKey(7); i++)
        {
            session.Tick(session.Progress.World!.Steer(1, 0));
        }
        Require(session.State.Actors[8].Position != airship && session.WorldPosition?.EventTag == 0x9A91 && session.State.Dialogs.ContainsKey(7), "world actor motion and second entrance prompt after restore");
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Advance(session, game => game.World == null, 64);
        Require(session.State.Map == 311, "world script chose the opposite cave entrance");
        Advance(session, game => game.Machine.ControlId != 0, 8);
    }

    private static Ff9Session StartField(Ff9Resources resources, int map, ushort scenario, byte[]? initial = null)
    {
        byte[] globals = initial ?? new byte[2048];
        BinaryPrimitives.WriteUInt16LittleEndian(globals, scenario);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Random.State = 96;
        FieldState field = new() { Map = map };
        EventMachine machine = new(EventProgram.Parse(resources.ReadEvent(map >= 9000 ? "world" : "field", field.Map)), new InitializationHost(), globals);
        machine.BindParty(progress.Party.Slots);
        var snapshot = new { Version = 1, resources.Language, Progress = progress, Field = field, Machine = machine.Capture() };
        return Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(snapshot, new JsonSerializerOptions { IncludeFields = true }));
    }

    private static FieldInput Aim(Ff9Session game, int x, int z)
    {
        Vector3 position = game.State.Actors[game.Machine.ControlId].Position;
        return game.Progress.World?.Steer(x - position.X, z - position.Z) ?? new FieldInput(0, x - (int)position.X, z - (int)position.Z);
    }

    private static void Advance(Ff9Session game, Func<Ff9Session, bool> condition, int limit)
    {
        for (int i = 0; i < limit && !condition(game); i++)
        {
            game.Tick();
        }
        Require(condition(game), $"event progression on map {game.State.Map}, frame {game.State.Frame}");
    }

    private sealed class InitializationHost : IEventHost
    {
        public EventResult Execute(EventObject actor, int opcode, EventArguments args)
        {
            if (opcode != 0xC4)
            {
                throw new NotSupportedException($"Unexpected world initializer opcode {opcode:X}.");
            }

            _ = args.Byte();
            _ = args.Int16();
            return EventResult.Continue;
        }

        public int Evaluate(EventObject actor, int operation, int[] operands) => throw new NotSupportedException();
        public int ReadSystem(int index) => throw new NotSupportedException();
        public int ReadObject(int id, int property) => throw new NotSupportedException();
    }

    private static void RejectInvalid(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException("Accepted invalid world data.");
    }

    private static void Require(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"World check failed for {name}.");
        }
    }
}
