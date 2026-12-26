using System.Buffers.Binary;
using System.Numerics;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

internal sealed record WorldPlacement(int Block, int Disc, string Path, Vector3 Offset, bool SecondForm, bool ReplaceObject);

internal sealed record WorldScrollRates(float Cloud, IReadOnlyDictionary<string, float> Materials);

internal sealed partial class WorldLiteralReader
{
    internal WorldScrollRates ScrollRates()
    {
        TypeDefinition tweak = Type("WMTweaker");
        TypeDefinition loader = Type("WMWorld");
        float cloud = Speed("CloudSpeed");
        Dictionary<string, float> materials = new(StringComparer.Ordinal);
        Add("Quicksand");
        Add("WaterShrine");
        return new WorldScrollRates(cloud, materials);

        void Add(string name)
        {
            code = Method(loader, "Load" + name + "Material");
            cursor = 0;
            Expect(Ldarg_0);
            Expect(Ldstr);
            string path = metadata.GetUserString(MetadataTokens.UserStringHandle(Word() & 0x00ffffff));
            const string prefix = "WorldMap/Materials/";
            if (!path.StartsWith(prefix, StringComparison.Ordinal) || path.Length <= prefix.Length)
            {
                throw Invalid();
            }
            materials.Add(path[prefix.Length..], Speed(name + "ScrollSpeed"));
        }

        float Speed(string property)
        {
            code = Method(tweak, "Awake");
            cursor = 0;
            Find(Call, MetadataTokens.GetToken(MethodHandle(tweak, "set_" + property)));
            cursor -= 11;
            Expect(Ldarg_0);
            return Float();
        }
    }

    /// <summary>Extract additional scenery placed after the walkable layers are registered.</summary>
    internal WorldPlacement[] Placements()
    {
        TypeDefinition block = Type("WMBlock");
        int number = Token(block, "Number");
        int form2 = MetadataTokens.GetToken(MethodHandle(block, "AddForm2Transform"));
        byte[] alternateMarker = [(byte)Callvirt, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32LittleEndian(alternateMarker.AsSpan(1), form2);
        int frameDisc = Token(world, "w_frameDisc");
        byte[] test = [(byte)Ldarg_2, (byte)Ldfld, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32LittleEndian(test.AsSpan(2), number);
        code = Type("WMWorld").GetMethods().Select(metadata.GetMethodDefinition)
            .Where(m => metadata.StringComparer.Equals(m.Name, "LoadBlock"))
            .Select(m => pe.GetMethodBody(m.RelativeVirtualAddress).GetILBytes() ?? throw Invalid())
            .Single(body => body.AsSpan().IndexOf(test) >= 0);
        List<WorldPlacement> placements = [];
        cursor = 0;
        while (cursor < code.Length)
        {
            int marker = code.AsSpan(cursor).IndexOf(test);
            if (marker < 0)
            {
                break;
            }
            cursor += marker + test.Length;
            int index = Integer();
            int end = EndOfCondition();
            int disc = 0;
            if (Next(Ldsfld))
            {
                Expect(Ldsfld);
                if (Word() != frameDisc)
                {
                    throw Invalid();
                }
                disc = Integer();
                if (EndOfCondition() != end)
                {
                    throw Invalid();
                }
            }

            string? path = null;
            bool replace = false;
            while (cursor < end)
            {
                if (Next(Ldstr) && end - cursor >= 5 && code[cursor + 4] == 0x70)
                {
                    cursor++;
                    string literal = metadata.GetUserString(MetadataTokens.UserStringHandle(Word() & 0x00ffffff));
                    if (literal == "Object")
                    {
                        replace = true;
                    }
                    else if (literal.StartsWith("WorldMap/Prefabs/Effects/", StringComparison.Ordinal) || literal.StartsWith("EmbeddedAsset/WorldMap_Local/Prefabs/", StringComparison.Ordinal))
                    {
                        path = literal.ToLowerInvariant();
                        replace = false;
                    }
                    continue;
                }

                // Position literals construct a Vector3 immediately before the transform setter.
                if (path != null && end - cursor >= 25 && Next(Ldc_r4) && code[cursor + 5] == (byte)Ldc_r4 && code[cursor + 10] == (byte)Ldc_r4 &&
                    code[cursor + 15] == (byte)Newobj && code[cursor + 20] == (byte)Callvirt)
                {
                    Vector3 offset = new(Float(), Float(), Float());
                    Take(6);
                    EntityHandle setter = MetadataTokens.EntityHandle(Word());
                    if (setter.Kind != HandleKind.MemberReference || !metadata.StringComparer.Equals(metadata.GetMemberReference((MemberReferenceHandle)setter).Name, "set_localPosition"))
                    {
                        throw Invalid();
                    }
                    bool alternate = code.AsSpan(cursor, end - cursor).IndexOf(alternateMarker) >= 0;
                    placements.Add(new WorldPlacement(index, disc, path, offset, alternate, replace));
                    continue;
                }
                cursor++;
            }
        }
        if (placements.Count != 8)
        {
            throw Invalid();
        }
        return placements.ToArray();

        int EndOfCondition()
        {
            Expect(Bne_un);
            int displacement = Word();
            return displacement >= 0 && displacement <= code.Length - cursor ? cursor + displacement : throw Invalid();
        }
    }
}

public sealed record WorldScenery(UnityModelPart Mesh, WorldMaterial Material, Vector3 Offset, bool ReplaceObject);

public sealed partial class WorldResources
{
    private readonly Dictionary<string, (UnityModelPart Mesh, WorldMaterial Material)> sceneryModels = [];
    private readonly Dictionary<int, IReadOnlyList<WorldScenery>> sceneryByBlock = [];

    public IReadOnlyList<WorldScenery> Scenery(WorldBlock block)
    {
        int index = block.Row * WorldGrid.Columns + block.Column;
        if (sceneryByBlock.TryGetValue(index, out IReadOnlyList<WorldScenery>? result))
        {
            return result;
        }

        List<WorldScenery>? parts = null;
        foreach (WorldPlacement placement in tables.Placements)
        {
            if (placement.Block != index || placement.Disc != 0 && placement.Disc != Disc || placement.SecondForm && !AlteredBlocks.Contains(index))
            {
                continue;
            }

            if (!sceneryModels.TryGetValue(placement.Path, out var model))
            {
                bool packaged = placement.Path.StartsWith("worldmap/", StringComparison.Ordinal);
                UnityArchive source = packaged ? archive : embedded;
                string path = packaged ? "assets/resources/" + placement.Path + ".prefab" : placement.Path;
                if (!source.Assets.TryGetValue(path, out UnityObject? prefab))
                {
                    throw new InvalidDataException($"Missing world scenery '{path}'.");
                }
                UnityModel resource = UnityModel.Read(source, prefab);
                IReadOnlyList<UnityModelPart> meshes = resource.Pose();
                if (meshes.Count != 1 || meshes[0].Material is not { Properties: { } properties, ShaderName: { } shader, Texture: { } texture } material)
                {
                    throw new InvalidDataException($"Invalid world scenery '{path}'.");
                }

                UnityModelPart part = meshes[0];
                Vector3 origin = resource.Nodes[0].Rest.Position;
                for (int i = 0; i < part.Vertices.Length; i++)
                {
                    part.Vertices[i] -= origin;
                }

                WorldTextureScroll? scroll = tables.ScrollRates.Materials.TryGetValue(properties.Name, out float speed)
                    ? new WorldTextureScroll(properties.Textures["_MainTex"].Offset.Y, speed)
                    : null;
                model = (part, new WorldMaterial(properties, shader, material.Layers.GetValueOrDefault("_DetailTex"), [texture], scroll: scroll));
                sceneryModels.Add(placement.Path, model);
            }
            parts ??= [];
            parts.Add(new WorldScenery(model.Mesh, model.Material, placement.Offset, placement.ReplaceObject));
        }
        result = parts == null ? Array.Empty<WorldScenery>() : parts.AsReadOnly();
        sceneryByBlock.Add(index, result);
        return result;
    }
}
