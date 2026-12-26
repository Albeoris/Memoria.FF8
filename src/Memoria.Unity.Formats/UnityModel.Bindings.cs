using System.Numerics;

namespace Memoria.Unity.Formats;

public sealed partial class UnityModel
{
    // Caches only live for one hierarchy load. No archive or asset set is retained by the model.
    private sealed class ModelBindings(UnityArchive archive, UnityAssetSet? assets)
    {
        private readonly Dictionary<UnityReference, UnityMesh> meshes = [];
        private readonly Dictionary<UnityReference, UnityModelMaterial> materials = [];
        private readonly Dictionary<(UnityArchive, long), UnityTexture2D> textures = [];

        public IEnumerable<UnityTexture2D> Textures => textures.Values;

        public UnityMesh Mesh(UnityReference id)
        {
            if (!meshes.TryGetValue(id, out UnityMesh? mesh))
            {
                (UnityArchive source, UnityObject asset) = archive.ResolveAsset(id, assets);
                mesh = UnityMesh.Read(source, asset);
                meshes.Add(id, mesh);
            }
            return mesh;
        }

        public UnityModelSprite Sprite(int node, UnitySpriteRenderer renderer, UnityModelMaterial[] bindings)
        {
            if (renderer.Sprite.IsNull)
            {
                return new UnityModelSprite(node, renderer, null, null, null, bindings);
            }
            (UnityArchive source, UnityObject asset) = archive.ResolveAsset(renderer.Sprite, assets);
            UnitySprite sprite = source.ReadSprite(asset);
            UnityTexture2D texture = Texture(source.ResolveAsset(sprite.Texture, assets));
            UnityTexture2D? alpha = sprite.Alpha.IsNull ? null : Texture(source.ResolveAsset(sprite.Alpha, assets));
            return new UnityModelSprite(node, renderer, sprite, texture, alpha, bindings);
        }

        public UnityModelMaterial[] Materials(IReadOnlyList<UnityReference> ids)
        {
            UnityModelMaterial[] bindings = new UnityModelMaterial[ids.Count];
            for (int i = 0; i < bindings.Length; i++)
            {
                UnityReference id = ids[i];
                if (!materials.TryGetValue(id, out UnityModelMaterial? material))
                {
                    if (id.IsNull)
                    {
                        material = new UnityModelMaterial(string.Empty, null, Vector2.One, Vector2.Zero) { IsAssigned = false };
                    }
                    else
                    {
                        (UnityArchive source, UnityObject asset) = archive.ResolveAsset(id, assets);
                        material = ReadMaterial(source, source.ReadMaterial(asset));
                    }
                    materials.Add(id, material);
                }
                bindings[i] = material;
            }
            return bindings;
        }

        private UnityTexture2D Texture((UnityArchive Source, UnityObject Image) reference)
        {
            (UnityArchive source, UnityObject image) = reference;
            if (!textures.TryGetValue((source, image.PathId), out UnityTexture2D? texture))
            {
                texture = source.ReadTexture2D(image);
                textures.Add((source, image.PathId), texture);
            }
            return texture;
        }

        private UnityModelMaterial ReadMaterial(UnityArchive source, UnityMaterial material)
        {
            string? shaderName = null;
            if (!material.Shader.IsNull && (material.Shader.FileId == 0 || assets != null))
            {
                (UnityArchive program, UnityObject shader) = source.ResolveAsset(material.Shader, assets);
                shaderName = program.ReadShaderName(shader);
            }
            Dictionary<string, UnityRenderTexture> targets = new(StringComparer.Ordinal);
            Dictionary<string, UnityTexture2D> layers = new(StringComparer.Ordinal);
            foreach ((string property, UnityTextureBinding binding) in material.Textures)
            {
                if (binding.Texture.IsNull)
                {
                    continue;
                }

                (UnityArchive file, UnityObject image) = source.ResolveAsset(binding.Texture, assets);
                if (image.ClassId == 84)
                {
                    targets.Add(property, file.ReadRenderTexture(image));
                }
                else
                {
                    layers.Add(property, Texture((file, image)));
                }
            }

            UnityTextureBinding? main = material.Textures.GetValueOrDefault("_MainTex");
            return new UnityModelMaterial(material.Name, layers.GetValueOrDefault("_MainTex"), main?.Scale ?? Vector2.One, main?.Offset ?? Vector2.Zero)
            {
                ShaderName = shaderName,
                Properties = material,
                Layers = layers,
                RenderTargets = targets
            };
        }
    }
}
