using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestSpriteOrientation()
    {
        WorldSprite sprite = new() { Id = 20, Size = 4096, Position = new Vector3(10, 20, 30) };
        Vector3 right = Vector3.Transform(Vector3.UnitX * WorldGrid.FixedPointScale, sprite.Transform());
        Require(right == sprite.Position + Vector3.UnitX, "world sprite uses world axes");
        sprite.Id = 16;
        sprite.Age = 2;
        Matrix4x4 first = sprite.Transform();
        Require(first.Translation == sprite.Position + new Vector3(0, 400f / 256, 0) && Math.Abs(first.M22) < 0.00001f, "flat rotating sprite height");
        sprite.Reverse = true;
        Require(sprite.BlendRate == 2 && first != sprite.Transform(), "alternate sprite orientation and blend mode");
        sprite.Id = 25;
        sprite.Position = new Vector3(196657f / 256, 0, -81774f / 256 - 1);
        Require(sprite.Transform().M13 == 0, "oriented emitter on the target meridian");
        sprite.Position -= Vector3.UnitX;
        Require(sprite.Transform().M13 != 0, "oriented emitter off the target meridian");
    }

    private static void TestMaterials(Dictionary<string, WorldMaterial> materials)
    {
        Require(materials.Count == 17 && materials["Terrain"] is { Shader: "WorldMap/Terrain", Detail.Width: 512 }, "world material and detail texture bindings");
        Require(materials["Object"].TextureAt(0).Width == 1024 && materials["Stream"].OffsetAt(10).Y > 0 && materials["Falls"].OffsetAt(10).Y == 0.25f, "atlas and scrolling textures");
        WorldMaterial sea = materials["Sea1"];
        foreach (string name in new[] { "Sea1", "Sea2", "Sea3", "Sea4", "Sea5", "Sea6", "Beach1", "Beach2", "River", "RiverJoint" })
        {
            Require(materials[name] is { Shader: "WorldMap/Terrain", Detail: not null } && materials[name].Properties.Floats["_DetailMinDistance"] < 1, $"water detail bindings {name}");
        }
        Require(materials["Stream"].Shader == "WorldMap/ScrollTexture" && materials["Falls"].Shader == "WorldMap/ScrollTexture", "scrolling stream and waterfall passes");
        Require(sea.TextureAt(0) == sea.TextureAt(9) && sea.TextureAt(10) != sea.TextureAt(0), "animated sea starts after world setup");
        foreach (WorldMaterial layer in new[] { sea, materials["River"], materials["RiverJoint"] })
        {
            Require(layer.TextureAt(30) == layer.TextureAt(25) && layer.TextureAt(31) != layer.TextureAt(30), "water index retains fractional rounding before frame five");
            Require(layer.TextureAt(35) != layer.TextureAt(0) && layer.TextureAt(36) == layer.TextureAt(0), "water index retains fractional rounding at its first wrap");
            Require(layer.TextureAt(37) == layer.TextureAt(0) && layer.TextureAt(10) == layer.TextureAt(41), "rewinding resets the fractional water clock");
        }
        WorldMaterial foam = materials["Sea6"];
        Require(foam.FrameCount == 4 && foam.TextureAt(8) == foam.TextureAt(5) && foam.TextureAt(9) != foam.TextureAt(5), "foam uses four of its six slots");
        Require(foam.TextureAt(int.MaxValue) == foam.TextureAt(15) && foam.TextureAt(21) == foam.TextureAt(5), "foam seek and rewind");
        WorldMaterial first = materials["Beach1"];
        WorldMaterial second = materials["Beach2"];
        Require(first.TextureAt(0).Name.EndsWith("_0", StringComparison.Ordinal) && second.TextureAt(0).Name.EndsWith("_0", StringComparison.Ordinal), "initial beach frames");
        Require(first.TextureAt(8) == first.TextureAt(0) && first.TextureAt(9) != first.TextureAt(0) && second.TextureAt(6) == second.TextureAt(0) && second.TextureAt(7) != second.TextureAt(0), "beach counter phase before period division");
        Require(first.TextureAt(33) == first.TextureAt(17) && second.TextureAt(47) == second.TextureAt(0), "beach reversal and full cycle");
        foreach (WorldMaterial material in materials.Values.Where(m => m.Name.StartsWith("Volcano", StringComparison.Ordinal)))
        {
            UnityTexture2D initial = material.TextureAt(0);
            Require(initial.Settings is { FilterMode: 1, WrapMode: 1 }, "expanded palette retains target sampling");
            Require(!initial.Data.AsSpan().SequenceEqual(material.TextureAt(3).Data) && material.TextureAt(material.FrameCount * 2) == initial, $"animated palette {material.Name}");
        }
    }

    private static void TestProfiles(Ff9Resources resources, WorldResources first)
    {
        Require(first.Controllers.Count == 12 && first.Actors.Count == 22 && first.Controllers[0] is { Speed: 112, Encounters: true }, "world motion descriptors");
        Require(first.Controllers[7] is { Kind: WorldMotionKind.Ship, Speed: 240 } && first.Controllers[8] is { Kind: WorldMotionKind.Air, Flying: true, Speed: 500 }, "ship and aircraft descriptors");
        WorldTerrain sea = new(57 << 2);
        Require(!first.Controllers[0].Supports(sea) && first.Controllers[7].Supports(sea) && first.SurfaceOffset(8, sea) == -180, "ship placement");
        Require(first.Sounds.Count == 28 && first.Sounds[20].Ids.Count == 2 && first.Sounds[39].Attributes == 0x800000, "world sound selectors");
        Require(first.Cameras.Select(0, 0, 864, 0).Height < first.Cameras.Select(0, 0, 864, 1).Height, "camera pose blend");
        Require(first.WeatherAt(new Vector3(1291, 0, -928), 4) == first.Weather[2] && first.WeatherAt(new Vector3(500, 0, -790), 4) == first.Weather[1], "regional sky and fog");
        Require(first.Shadow.Width == 64 && first.Clouds.Height == 512, "world atmosphere and shadow resources");
        Require(first.SkyDome.Vertices.Length == 643 && first.CloudDome.Vertices.Length == 1899 && first.CloudDome.Material?.Scale == new Vector2(3, 4), "installed sky and cloud mesh transforms");
        Require(first.ShadowPlane.Vertices.Length == 4 && first.ShadowPlane.Vertices.All(point => MathF.Abs(point.Y) < 0.0001f) && first.ShadowPlane.Material?.Properties?.Floats["_Alpha"] is > 0.51f and < 0.52f, "built-in shadow plane and material");
        Require(first.Weather[0].Light0.X == 1012f / 4096 && first.Weather[2].ShadowFactor == 1296f / 4096 && first.Weather[0].Ambient == new Vector3(207, 207, 247) / 255, "ambient, directional and shadow factors");
        Require(first.SpriteBank.Palettes.SetEquals(Enumerable.Range(0x3f90, 11)), "world texture bank palette directory");
        Require(first.SpritePass(1) is { QueueIndex: 3100, Blend: "One One", BlendOperation: "Add", DepthWrite: "Off" }, "installed additive world sprite shader");
        Require(first.SpritePass(2) is { QueueIndex: 3000, BlendOperation: "RevSub", DepthWrite: "Off" }, "installed subtractive world sprite shader");
        int[] unbound = [0x3c29, 0x3fc5, 0x3c29, 0x3c29, 0x3c29, 0x3c29, 0x3ca9, 0x3ca8];
        for (int id = 0; id < 40; id++)
        {
            FieldSps sprite = first.Sprite(id);
            byte[] pixels = first.SpriteTextures.DecodeRgba32(sprite.TexturePage, sprite.Palette);
            Require(sprite.Frames.Length > 0 && pixels.Length == 256 * 256 * 4, $"world sprite and palette {id}");
            bool bound = first.SpriteBank.CanDraw(sprite);
            Require(bound == (id < 32) && bound == pixels.AsSpan().ContainsAnyExcept((byte)0), $"world sprite upload {id}");
            Require(bound || sprite.Palette == unbound[id - 32], $"unbound world palette {id}");
        }
        Require(first.Emitters.Count(row => row.Group == 5 && row.Sprite == 20) == 6 && first.Emitters.Count(row => row.Group == 10 && row.Sprite == 29) == 12, "fixed world emitters");
        Require(first.Emitters.All(row => first.SpriteBank.CanDraw(first.Sprite(row.Sprite))), "all emitter tables have uploaded palettes");
        HashSet<string> colors = [];
        for (int index = 3; index <= 7; index++)
        {
            for (int mesh = 0; mesh < 3; mesh++)
            {
                UnityTexture2D texture = first.ChocoboTexture(index, mesh);
                Require(texture.Width == 64 && texture.Height == 64, "mount mesh texture");
                if (mesh == 0)
                {
                    colors.Add(Convert.ToHexString(texture.Data.AsSpan(0, 64)));
                }
            }
        }
        Require(colors.Count == 5, "distinct mount forms");

        Require(first.AlteredBlocks.Count == 0, "initial block forms");
        foreach ((int scenario, int count) in new (int, int)[] { (2990, 2), (4990, 4), (5598, 8), (6200, 11), (6990, 9), (8800, 13), (10600, 18), (10700, 13) })
        {
            WorldResources world = resources.LoadWorld(9000, 1, scenario);
            Require(world.AlteredBlocks.Count == count, $"story block forms at {scenario}");
            foreach (int blockIndex in world.AlteredBlocks)
            {
                WorldBlock block = world.Block(blockIndex % WorldGrid.Columns, blockIndex / WorldGrid.Columns);
                Require(block.Switchable && ReferenceEquals(world.Layers(block), block.SecondForm), "shared render and traversal block choice");
            }
        }
        WorldResources fourth = resources.LoadWorld(9000, 4, 11090, 0xc0);
        Require(fourth.AlteredBlocks.SetEquals([0, 352, 417, 40, 109, 134]) && fourth.WeatherAt(new Vector3(766, 0, -320), 4) == fourth.Weather[3], "fourth disc changes");
    }

    private static void TestSpriteRestore(Ff9Resources resources, byte[] ready)
    {
        Ff9Session session = Ff9Session.Restore(resources, ready);
        WorldState state = session.Progress.World!;
        state.Parameters[16] = 311341;
        state.Parameters[17] = -864;
        state.Parameters[18] = -191812;
        state.RegisterSprite(2);
        Advance(session, game => game.Progress.World!.Sprites.Any(item => item.Id == 2 && item.Age == 5), 10);
        WorldSprite sprite = state.Sprites.Single(item => item.Id == 2);
        Require(sprite.Position.Y > 864f / 256 && sprite.Scale == 8000 && sprite.Frame == 1, "world smoke motion and timing");
        Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
        for (int i = 0; i < 110; i++)
        {
            session.Tick();
            resumed.Tick();
        }
        Require(state.Sprites.Count > 0 && state.Sprites.All(item => item is { Id: 20, Ambient: true }), "fixed emitters persist after script smoke expires");
        Require(session.Capture().AsSpan().SequenceEqual(resumed.Capture()), "world sprite expiry and random state after restoration");
    }

    private static void TestControllers(Ff9Resources resources)
    {
        // Use the short alternate-character world script to isolate each controller from boarding quests.
        for (byte profile = 1; profile <= 9; profile++)
        {
            Ff9Session session = Vehicle(resources, profile);
            FieldActor actor = session.State.Actors[session.Machine.ControlId];
            actor.Position = profile == 7 ? new Vector3(1056 * 256, 180, -32 * 256) : new Vector3(1200 * 256, -1030, -759 * 256);
            Vector3 origin = actor.Position;
            for (int i = 0; i < 6; i++)
            {
                session.Tick(profile >= 6 ? new FieldInput(Ff9Session.ConfirmButton, 1, -1) : new FieldInput(0, 0, 1));
            }
            WorldState state = session.Progress.World!;
            Require(state.Moved && actor.Position.Z < origin.Z, $"travel with controller {profile}");
            if (profile is 6 or 8 or 9)
            {
                Require(state.Bank > 0 && state.VerticalSpeed > 0 && actor.Position.Y < origin.Y, "bank and climb");
            }
            if (profile == 7)
            {
                Require(actor.Position.Y == 180 && state.ForwardSpeed > 0 && state.VerticalSpeed == 0, "ship waterline");
            }

            Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
            float speed = state.ForwardSpeed;
            for (int i = 0; i < 2; i++)
            {
                session.Tick();
                resumed.Tick();
            }
            Require((profile < 6 || state.ForwardSpeed < speed) && session.Capture().AsSpan().SequenceEqual(resumed.Capture()), "vehicle inertia after restore");
        }
    }
}
