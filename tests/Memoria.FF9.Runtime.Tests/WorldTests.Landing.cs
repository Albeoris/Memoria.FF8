using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestUnderpass(Ff9Resources resources)
    {
        Ff9Session session = Vehicle(resources, 0, 5990);
        FieldActor actor = session.State.Actors[session.Machine.ControlId];
        actor.Position = new Vector3(229500, -749, -90846);
        Require(session.World!.TryProject(actor.Position.X / 256, actor.Position.Z / 256, out var bridge) && bridge.Terrain.Code == 0x1bee, "sky probe hits the object over the road");
        Require(session.WorldPosition?.Terrain.Code == 0x1b44, "grounded actor sees the road below the bridge");
        Require(session.World.TryProject(bridge.Position.X, bridge.Position.Z, out var above, actorHeight: bridge.Position.Y) && above == bridge, "a probe from above still hits the bridge");
        Require(session.World.TryProject(bridge.Position.X, bridge.Position.Z, out var fromFlight, flying: true, actorHeight: 3) && fromFlight == bridge, "flight casts from the sky");
        for (int i = 0; i < 30; i++)
        {
            session.Tick(session.Progress.World!.Steer(0, 1));
            Require(session.WorldPosition?.Terrain.Code == 0x1b44, "underpass traversal keeps the lower surface");
            if (session.State.Frame == 17)
            {
                session = Ff9Session.Restore(resources, session.Capture());
                actor = session.State.Actors[session.Machine.ControlId];
            }
        }
        Require(actor.Position.Z > -89000 && Math.Abs(actor.Position.X - 229500) <= 1, "walk out of the underpass after restoration");
    }

    private static void TestLanding(Ff9Resources resources)
    {
        Ff9Session ship = Vehicle(resources, 7);
        FieldActor sailor = ship.State.Actors[ship.Machine.ControlId];
        sailor.Position = new Vector3(244134, 180, -20481);
        Require(ship.WorldPosition?.Terrain.Topography == 53 && ship.TryWorldDismount(out Vector3 beach) && beach == new Vector3(245168, -90, -20052), "ship finds a beach along the shore");
        Require(Probe(ship) == new Vector3(245168, -90, -20052), "script receives the shoreline coordinates");
        sailor.Position = new Vector3(1056 * 256, 180, -32 * 256);
        Require(Probe(ship) == new Vector3(10000), "open sea cannot be used as a landing");
        List<FieldSound> sounds = [];
        ship.Sound += sounds.Add;
        ship.Machine.Globals[190] = 0;
        MovementTests.Commands(ship, [0xc4, 0, 1, 0, 0, 4]).Tick();
        Require(ship.Progress.World is { Control: 0, CameraBlendSpeed: 512 } && sounds.Contains(new FieldSound(0x5100, 1497, 1000, 0, 0)) && sounds.Contains(new FieldSound(0x5100, 1498, 500, 0, 0)), "ship disembark and stereo stop times");

        Ff9Session flight = Vehicle(resources, 8);
        FieldActor pilot = flight.State.Actors[flight.Machine.ControlId];
        pilot.Position = new Vector3(1200 * 256, -1030, -759 * 256);
        Require(Probe(flight) == new Vector3(307840, -1002, -194304), "airship landing above a flat surface");
        foreach (WorldLandingZone zone in flight.World!.LandingZones)
        {
            pilot.Position = (zone.Center with { Y = -30 }) * 256;
            Require(Probe(flight) == new Vector3(10000), "restricted landing area");
        }

        pilot.Position = new Vector3(1200 * 256, -1030, -759 * 256);
        sounds.Clear();
        flight.Sound += sounds.Add;
        MovementTests.Commands(flight, [0xc4, 0, 30, 0, 0, 4]).Tick();
        Require(flight.Progress.World is { CameraTransition: true, CameraBlend: 0, CameraBlendSpeed: 64 } && sounds.Contains(new FieldSound(0xd301, 1499, 0, 60, 0)) && sounds.Contains(new FieldSound(0, 69, 0, 0, 0)), "begin airship descent");
        Advance(flight, game => game.Progress.World!.CameraBlend >= 256, 9);
        Ff9Session restored = Ff9Session.Restore(resources, flight.Capture());
        Require(restored.TryWorldCamera(out WorldCamera after) && flight.TryWorldCamera(out WorldCamera before) && before == after, "restore a camera transition");
        restored.Machine.Globals[190] = 0;
        MovementTests.Commands(restored, [0xc4, 0, 31, 0, 0, 4]).Tick();
        Require(restored.Progress.World is { CameraTransition: false, Control: 0 }, "complete landing through the world command");
        Advance(restored, game => game.Progress.World!.PreviousCamera == null, 100);
        Require(restored.Progress.World!.CameraBlend == 4096, "finish the restored camera blend");
        MovementTests.Commands(restored, [0xc4, 0, 27, 0, 0, 4]).Tick();
        Require(!restored.Progress.World.MapPointerVisible, "script hides the map pointer");

        static Vector3 Probe(Ff9Session scene)
        {
            MovementTests.Commands(scene, [0xc4, 0, 28, 0, 0, 4]).Tick();
            IEventHost host = scene;
            return new Vector3(host.ReadSystem(195), host.ReadSystem(196), host.ReadSystem(197));
        }
    }

    private static void TestScenery(Ff9Resources resources)
    {
        WorldResources world = resources.LoadWorld();
        Require(world.Scenery(world.Block(19, 3)) is [{ Material.Name: "quicksand_mat" }], "northern quicksand");
        IReadOnlyList<WorldScenery> dunes = world.Scenery(world.Block(19, 4));
        Require(dunes.Count == 3 && dunes[0].Mesh == dunes[1].Mesh && dunes[2].Offset == new Vector3(28, 1.18f, -4), "three instances of quicksand");
        Require(dunes[0].Material.OffsetAt(50).Y > dunes[0].Material.OffsetAt(0).Y, "quicksand scroll");
        Require(world.Scenery(world.Block(14, 6)).Count == 0 && world.Scenery(world.Block(5, 16)) is [{ ReplaceObject: true }], "first disc object variants");
        WorldResources final = resources.LoadWorld(9002, 4, 11100);
        Require(final.Scenery(final.Block(14, 6)) is [{ ReplaceObject: true }, { ReplaceObject: false }], "final disc object and tree");
        Require(world.Scenery(world.Block(3, 9)).Count == 0, "inactive water shrine");
        WorldResources raised = resources.LoadWorld(9002, 1, 10600);
        Require(raised.Scenery(raised.Block(3, 9)) is [{ Material.Name: "WaterShrine_mat" } shrine] && shrine.Mesh.Vertices.All(point => point.Length() < 15), "active water shrine and local origin");
        Require(world.Block(5, 16).FirstForm.All(layer => layer.Normals.Length == layer.Vertices.Length), "stream normals");
        WorldMaterial sand = dunes[0].Material;
        WorldMaterial water = raised.Scenery(raised.Block(3, 9))[0].Material;
        Require(sand.Detail?.Name == "SeamlessRock" && ReferenceEquals(sand, dunes[2].Material), "all quicksand parts share the rock detail and phase");
        TestMaterialScroll(sand, 4171.49f);
        TestMaterialScroll(water, 3866.8452f);

        static void TestMaterialScroll(WorldMaterial material, float initial)
        {
            Require(material.OffsetAt(WorldResources.StartupFrames).Y == initial, "installed main texture offset");
            float expected = initial;
            for (int tick = 1; tick <= 36000; tick++)
            {
                expected += 0.007f;
                if (tick is 1 or 143 or 5000 or 36000)
                {
                    Require(material.OffsetAt(WorldResources.StartupFrames + tick).Y == expected, $"unwrapped {material.Name} offset at {tick}");
                }
            }
            Require(material.OffsetAt(WorldResources.StartupFrames + 1).Y == initial + 0.007f, "material offset after rewind");
        }
    }
}
