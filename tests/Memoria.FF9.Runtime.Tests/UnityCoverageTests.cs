using System.Buffers.Binary;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private static void TestTypeTrees()
    {
        string path = Path.GetTempFileName();
        try
        {
            byte[] binary = BuildBundle(withTrees: true);
            File.WriteAllBytes(path, binary);
            using (UnityAssetSet set = new())
            {
                UnityArchive archive = set.Open(path);
                Require(archive.Bundle?.FileName == "sample" && archive.FormatVersion == 15 && archive.TargetPlatform == 5 && archive.HasTypeTrees, "bundle revision and platform");
                UnityObject text = archive.Objects[TextId];
                UnityField tree = set.ReadTree(archive, text);
                Require(tree.Node.Type == "TextAsset" && tree["m_Name"].String() == "odd", "built-in and local type names");
                Require(tree["m_Script"].ByteArray().Span.SequenceEqual(archive.ReadTextAsset(text)), "type-tree binary array alignment");
                Require(tree["m_PathName"].String().Length == 0, "empty trailing field");
                set.ValidateTree(archive, text);
                Require(set.Resolve(archive, new UnityReference(0, TextId)).Asset == text, "signed local path ID");
                Expect<InvalidDataException>(() => set.Resolve(archive, new UnityReference(1, TextId)));
                Expect<InvalidDataException>(() => set.Resolve(archive, default));
                byte[] damaged = archive.ReadObject(text);
                BinaryPrimitives.WriteInt32LittleEndian(damaged.AsSpan(8), -1);
                Expect<InvalidDataException>(() => UnityField.Parse(damaged, tree.Node));
                Expect<InvalidDataException>(() => UnityField.Parse([.. archive.ReadObject(text), 0], tree.Node));
            }

            // An unterminated local type name cannot read into the next table.
            int label = binary.AsSpan().IndexOf("m_PathName\0"u8);
            Require(label >= 0, "local field label fixture");
            binary[label + "m_PathName".Length] = 1;
            File.WriteAllBytes(path, binary);
            Expect<InvalidDataException>(() => UnityArchive.Open(path).Dispose());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void WriteTree(BinaryWriter writer, int classId)
    {
        const uint common = 0x80000000;
        uint index = 0;
        if (classId != UnityObject.TextAsset)
        {
            writer.Write(1);
            writer.Write(0);
            Node(0, common + 106, common + 55, 0);
            return;
        }

        ReadOnlySpan<byte> labels = "m_PathName\0"u8;
        writer.Write(13);
        writer.Write(labels.Length);
        Node(0, common + 847, common + 55, -1);
        foreach (uint name in new uint[] { common + 427, common + 490, 0 })
        {
            Node(1, common + 840, name, -1);
            Node(2, common + 49, common + 49, -1, true);
            Node(3, common + 222, common + 795, 4);
            Node(3, common + 81, common + 106, 1);
        }
        writer.Write(labels);

        void Node(byte depth, uint type, uint name, int size, bool array = false)
        {
            writer.Write((ushort)1);
            writer.Write(depth);
            writer.Write(array);
            writer.Write(type);
            writer.Write(name);
            writer.Write(size);
            writer.Write(index++);
            writer.Write(array ? 0x4000 : 0);
        }
    }

    private static void TestInstalledLayouts(string root)
    {
        string[] bundles = Directory.GetFiles(Path.Combine(root, "StreamingAssets"), "p0data*.bin");
        string[] players = ["x64", "x86"];
        bool checkedPlayer = false;
        foreach (string architecture in players)
        {
            string data = Path.Combine(root, architecture, "FF9_Data");
            if (!File.Exists(Path.Combine(data, "mainData")))
            {
                continue;
            }

            UnityManagedTypes managed = UnityManagedTypes.Read(Directory.EnumerateFiles(Path.Combine(data, "Managed"), "*.dll"));
            using UnityAssetSet set = new(managed, data);
            List<UnityArchive> files = [];
            foreach (string bundle in bundles)
            {
                UnityArchive archive = set.Open(bundle);
                Require(archive.HasTypeTrees && archive.Bundle?.EngineVersion == archive.UnityVersion, "bundle type trees and player version");
                files.Add(archive);
            }

            string[] names = ["mainData", "resources.assets", "Resources/unity default resources", "Resources/unity_builtin_extra"];
            files.AddRange(names.Select(name => set.Open(Path.Combine(data, name))));
            files.AddRange(Directory.GetFiles(data, "sharedassets*.assets").Select(set.Open));
            files.AddRange(Directory.GetFiles(data, "level*").Where(path => int.TryParse(Path.GetFileName(path).AsSpan(5), out _)).Select(set.Open));
            UnityArchive main = files.Single(file => Path.GetFileName(file.SourcePath) == "mainData");
            Require(main.Objects.Values.Where(UnityArchive.IsProjectManager).Select(o => o.ClassId).Distinct().Count() == 20, "installed project managers");
            HashSet<int> classes = [];
            HashSet<int> formats = [];
            Dictionary<(UnityArchive, long), CheckedShader> shaders = [];
            foreach (UnityArchive file in files)
            {
                Require(file.FormatVersion == 15 && file.UnityVersion.StartsWith("5.2.", StringComparison.Ordinal), "installed Unity version");
                foreach (UnityObject asset in file.Objects.Values)
                {
                    try
                    {
                        bool first = classes.Add(asset.ClassId);
                        CheckObject(set, file, asset, first, formats, shaders);
                    }
                    catch (Exception exception)
                    {
                        throw new InvalidDataException($"Unity object {Path.GetFileName(file.SourcePath)} {asset.PathId}, class {asset.ClassId}.", exception);
                    }
                }
                CheckModelRoots(set, file);
            }

            Require(classes.SetEquals([
                1, 4, 5, 11, 13, 19, 20, 21, 23, 28, 30, 33, 43, 47, 48, 49, 54, 55, 64, 65, 74, 78, 81, 82, 84, 89, 92, 94, 98,
                102, 104, 108, 109, 111, 114, 115, 116, 124, 126, 128, 129, 132, 136, 137, 141, 142, 147, 149, 150, 155, 157,
                212, 213, 222, 223, 224, 258, 292, 300, 301, 303
            ]), "installed Unity class inventory");
            Require(formats.SetEquals([1, 2, 3, 4, 5, 7, 10, 12]), "installed texture formats");
            TestLinkedModels(set, root);
            checkedPlayer = true;
        }
        Require(checkedPlayer, "installed player files");
    }

    private static void TestLinkedModels(UnityAssetSet set, string root)
    {
        UnityArchive movie = set.Open(Path.Combine(root, "StreamingAssets", "p0data7.bin"));
        UnityModel screen = UnityModel.Read(set, movie, movie.Assets["assets/resources/commonasset/mbgdata/mbg.prefab"]);
        Require(screen.Meshes.Count > 0 && screen.Renderers.SelectMany(r => r.Materials).Any(m => !m.IsAssigned), "external mesh and unassigned material slot");
        UnityArchive world = set.Open(Path.Combine(root, "StreamingAssets", "p0data3.bin"));
        UnityModel tile = UnityModel.Read(set, world, world.Assets["assets/resources/worldmap/prefabs/worlddisc1/r1/block[7][1].prefab"]);
        Require(tile.Renderers.SelectMany(r => r.Materials).Any(m => m.RenderTargets.Count > 0), "render target property");

        UnityArchive actors = set.Open(Path.Combine(root, "StreamingAssets", "p0data4.bin"));
        UnityModel actor = UnityModel.Read(set, actors, actors.Assets["assets/resources/models/2/98/98.fbx"]);
        foreach (UnityModelPart part in actor.Pose())
        {
            Require(part.Normals.Length == part.Vertices.Length && part.Normals.All(n => float.IsFinite(n.LengthSquared())), "posed vertex normals");
            Require(part.Material?.Layers["_MainTex"] == part.Texture && part.Material?.Properties != null, "posed material binding");
        }
    }

    private sealed record CheckedShader(UnityShaderLayout Layout, UnityShaderVariants? FirstPass);

    private static void CheckObject(UnityAssetSet set, UnityArchive file, UnityObject asset, bool first, HashSet<int> formats, Dictionary<(UnityArchive, long), CheckedShader> shaders)
    {
        if (asset.ClassId is 28 or 43 or 48 or 49 or 74)
        {
            // Validate bulk data without materializing every byte or every animation key in a test run.
            set.ValidateTree(file, asset);
        }
        else
        {
            UnityField tree = set.ReadTree(file, asset);
            CheckPointers(set, file, tree);
            CheckSceneComponent(file, asset, tree);
            if (first)
            {
                CheckPlayerLayout(file, asset, tree);
            }
        }

        switch (asset.ClassId)
        {
            case 1:
                UnityGameObject owner = file.ReadGameObject(asset);
                Require(owner.Components.Count > 0 && owner.Components.All(c => set.Resolve(file, c.Object).Asset.ClassId == c.ClassId), "GameObject component types");
                break;
            case 4:
            case 224:
                Require((file.ReadTransform(asset).Rect != null) == (asset.ClassId == 224), "Transform kind");
                break;
            case 20:
                UnityCamera camera = file.ReadCamera(asset);
                Require(camera.Far > camera.Near && set.Resolve(file, camera.Owner).Asset.ClassId == 1, "camera planes and owner");
                break;
            case 21:
                UnityMaterial material = file.ReadMaterial(asset);
                if (!material.Shader.IsNull)
                {
                    (UnityArchive source, UnityObject program) = set.Resolve(file, material.Shader);
                    Require(program.ClassId == 48, "material shader reference");
                    if (!shaders.TryGetValue((source, program.PathId), out CheckedShader? compiled))
                    {
                        UnityShaderLayout parsed = UnityShaderLayout.Read(source.ReadShader(program));
                        compiled = new CheckedShader(parsed, parsed.SubShaders.Count == 0 ? null : new UnityShaderVariants(parsed.SubShaders[0].Passes[0], "d3d9"));
                        shaders.Add((source, program.PathId), compiled);
                    }
                    UnityShaderLayout layout = compiled.Layout;
                    if (compiled.FirstPass != null)
                    {
                        // Explicit forward-lighting profile for a format check. Actual scene keywords are chosen by the renderer.
                        UnityShaderStages stages = compiled.FirstPass.Select(material, ["DIRECTIONAL", "SHADOWS_OFF", "LIGHTMAP_OFF", "DIRLIGHTMAP_OFF", "DYNAMICLIGHTMAP_OFF", "SOFTPARTICLES_OFF", "DUMMY"]);
                        Require(stages.Vertex.Source.Stage == "vp" && stages.Fragment.Source.Stage == "fp", "material program stages");
                    }
                    Require(layout.BindProperties(material).Count == layout.Properties.Count, "declared shader material values");
                    UnityShaderPass state = layout.SubShaders.Count == 0 ? UnityShaderLayout.FirstPass(set, source, program) : layout.SubShaders[0].Passes[0].State;
                    UnityShaderPass resolved = state.Resolve(material, layout.Properties);
                    Require(resolved.QueueIndex >= 0 && !resolved.Blend.Contains('[') && resolved.DepthWrite is "On" or "Off", "installed material render state");
                }
                break;
            case 23:
            case 137:
            case 212:
                UnityRenderer renderer = file.ReadRenderer(asset);
                Require(set.Resolve(file, renderer.Settings.Owner).Asset.ClassId == 1, "renderer owner");
                Require(renderer switch
                {
                    UnityMeshRenderer mesh => mesh.AdditionalVertexStreams.IsNull,
                    UnitySpriteRenderer spriteRenderer => spriteRenderer.Sprite.IsNull || set.Resolve(file, spriteRenderer.Sprite).Asset.ClassId == 213,
                    UnitySkinnedRenderer skin => skin.BlendShapeWeights.Count == 0 && !skin.RootBone.IsNull && set.Resolve(file, skin.RootBone).Asset.ClassId == 4,
                    _ => false
                }, "installed renderer payload");
                break;
            case 28:
                UnityTexture2D texture = file.ReadTexture2D(asset);
                if (texture.IsEmpty)
                {
                    Require(texture.DecodeRgba32().Length == 0, "runtime-created empty texture");
                }
                else if (formats.Add(texture.Format))
                {
                    Require(texture.DecodeRgba32().Length == texture.Width * texture.Height * 4, "decoded texture size");
                }
                break;
            case 33:
                UnityMeshFilter filter = file.ReadMeshFilter(asset);
                Require(set.Resolve(file, filter.Owner).Asset.ClassId == 1 && (filter.Mesh.IsNull || set.Resolve(file, filter.Mesh).Asset.ClassId == 43), "mesh filter links");
                break;
            case 43:
                UnityMesh geometry = UnityMesh.Read(file, asset);
                Require(geometry.Vertices.Length > 0 && geometry.Ranges.Count == geometry.Submeshes.Count && geometry.BoneNameHashes.Count == geometry.BindPoses.Count, "installed mesh geometry and bone names");
                break;
            case 48:
                UnityShader shader = file.ReadShader(asset);
                Require(shader.DeclaredName == file.ReadShaderName(asset), "ShaderLab declaration and fast name lookup");
                CheckShader(set, file, asset, shader);
                foreach (UnityReference dependency in shader.Dependencies)
                {
                    if (!dependency.IsNull)
                    {
                        set.Resolve(file, dependency);
                    }
                }
                break;
            case 49:
                UnityTextAssetInfo text = file.ReadTextAssetInfo(asset);
                Require(text.Length <= asset.Size - 12 && text.Name == file.ReadName(asset), "binary TextAsset bounds and identity");
                break;
            case 74:
                UnityAnimationClip clip = UnityAnimationClip.Read(file, asset);
                Require(clip.FrameCount > 0 && clip.Curves.All(c => c.PreInfinity == 2 && c.PostInfinity == 2), "installed transform clip");
                Require(clip.Motion.Indices.Count == 155 && clip.Motion.DeltaPose.Goals.Count == 4 && clip.Motion.Options.KeepOriginalPositionY &&
                    clip.Bindings.Count == 0 && clip.ObjectMapping.Count == 0 && clip.Events.Count == 0, "legacy animation trailer");
                break;
            case 84:
                Require(file.ReadRenderTexture(asset).Width > 0, "render texture size");
                break;
            case 89:
                UnityCubemap cube = file.ReadCubemap(asset);
                Require(cube.Faces.Count == 6 && cube.Faces.All(face => face.DecodeRgba32().Length == face.Width * face.Height * 4), "cubemap faces");
                break;
            case 104:
                UnityRenderSettings settings = file.ReadRenderSettings(asset);
                Require(settings.AmbientProbe.Coefficients.Count == 27 && settings.AmbientProbeInGamma.Coefficients.Count == 27, "linear and gamma ambient probes");
                break;
            case 108:
                UnityLight light = file.ReadLight(asset);
                Require(light.Intensity >= 0 && set.Resolve(file, light.Owner).Asset.ClassId == 1, "light intensity and owner");
                break;
            case 111:
                UnityAnimation animation = file.ReadAnimation(asset);
                Require(set.Resolve(file, animation.Owner).Asset.ClassId == 1, "animation owner");
                if (!animation.DefaultClip.IsNull)
                {
                    Require(animation.Clips.Contains(animation.DefaultClip) && animation.PlayAutomatically, "animation default clip in assigned list");
                }
                foreach (UnityReference assigned in animation.Clips)
                {
                    Require(assigned.IsNull || set.Resolve(file, assigned).Asset.ClassId == 74, "animation clip link");
                }
                break;
            case 114:
                UnityMonoBehaviour behaviour = file.ReadMonoBehaviour(asset);
                Require(set.Resolve(file, behaviour.Script).Asset.ClassId == 115, "scripted component link");
                break;
            case 115:
                Require(file.ReadMonoScript(asset).ClassName.Length > 0, "script type name");
                break;
            case 142:
                UnityBundleCatalog catalog = file.Containers.OfType<UnityBundleCatalog>().Single();
                Require(file.Bundle is { LevelsRequired: 1 } info && info.MinimumStreamedBytes == info.HeaderSize + info.StoredBytes &&
                    info.FileOffset == info.DirectorySize && info.StoredBytes - info.FileOffset - info.FileSize <= 1, "installed single-level bundle storage");
                Require(catalog.RuntimeCompatibility == 1 && !catalog.IsStreamedScene && catalog.BundleName.Length > 0 &&
                    catalog.Entries.All(e => e.Preloads.Span.Contains(e.Asset)), "installed bundle preload membership");
                break;
            case 147:
                UnityResourceCatalog catalogEntries = file.Containers.OfType<UnityResourceCatalog>().Single();
                Require(catalogEntries.Dependencies.Count > 0 && catalogEntries.Dependencies.Values.Any(d => d.Count > 0), "installed resource dependencies");
                break;
            case 150:
                UnityPreloadData preload = file.ReadPreloadData(asset);
                foreach (UnityReference pointer in preload.Assets.Concat(preload.Dependencies))
                {
                    set.Resolve(file, pointer);
                }
                break;
            case 157:
                UnityLightmapSettings lightmaps = file.ReadLightmapSettings(asset);
                Require(lightmaps.Mapping.Renderers.Count == 0 && lightmaps.Lightmaps.Count == 0, "empty scene lightmaps");
                break;
            case 213:
                UnitySprite sprite = file.ReadSprite(asset);
                Require(sprite.Indices.Length % 3 == 0 && sprite.PixelsPerUnit > 0, "sprite topology and pixel scale");
                break;
            case 258:
                UnityLightProbes probes = file.ReadLightProbes(asset);
                Require(probes.Tetrahedra.Count == 0 && probes.BakedCoefficients.Count == 0, "empty scene probe sets");
                break;
        }
    }

    private static void CheckPointers(UnityAssetSet set, UnityArchive file, UnityField field)
    {
        if (field.Node.Type.StartsWith("PPtr<", StringComparison.Ordinal))
        {
            UnityReference reference = field.Reference();
            if (!reference.IsNull)
            {
                set.Resolve(file, reference);
            }
            return;
        }

        if (field.Node.Children.Count == 0 || (field.Node.IsArray && field.Node.Children[1].Children.Count == 0))
        {
            return;
        }
        foreach (UnityField child in field.Node.IsArray ? field.Elements() : field.Fields())
        {
            CheckPointers(set, file, child);
        }
    }
}
