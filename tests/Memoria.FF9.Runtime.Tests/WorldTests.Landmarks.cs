using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestStormRotation()
    {
        WorldStorm storm = new();
        Require(storm.ArcHeadings.Distinct().Count() > 1, "independent initial bearings for storm arcs");
        storm.ArcHeadings[8] = 1024;
        Vector3 start = Vector3.TransformNormal(-Vector3.UnitZ, storm.ArcRotation(0, 8));
        Vector3 moved = Vector3.TransformNormal(-Vector3.UnitZ, storm.ArcRotation(256, 8));
        Require(Vector3.Distance(start, Vector3.UnitY) < 0.00001f && Vector3.Distance(moved, -Vector3.UnitZ) < 0.00001f, "a storm arc orbits the tilted local axis");
        Require(WorldStorm.ArcOpacity(175, 0) == 11 && WorldStorm.ArcOpacity(192, 0) == 0, "arc intensity truncates the signed sine before the five-bit shift");
    }

    private static void CheckStormRestore(Ff9Resources resources, Ff9Session session)
    {
        JsonNode data = JsonNode.Parse(session.Capture())!;
        JsonObject storm = data["Progress"]!["World"]!["Storm"]!.AsObject();
        storm.Remove("ArcHeadings");
        Ff9Session older = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(data));
        WorldState world = older.Progress.World!;
        Require(world.Storm!.ArcHeadings.Distinct().Count() > 1 && world.AmbientRandom.State == session.Progress.World!.AmbientRandom.State && older.Progress.Random.State == session.Progress.Random.State, "older storms restore their orbits without drawing from either saved random stream");
        Ff9Session restored = Ff9Session.Restore(resources, older.Capture());
        int next = older.State.Frame + 1;
        Advance(older, game => game.State.Frame >= next, 2);
        Advance(restored, game => game.State.Frame >= next, 2);
        Require(older.Capture().AsSpan().SequenceEqual(restored.Capture()), "restored orbits continue on the next tick");
        world.Storm.ArcHeadings[4] = 4096;
        RejectInvalid(() => Ff9Session.Restore(resources, older.Capture()));
    }

    private static void TestLandmarks(Ff9Resources resources)
    {
        Ff9Session session = Vehicle(resources, 3);
        WorldResources world = session.World!;
        Require(world.TwisterActive && !resources.LoadWorld(9002, 1, 4990).TwisterActive, "scenario deactivates the tornado");
        foreach (WorldEffect effect in Enum.GetValues<WorldEffect>())
        {
            WorldEffectModel model = world.EffectModel(effect);
            Require(model.Mesh.Texture != null && model.Mesh.Indices.Length >= 6 && model.Pass.QueueIndex is 2000 or 3000, $"world model and pass {effect}");
            WorldFogRange expected = effect switch
            {
                WorldEffect.Windmill or WorldEffect.Core => WorldFogRange.Scene,
                WorldEffect.Twister or WorldEffect.Spiral0 or WorldEffect.Spiral1 or WorldEffect.Spiral2 => WorldFogRange.Actor,
                _ => WorldFogRange.None
            };
            Require(model.RadialFog == expected, $"world effect radial fog {effect}");
        }
        Require(world.EffectModel(WorldEffect.Twister).Pass.Blend == "One SrcAlpha", "twister blending");
        WorldTreeOcclusion tree = world.Landmarks.Tree;
        Require(tree.Center == world.Landmarks.Core - Vector3.UnitY * 15.15f && tree.Radius == 12 && tree.FirstFrame == 10, "tree occlusion volume");
        Require(tree.Blocks.SetEquals([107, 108, 131, 132]), "tree spans four adjacent blocks");
        Require(!tree.Contains(tree.Center, 9) && tree.Contains(tree.Center, 10), "tree startup gate");
        Require(tree.Contains(tree.Center + new Vector3(WorldGrid.Width, 11, -WorldGrid.Depth), 10), "tree camera wrap");
        Require(!tree.Contains(tree.Center + Vector3.UnitX * 12, 10), "tree radius is exclusive");
        foreach (WorldResources disc in new[] { world, resources.LoadWorld(9002, 4, 11100) })
        {
            int triangles = tree.Blocks.SelectMany(i => disc.Layers(disc.Block(i % WorldGrid.Columns, i / WorldGrid.Columns))).Where(mesh => disc.Material(mesh).Name == "Object").Sum(mesh => mesh.Indices.Length / 3);
            Require(triangles == 256, "installed canopy geometry");
        }
        Require(world.Landmarks.Track(0, 9600, 1) == 95 && world.Landmarks.Track(0, 9890, 1) == 96 && world.Landmarks.Track(0, 11090, 4) == 45, "regional world music");

        FieldActor actor = session.State.Actors[session.Machine.ControlId];
        WorldSoundSource current = world.Landmarks.Sources[1];
        actor.Position = new Vector3(current.X - 5 * 256, -1200, current.Z + 15 * 256);
        Require(session.WorldPosition?.Terrain.Topography == 23, "current surface");
        float z = actor.Position.Z;
        Advance(session, game => game.State.Frame >= 11, 2);
        Require(actor.Position.Z == z + 152, "local current displacement");

        Ff9Session aircraft = Vehicle(resources, 8);
        WorldSoundSource quake = world.Landmarks.Sources[2];
        aircraft.State.Actors[aircraft.Machine.ControlId].Position = new Vector3(quake.X, -3000, quake.Z);
        Ff9Session restored = Ff9Session.Restore(resources, aircraft.Capture());
        List<FieldSound> sounds = [];
        restored.Sound += sounds.Add;
        Advance(restored, game => game.State.Frame >= 12, 4);
        Require(sounds.Contains(new FieldSound(0, 112, 0, 0, 0)) && sounds.Contains(new FieldSound(0xd000, 1364, 0, 127, 0)) && sounds.Contains(new FieldSound(0xd301, 1365, 0, 60, 63)), "restored aircraft sound and music");
        Require(sounds.Contains(new FieldSound(0xd000, 893, 2048, 127, 0)) && sounds.Contains(new FieldSound(0x9201, 894, 1024, 127, 0)), "local sound channels and volume");
        Require(restored.Progress.World!.CameraShake.LengthSquared() is > 0 and < 0.17f && restored.TryWorldCamera(out WorldCamera first) && restored.TryWorldCamera(out WorldCamera second) && first == second, "local camera shake remains stable on redraw");
        restored.State.Actors[restored.Machine.ControlId].Position += new Vector3(63 * 256, 0, 0);
        Advance(restored, game => game.State.Frame >= 13, 2);
        Require(restored.Progress.World.CameraShake == Vector3.Zero && sounds.Contains(new FieldSound(0x5100, 893, 2048, 0, 0)), "leaving the local sound region");

        Ff9Session late = Vehicle(resources, 9, 11100);
        Require(!late.World!.TwisterActive && late.Progress.World!.Storm?.Bolts.Length == 10, "final world effects");
        late.State.Actors[late.Machine.ControlId].Position = new Vector3(196745, -2500, -81969);
        Advance(late, game => game.State.Frame >= 30, 35);
        Require(late.TryWorldCamera(out WorldCamera camera) && camera.Eye.Y is > 33 and < 34, "the local camera floor does not repeat at the center of the world");
        late.State.Actors[late.Machine.ControlId].Position = new Vector3(197057, -2500, -88736);
        Advance(late, game => game.State.Frame >= 31, 2);
        Require(late.TryWorldCamera(out camera) && tree.Contains(camera.Eye, late.State.Frame), "airship camera enters the canopy while climbing");
        CheckStormRestore(resources, late);
        Ff9Session saved = Ff9Session.Restore(resources, late.Capture());
        for (int i = 0; i < 9; i++)
        {
            late.Tick();
            saved.Tick();
        }
        Require(saved.Capture().AsSpan().SequenceEqual(late.Capture()), "restored arcs and lightning");
        Require(saved.TryWorldCamera(out camera) && !tree.Contains(camera.Eye, saved.State.Frame), "restored camera climbs clear of the tree");
        late.Progress.World!.Storm!.Bolts[0].Age = 33;
        RejectInvalid(() => Ff9Session.Restore(resources, late.Capture()));
    }
}
