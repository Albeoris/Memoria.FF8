using System.Numerics;
using System.Text;

namespace Memoria.Unity.Formats;

public sealed record UnityTextureBinding(UnityReference Texture, Vector2 Scale, Vector2 Offset);
public sealed record UnityMaterial(string Name, UnityReference Shader, string Keywords, uint LightmapFlags, int RenderQueue, IReadOnlyDictionary<string, string> Tags, IReadOnlyDictionary<string, UnityTextureBinding> Textures, IReadOnlyDictionary<string, float> Floats, IReadOnlyDictionary<string, Vector4> Colors);
public sealed record UnityShader(string Name, string Script, string Path, IReadOnlyList<UnityReference> Dependencies, bool IsBaked)
{
    public string DeclaredName => ReadDeclaration(Script);

    internal static string ReadDeclaration(ReadOnlySpan<char> source)
    {
        source = source.TrimStart();
        if (!source.StartsWith("Shader", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Expected a Unity shader declaration.");
        }
        source = source[6..].TrimStart();
        int end = source.Length > 0 && source[0] == '"' ? source[1..].IndexOf('"') : -1;
        if (end <= 0)
        {
            throw new InvalidDataException("Invalid Unity shader name.");
        }
        return source.Slice(1, end).ToString();
    }
}
public sealed record UnityRenderTexture(string Name, int Width, int Height, int AntiAliasing, int DepthFormat, int ColorFormat, bool MipMap, bool GenerateMips, bool SRgb, UnityTextureSettings Settings);
public sealed record UnityCubemap(string Name, IReadOnlyList<UnityTexture2D> Faces, IReadOnlyList<UnityReference> Sources);

public sealed partial class UnityArchive
{
    public UnityMaterial ReadMaterial(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 21);
        string name = reader.AlignedString();
        UnityReference shader = reader.Pointer();
        string keywords = reader.AlignedString();
        uint lightmapFlags = (uint)reader.Int32();
        int renderQueue = reader.Int32();
        Dictionary<string, string> tags = ReadMap(8, reader.AlignedString);
        Dictionary<string, UnityTextureBinding> textures = ReadMap(32, () => new UnityTextureBinding(reader.Pointer(), reader.Point2(), reader.Point2()));
        Dictionary<string, float> floats = ReadMap(8, () => reader.Number());
        Dictionary<string, Vector4> colors = ReadMap(20, reader.Point4);
        reader.Finish();
        return new UnityMaterial(name, shader, keywords, lightmapFlags, renderQueue, tags, textures, floats, colors);

        Dictionary<string, T> ReadMap<T>(int stride, Func<T> read)
        {
            int count = reader.Count(stride);
            Dictionary<string, T> map = new(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                string key = reader.AlignedString();
                if (!map.TryAdd(key, read()))
                {
                    throw new InvalidDataException($"Duplicate property '{key}' on Unity material '{name}'.");
                }
            }
            return map;
        }
    }

    /// <summary>Reads the ShaderLab declaration. Built-in shaders often have an empty object name.</summary>
    public string ReadShaderName(UnityObject asset)
    {
        lock (gate)
        {
            UnityReader reader = OpenObject(asset, 48);
            reader.AlignedString();
            int length = reader.Count(1);
            byte[] prefix = reader.Bytes(Math.Min(length, 256));
            if (length > prefix.Length && prefix.AsSpan().Count((byte)'"') < 2)
            {
                return ReadShader(asset).DeclaredName;
            }
            return UnityShader.ReadDeclaration(Encoding.UTF8.GetString(prefix));
        }
    }

    public UnityShader ReadShader(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 48);
        UnityShader shader = new(reader.AlignedString(), reader.AlignedString(), reader.AlignedString(), reader.Pointers(), reader.Byte() != 0);
        reader.Align();
        reader.Finish();
        return shader;
    }

    public UnityRenderTexture ReadRenderTexture(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 84);
        string name = reader.AlignedString();
        int width = reader.Int32();
        int height = reader.Int32();
        int antiAliasing = reader.Int32();
        int depth = reader.Int32();
        int color = reader.Int32();
        bool mipMap = reader.Byte() != 0;
        bool generateMips = reader.Byte() != 0;
        bool sRgb = reader.Byte() != 0;
        reader.Align();
        UnityTextureSettings settings = UnityTextureSettings.Read(reader);
        reader.Finish();
        return new UnityRenderTexture(name, width, height, antiAliasing, depth, color, mipMap, generateMips, sRgb, settings);
    }

    public UnityCubemap ReadCubemap(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 89);
        string name = reader.AlignedString();
        int width = reader.Int32();
        int height = reader.Int32();
        int faceSize = reader.Int32();
        int format = reader.Int32();
        int mipCount = reader.Int32();
        bool readable = reader.Byte() != 0;
        bool readAllowed = reader.Byte() != 0;
        reader.Align();
        if (reader.Int32() != 6 || reader.Int32() != 2)
        {
            throw new InvalidDataException("Expected six 2D faces in a Unity cubemap.");
        }
        UnityTextureSettings settings = UnityTextureSettings.Read(reader);
        int lightmap = reader.Int32();
        int colorSpace = reader.Int32();
        int length = reader.Count(1);
        if (length != 6L * faceSize)
        {
            throw new InvalidDataException("Invalid Unity cubemap size.");
        }
        UnityTexture2D.Validate(width, height, format, mipCount, faceSize);
        UnityTexture2D[] faces = new UnityTexture2D[6];
        for (int i = 0; i < faces.Length; i++)
        {
            faces[i] = new UnityTexture2D(name, width, height, format, mipCount, reader.Bytes(faceSize))
            {
                IsReadable = readable,
                ReadAllowed = readAllowed,
                Settings = settings,
                LightmapFormat = lightmap,
                ColorSpace = colorSpace
            };
        }
        reader.Align();
        UnityReference[] sources = reader.Pointers();
        reader.Finish();
        return new UnityCubemap(name, faces, sources);
    }
}
