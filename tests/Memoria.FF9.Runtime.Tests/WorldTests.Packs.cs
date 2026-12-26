using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestPackedFormats()
    {
        byte[] image = new byte[4096];
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(8), 1);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(12), 1);
        Span<byte> directory = image.AsSpan(2048);
        BinaryPrimitives.WriteInt32LittleEndian(directory, 2);
        BinaryPrimitives.WriteInt32LittleEndian(directory[4..], 12);
        BinaryPrimitives.WriteInt32LittleEndian(directory[8..], 16);
        directory[16] = 45;
        Require(WorldImage.Section(image, 0).Length == 4 && WorldImage.Section(image, 1)[0] == 45, "world pack last entry");
        RejectInvalid(() => WorldImage.Section(image, 2));
        BinaryPrimitives.WriteInt32LittleEndian(directory[8..], 8);
        RejectInvalid(() => WorldImage.Section(image, 0));
        RejectInvalid(() => new WorldModelArchive(new byte[4096], false));
        RejectInvalid(() => new WorldPackedModel(new byte[16]));
        byte[] geometry = new byte[64];
        geometry[0] = 1;
        geometry[4] = 64;
        geometry[8] = 12;
        geometry[12] = 3;
        geometry[14] = 1;
        geometry[16] = 24;
        geometry[20] = 48;
        geometry[49] = 1;
        geometry[50] = 2;
        geometry[54] = 0x31;
        geometry[58] = 0x91;
        geometry[62] = 0xe4;
        WorldPackedFace face = new WorldPackedModel(geometry)[0].Face(0);
        Require(face is { B: 1, C: 2, Palette: 0x31, Page: 0x91, Terrain.Code: 0xe4 }, "packed world triangle material");
        geometry[50] = 3;
        RejectInvalid(() => new WorldPackedModel(geometry)[0].Face(0));
        geometry[20] = 64;
        RejectInvalid(() => new WorldPackedModel(geometry));

        byte[] texture = new byte[68];
        texture[0] = 16;
        texture[4] = 8;
        texture[8] = 44;
        texture[16] = 16;
        texture[18] = 1;
        texture[22] = 31;
        texture[25] = 128;
        texture[52] = 14;
        texture[60] = 1;
        texture[62] = 1;
        texture[64] = 0x21;
        WorldTexture tim = new(texture);
        Require(tim.Width == 4 && tim.Height == 1 && tim.DecodeRgba32().AsSpan().SequenceEqual(new byte[] { 248, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 0, 0, 0, 0, 0 }), "4-bit TIM nibble order, opaque black, transparent zero and padding");
        texture[60] = 2;
        RejectInvalid(() => new WorldTexture(texture));
        texture[60] = 1;
        texture[67] = 1;
        RejectInvalid(() => new WorldTexture(texture));
    }

    private static void TestPackedWorld(WorldResources world)
    {
        byte[] image = world.ReadDiscImage();
        Require(image.AsSpan().SequenceEqual(world.ReadDiscImage(mirror: true)), "mirrored world disc");
        int textures = 0;
        foreach (WorldDiscFile file in Enum.GetValues<WorldDiscFile>())
        {
            ReadOnlySpan<byte> sectors = WorldImage.File(image, file);
            byte[] copy = world.ReadDiscFile(file);
            Require(sectors.StartsWith(copy) && !sectors[copy.Length..].ContainsAnyExcept((byte)0), $"sector copy of {file}");

            if (file is WorldDiscFile.AnimatedTextures or WorldDiscFile.SystemTextures or WorldDiscFile.Navigation or WorldDiscFile.HintMap or WorldDiscFile.StaticTextures)
            {
                textures += CheckTimPack(copy);
            }
            if (file == WorldDiscFile.DynamicTextures)
            {
                WorldPack pack = new(copy);
                Require(pack.Count == 32, "dynamic texture groups");
                for (int i = 0; i < pack.Count; i++)
                {
                    textures += CheckTimPack(pack[i]);
                }
            }
        }
        Require(textures == (world.Disc == 1 ? 389 : 339), "world disc TIM images");
        WorldPack common = new(WorldImage.File(image, WorldDiscFile.CommonData));
        Require(common.Count == 67, "world common pack directory");
        WorldEncounter[] original = WorldEncounter.ReadImage(image);
        WorldEncounter[] completed = WorldEncounter.ReadImage(image, 1);
        Require(completed[0] == original[0] && completed[2].Fourth == original[2].Third && completed[2].Fourth != original[2].Fourth && completed[248] == original[248], "one-based special encounter rows and excluded row zero");
        WorldEncounter[] last = WorldEncounter.ReadImage(image, 1 << 8);
        Require(last[2] == original[2] && last[248].Fourth == original[248].Third && last[248].Fourth != original[248].Fourth, "independent ninth encounter flag");
        WorldTextureAnimations motion = world.TextureAnimations;
        Require(motion.Scrolls.Count == 8 && motion.Frames.Count == 4 && motion.Palettes.Count == 18 && motion.Frames[0].Speed == 8 && motion.Palettes[^1].Length == 102, "pixel and palette animation records");
        for (int i = 7; i <= 40; i++)
        {
            Require(FieldSps.Parse(common[i]).Frames.Length > 0, "packed world sprite");
        }
        int faces = 0;
        for (int i = 53; i <= 66; i++)
        {
            WorldPackedModel model = new(common[i]);
            for (int j = 0; j < model.PartCount; j++)
            {
                WorldModelPart part = model[j];
                for (int k = 0; k < part.FaceCount; k++)
                {
                    _ = part.Face(k);
                    faces++;
                }
            }
        }
        Require(faces == 2234, "packed world prop and open sea triangles");
        TestPackedGeometry(world);
    }

    private static void TestSpecialEncounterFlags(Ff9Resources resources)
    {
        byte[] globals = new byte[2048];
        globals[194] = 1;
        Ff9Session session = StartField(resources, 9002, 2411, globals);
        Require(session.World!.SelectEncounter(new WorldTerrain(0x0034), false, 255) == 837 && session.World.SelectEncounter(new WorldTerrain(0x3e00), false, 255) == 921, "low special encounter flags");
        session.Machine.Globals[198] = 1;
        Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
        Require(resumed.World!.SelectEncounter(new WorldTerrain(0x3e00), false, 255) == 785, "high encounter flag on world restore");
        WorldResources late = resources.LoadWorld(9002, 4, specialEncounterFlags: 1);
        Require(late.SelectEncounter(new WorldTerrain(0x0034), true, 255) == 836, "disc-four special encounter row");
    }

    private static int CheckTimPack(ReadOnlySpan<byte> data)
    {
        WorldPack pack = new(data);
        for (int i = 0; i < pack.Count; i++)
        {
            WorldTexture texture = new(pack[i]);
            byte[] rgba = texture.DecodeRgba32(texture.PaletteCount - 1);
            Require(rgba.Length == texture.Width * texture.Height * 4, "world TIM extent");
        }
        return pack.Count;
    }

    private static void TestPackedGeometry(WorldResources world)
    {
        WorldModelArchive horizontal = world.ReadModelArchive();
        WorldModelArchive vertical = world.ReadModelArchive(vertical: true);
        WorldModelIndex verticalIndex = new(world.ReadDiscFile(WorldDiscFile.VerticalIndex), vertical: true);
        int faces = 0;
        int textures = 0;
        int models = 0;
        HashSet<(ushort Code, Vector3 A, Vector3 B, Vector3 C)> triangles = [];
        for (int y = 0; y < WorldGrid.Rows; y++)
        {
            for (int x = 0; x < WorldGrid.Columns; x++)
            {
                WorldBlock block = world.Block(x, y);
                for (int form = 0; form < 2; form++)
                {
                    bool second = form != 0;
                    Require(horizontal.Index.Range(x, y, second) == world.ModelIndex.Range(x, y, second) && vertical.Index.Range(x, y, second) == verticalIndex.Range(x, y, second), "standalone HED and NWP directories");
                    ReadOnlySpan<byte> geometry = horizontal.Geometry(x, y, second);
                    ReadOnlySpan<byte> images = horizontal.Textures(x, y, second);
                    Require(geometry.SequenceEqual(vertical.Geometry(x, y, second)) && images.SequenceEqual(vertical.Textures(x, y, second)), "world model traversal order");
                    Require(geometry.IsEmpty == (second ? !block.Switchable : block.IsSea), "NWP form selection");
                    if (geometry.IsEmpty)
                    {
                        continue;
                    }
                    models++;
                    if (!images.IsEmpty)
                    {
                        textures += CheckTimPack(images);
                    }

                    // The initial land forms have the same triangles as the Unity prefabs, regrouped by material.
                    triangles.Clear();
                    if (!second)
                    {
                        foreach (WorldMesh layer in block.FirstForm)
                        {
                            for (int i = 0; i < layer.Terrain.Length; i++)
                            {
                                int j = i * 3;
                                triangles.Add((layer.Terrain[i].Code, layer.Vertices[layer.Indices[j]], layer.Vertices[layer.Indices[j + 1]], layer.Vertices[layer.Indices[j + 2]]));
                            }
                        }
                    }
                    WorldPackedModel model = new(geometry);
                    Require(model.PartCount == 4, "world block cell count");
                    for (int j = 0; j < model.PartCount; j++)
                    {
                        WorldModelPart part = model[j];
                        for (int k = 0; k < part.FaceCount; k++)
                        {
                            WorldPackedFace face = part.Face(k);
                            if (!second)
                            {
                                Vector3 a = part.Origin + part.Vertex(face.A).Position;
                                Vector3 b = part.Origin + part.Vertex(face.B).Position;
                                Vector3 c = part.Origin + part.Vertex(face.C).Position;
                                Require(triangles.Contains((face.Terrain.Code, a, b, c)), "NWP triangle positions, winding and polygon codes");
                            }
                            faces++;
                        }
                    }
                }
            }
        }
        Require(models == 301 && textures == (world.Disc == 1 ? 283 : 287) && faces == (world.Disc == 1 ? 181197 : 182472), "packed model and texture coverage");
    }
}
