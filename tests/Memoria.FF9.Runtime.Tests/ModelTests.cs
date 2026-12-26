using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static class ModelTests
{
    public static void Run(string? gameRoot)
    {
        TransformCurves();
        VertexStreams();
        AnimationManifest();
        ShaderPass();
        if (gameRoot is not null)
        {
            InstalledModel(gameRoot);
            InstalledInterface(gameRoot);
        }
    }

    private static void AnimationManifest()
    {
        FieldAnimationManifest manifest = FieldAnimationManifest.Parse("animation:ANH_A,ANH_B,ANH_A\r\nGEO_A:ANH_A,ANH_A\r\nGEO_B:ANH_A,ANH_B\r\n"u8);
        Require(manifest.Clips.Count == 2 && manifest.Bindings["GEO_A"].Length == 2 && manifest.Bindings["GEO_B"][1] == "ANH_B", "Preserve model bindings and share distinct clips");
        Require(FieldAnimationManifest.Parse("animation\r\n"u8).Clips.Count == 0, "Empty field animation manifest");
        RejectInvalid(() => FieldAnimationManifest.Parse("animation:ANH_X\nGEO_A:ANH_Y"u8));
        RejectInvalid(() => FieldAnimationManifest.Parse("animation:ANH_X\nGEO_A:ANH_X\nGEO_A:ANH_X"u8));
    }

    private static void ShaderPass()
    {
        const string script = """
            Shader "Test/Transparent" {
            SubShader {
              Tags { "QUEUE"="Transparent-7" }
              Pass {
                ZWrite Off
                Blend One OneMinusSrcColor
                Cull Off
                ColorMask RGB
                Program "vp" {
                  ZWrite On
                }
              }
            }
            }
            """;
        UnityShaderPass pass = UnityShaderPass.Read(new UnityShader("", script, "", [], true));
        Require(pass.QueueIndex == 2993 && pass.DepthTest == "LEqual" && pass.DepthWrite == "Off", "first shader pass and queue offset");
        Require(pass.Cull == "Off" && pass.Blend == "One OneMinusSrcColor" && pass.ColorMask == "RGB", "shader state");
    }

    private static void InstalledInterface(string root)
    {
        using Ff9Resources resources = new(root);
        FieldAnimationBank field = resources.LoadField(100).Motions!;
        Require(field.ModelFile(222) == 397 && resources.Catalog.Geometry.Names[222] != resources.Catalog.Geometry.Names[397], "Field geometry aliases retain logical names");
        UnityAnimationClip prop = field.Read(10359);
        Require(prop.FrameCount > 0 && ReferenceEquals(prop, field.Read(10359)), "Field clip shared between timing and posing");
        Require(resources.LoadField(100).Motions!.Read(10359) != prop, "Release field clips with their field");
        UnityUiAtlas windows = resources.ReadUiAtlas("Blue Atlas");
        UnityUiSprite frame = windows.Sprites["dialog_frame_chat"];
        Require(frame.Border.Left > 0 && frame.Border.Left + frame.Border.Right < frame.Width, "dialog border slice");
        Require(frame.Padding.Left > 0 && windows.PixelSize == 1, "dialog padding and native scale");
        UnityUiAtlas general = resources.ReadUiAtlas("General Atlas");
        UnityUiSprite gauge = general.Sprites["battle_bar_atb"];
        Require(gauge.Width > gauge.Height && gauge.X + gauge.Width <= general.Texture.Width, "battle gauge rectangle");
        Require(resources.ReadUiAtlas("Face Atlas").Sprites.Count == 13, "party portrait table");
        Require(resources.Catalog.CharacterNames.Count == 20 && resources.Catalog.CharacterNames.All(name => name.Length > 0), "installed default names");
        Require(resources.Catalog.BattleModels.ArenaMaterials.Count == 25, "animated arena materials");
        UnityShaderPass sky = resources.ReadShaderPass("PSX/BattleMap_Sky");
        UnityShaderPass floor = resources.ReadShaderPass("PSX/BattleMap_Ground");
        UnityShaderPass screen = resources.ReadShaderPass("PSX/BattleMap_Plus_Abr_1");
        Require(sky.QueueIndex < floor.QueueIndex && floor.QueueIndex < screen.QueueIndex, "arena pass order");
        Require(sky.DepthTest == "False" && floor.DepthWrite == "Off" && screen.Blend == "One OneMinusSrcColor", "installed shader states");
        ArenaProfiles arena = resources.Catalog.BattleModels.Arena;
        int tracks = 0;
        int surfaces = 0;
        foreach (var group in resources.BattleIds.Select(resources.ReadBattleEnvironment).DistinctBy(value => value.Number))
        {
            surfaces += resources.ReadArenaAnimations(group).Count;
            for (int i = 0; i < group.ObjectCount; i++)
            {
                ArenaMotion motion = arena.Animation(group.Number, i);
                Require(motion.YawRate != 0 || motion.RollRate != 0 || motion.WaveRate != 0 || motion.IntervalMask > 0, "active arena motion");
                tracks++;
            }
        }
        Require(tracks == 10 && arena.Animation(112, 1).Center == new Vector3(1725, 1500, -75), "arena object origins");
        Require(surfaces == 36, "animated arena surfaces including secondary material slots");
        var paired = resources.ReadArenaAnimations(resources.ReadBattleEnvironment(297));
        Require(paired[new(-1, 0, 2)] == paired[new(-1, 2, 0)], "secondary scroll follows its primary material");
        var streams = resources.ReadArenaAnimations(resources.ReadBattleEnvironment(94));
        Require(streams[new(-1, 0, 11)].PixelOffset(15).Y == 10 && streams[new(-1, 0, 10)].PixelOffset(15).Y == 60, "the last continuous stream drives the extra surface");
        var opposed = resources.ReadArenaAnimations(resources.ReadBattleEnvironment(102));
        Require(opposed[new(-1, 0, 4)].PixelOffset(15).Y == -7 && opposed[new(-1, 0, 5)].PixelOffset(15).Y == 30, "reverse after whole-row quantization");
        var independent = resources.ReadArenaAnimations(resources.ReadBattleEnvironment(948));
        Require(independent.ContainsKey(new(-1, 0, 4)) && !independent.ContainsKey(new(-1, 2, 4)), "two slots can reference one material without sharing its motion");
        Require(arena.Animation(171, 1).Inverse && arena.Animation(171, 1).YawRate == 44, "inverse frame-clock rotation");
        Require(resources.ReadShaderPass(arena.Shader(52, -1, "Plus", 6, "_Abr_1")).Cull == "Off", "double-sided foreground");
        Require(resources.ReadShaderPass(arena.Shader(171, -1, "Minus", 0, "_Abr_1")).Blend == "SrcAlpha One", "moon blend");
        Require(resources.ReadShaderPass(arena.Shader(171, 1, "Plus", 0, "")).QueueIndex > screen.QueueIndex, "crystal queue");
        foreach (var (number, links) in resources.Catalog.BattleModels.ArenaMaterials)
        {
            Require(links.Length == resources.ReadArenaTracks(number).Length, $"arena {number} track bindings");
        }
    }

    private static void TransformCurves()
    {
        using MemoryStream data = new();
        using BinaryWriter writer = new(data);
        writer.Write(0); // Empty clip name.
        writer.Write(1); // Legacy, uncompressed.
        writer.Write(0); // Rotation curves.
        writer.Write(0); // Packed rotations.
        writer.Write(1); // One translation curve with two keys.
        writer.Write(2);
        WritePositionKey(writer, 0, 0, 4);
        WritePositionKey(writer, 2, 8, 0);
        writer.Write(0L);
        writer.Write(4);
        writer.Write("bone"u8);
        writer.Write(0); // Scales.
        writer.Write(0); // Property curves.
        writer.Write(0); // Object references.
        writer.Write(30f);
        writer.Write(new byte[32]);
        UnityTests.WriteLegacySettings(writer);

        byte[] bytes = data.ToArray();
        UnityAnimationClip clip = UnityAnimationClip.Parse(bytes);
        Require(clip.DurationSeconds == 2 && clip.SampleRate == 30 && clip.FrameCount == 61, "Inclusive clip frame count");
        UnityLocalTransform rest = new(new Vector3(3, 0, 0), Quaternion.Identity, Vector3.One);
        Require(clip.Sample("bone", 1, rest).Position.X == 5, "Hermite translation and tangent scaling");
        Require(clip.Sample("bone", 3, rest).Position.X == 8, "Last animation key");
        Require(clip.Sample("other", 1, rest) == rest, "Untargeted transform");
        RejectInvalid(() => UnityAnimationClip.Parse(bytes[..^1]));
        RejectInvalid(() => UnityAnimationClip.Parse(bytes[..48]));
    }

    private static void WritePositionKey(BinaryWriter writer, float time, float x, float outgoing)
    {
        writer.Write(time);
        writer.Write(x);
        writer.Write(new byte[20]);
        writer.Write(outgoing);
        writer.Write(0L);
    }

    private static void VertexStreams()
    {
        using MemoryStream data = new();
        using BinaryWriter writer = new(data);
        writer.Write(0); // Empty mesh name.
        writer.Write(1);
        writer.Write(0);
        writer.Write(3);
        writer.Write(0);
        writer.Write(0);
        writer.Write(3);
        writer.Write(new byte[24 + 16 + 4 + 8 + 4]); // Bounds, blend shapes, bind poses, hashes and flags.
        writer.Write(6);
        long firstIndex = data.Position;
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)2);
        writer.Write((ushort)0);
        writer.Write(0); // No skin.
        writer.Write(11);
        writer.Write(3);
        writer.Write(4);
        writer.Write(new byte[] { 0, 0, 0, 3, 0, 12, 0, 3, 0, 0, 0, 0, 1, 0, 0, 2 });
        writer.Write(104);
        for (int i = 0; i < 3; i++)
        {
            writer.Write((float)i);
            writer.Write((float)(i % 2));
            writer.Write(new byte[12]);
            writer.Write(1f);
        }

        writer.Write(new byte[8]); // Second vertex stream starts on a 16-byte boundary.
        for (int i = 0; i < 3; i++)
        {
            writer.Write(i * 0.5f);
            writer.Write(1f);
        }

        writer.Write(new byte[164]); // Empty packed vertex and index channels.
        writer.Write(1f);
        writer.Write(new byte[8]);
        writer.Write(1f);
        writer.Write(1f);
        writer.Write(0f);
        writer.Write(1);
        writer.Write(0L); // No baked collision data.
        byte[] bytes = data.ToArray();
        UnityMesh mesh = UnityMesh.Parse(bytes);
        Require(mesh.Bounds == new UnityBounds(Vector3.UnitX, new Vector3(1, 1, 0)) && mesh.UsageFlags == 1, "Local bounds and usage");
        Require(mesh.EnabledChannels == 11 && mesh.Ranges.Single() is { FirstVertex: 0, VertexCount: 3 } && mesh.Channels[3].Stream == 1, "Channel layout and submesh extent");
        RejectInvalid(() => UnityMesh.Parse([.. bytes, 0]));
        Require(mesh.Vertices[1] == new Vector3(1, 1, 0) && mesh.Normals[2] == Vector3.UnitZ, "Interleaved position and normal");
        Require(mesh.Uvs[1] == new Vector2(0.5f, 1) && mesh.Submeshes[0][2] == 2, "Aligned UV stream and indices");
        RejectInvalid(() => UnityMesh.Parse(bytes[..^1]));
        bytes[firstIndex] = 3;
        RejectInvalid(() => UnityMesh.Parse(bytes));
    }

    private static void InstalledModel(string gameRoot)
    {
        using UnityArchive models = UnityArchive.Open(Path.Combine(gameRoot, "StreamingAssets", "p0data4.bin"));
        using UnityArchive animations = UnityArchive.Open(Path.Combine(gameRoot, "StreamingAssets", "p0data5.bin"));
        UnityModel model = UnityModel.Read(models, models.Assets["assets/resources/models/2/98/98.fbx"]);
        UnityAnimationClip clip = UnityAnimationClip.Read(animations, animations.Assets["assets/resources/animations/98/10198.anim"]);
        Require(model.Nodes.Count == 33 && model.Meshes.Count == 4 && model.Textures.Count == 2, "Installed model graph");
        Require(clip.FrameCount == 38 && clip.SampleRate == 30, "Installed animation timing");
        Require(clip.Paths.All(path => model.Nodes.Any(node => node.Path == path)), "Animation paths bind to model bones");
        Matrix4x4[] rest = model.Transforms();
        IReadOnlyList<UnityModelPart> parts = model.Pose();
        Require(parts.Count == 4, "Installed skinned geometry");
        foreach (UnityModelPart part in parts)
        {
            UnityModelRenderer renderer = model.Renderers.Single(r => r.NodeIndex == part.NodeIndex);
            Require(part.Texture is not null && part.Indices.Length > 0 && part.Vertices.Length == part.Uvs.Length, "Installed material and vertex attributes");
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                Vector3 expected = Vector3.Transform(renderer.Mesh.Vertices[i], rest[part.NodeIndex]);
                Require(Vector3.Distance(expected, part.Vertices[i]) < 0.001f, "Bind poses reproduce mesh transform");
            }
        }

        foreach (UnityTexture2D texture in model.Textures)
        {
            Require(texture.DecodeRgba32().Length == 4 * texture.Width * texture.Height, "Installed model texture");
        }

        IReadOnlyList<UnityModelPart> first = model.Pose(clip);
        IReadOnlyList<UnityModelPart> middle = model.Pose(clip, clip.DurationSeconds / 2);
        Require(first.Zip(middle).Any(pair => !pair.First.Vertices.AsSpan().SequenceEqual(pair.Second.Vertices)), "Animated skin deformation");

        int root = model.FindNode("bone000");
        int joint = model.FindNode("bone013");
        Require(root >= 0 && joint >= 0 && model.FindNode("missing") < 0, "attachment nodes resolve by name");
        Matrix4x4[] anchored = model.Transforms(clip, 0, root);
        Require(anchored[root] == Matrix4x4.Identity, "a carried object's root is relative to its attachment point");
        IReadOnlyList<UnityModelPart> mounted = model.Skin(anchored);
        Matrix4x4[] initial = model.Transforms(clip);
        Require(Matrix4x4.Invert(initial[root], out Matrix4x4 inverseRoot), "invertible attachment root");
        Vector3 relative = Vector3.Transform(first[0].Vertices[0], inverseRoot);
        Require(Vector3.Distance(relative, mounted[0].Vertices[0]) < 0.001f, "skinning uses the rebased hierarchy");
        Matrix4x4[] moving = model.Transforms(clip, clip.DurationSeconds / 2);
        Require(initial[joint] != moving[joint], "attachment transform follows the carrier's animation");
        UnitySkin buffer = new(model);
        IReadOnlyList<UnityModelPart> reused = buffer.Update(initial);
        Require(reused[0].Vertices.AsSpan().SequenceEqual(first[0].Vertices), "initial shared skin");
        Require(ReferenceEquals(reused, buffer.Update(moving)), "reuse geometry without replacing the part list");
        for (int i = 0; i < reused.Count; i++)
        {
            Require(reused[i].Vertices.AsSpan().SequenceEqual(middle[i].Vertices) && reused[i].Normals.AsSpan().SequenceEqual(middle[i].Normals), "reused pose matches independent positions and normals");
            Require(reused[i].Uvs.AsSpan().SequenceEqual(first[i].Uvs) && reused[i].SecondaryUvs.AsSpan().SequenceEqual(first[i].SecondaryUvs), "stable material coordinates");
        }
        buffer.Update(new Matrix4x4[moving.Length]);
        Require(reused.All(part => part.Normals.All(normal => normal == Vector3.Zero)), "singular pose cannot retain normals from the previous actor");
        buffer.Update(initial);
        Require(reused[0].Normals.AsSpan().SequenceEqual(first[0].Normals), "first pose after singular skinning");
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

        throw new InvalidOperationException("Accepted malformed Unity model data.");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Failed model check: {description}.");
        }
    }
}
