using System.Globalization;
using System.Numerics;

namespace Memoria.Unity.Formats;

public abstract record UnityShaderValue;
public sealed record UnityShaderNumber(float Value, Vector2? Range) : UnityShaderValue;
public sealed record UnityShaderVector(Vector4 Value, bool IsColor) : UnityShaderValue;
public sealed record UnityShaderTexture(string Dimension, string DefaultName, UnityTextureBinding Binding) : UnityShaderValue;

public sealed partial record UnityShaderProperty
{
    /// <summary>Decode the declaration independently of a material. Texture defaults name built-in resources.</summary>
    public UnityShaderValue ReadDefault()
    {
        if (Type == "Float")
        {
            return new UnityShaderNumber(Number(DefaultValue), null);
        }
        if (Type.StartsWith("Range(", StringComparison.Ordinal) && Type.EndsWith(')'))
        {
            string[] limits = Type[6..^1].Split(',');
            if (limits.Length != 2)
            {
                throw Invalid();
            }
            Vector2 range = new(Number(limits[0]), Number(limits[1]));
            if (range.X > range.Y)
            {
                throw Invalid();
            }
            return new UnityShaderNumber(Number(DefaultValue), range);
        }
        if (Type is "Color" or "Vector")
        {
            if (!DefaultValue.StartsWith('(') || !DefaultValue.EndsWith(')'))
            {
                throw Invalid();
            }
            string[] fields = DefaultValue[1..^1].Split(',');
            if (fields.Length != 4)
            {
                throw Invalid();
            }
            Vector4 vector = new(Number(fields[0]), Number(fields[1]), Number(fields[2]), Number(fields[3]));
            return new UnityShaderVector(vector, Type == "Color");
        }
        if (Type is "2D" or "CUBE" or "any")
        {
            int end = DefaultValue.Length > 0 ? DefaultValue.IndexOf('"', 1) : -1;
            if (!DefaultValue.StartsWith('"') || end < 1 || DefaultValue.AsSpan(end + 1).Trim() is not ("{ }" or "{}"))
            {
                throw Invalid();
            }
            return new UnityShaderTexture(Type, DefaultValue[1..end], new UnityTextureBinding(default, Vector2.One, Vector2.Zero));
        }
        throw new NotSupportedException($"Unsupported ShaderLab property type '{Type}'.");

        static float Number(string text)
        {
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value) ? value : throw Invalid();
        }

        static InvalidDataException Invalid() => new("Malformed ShaderLab property default.");
    }
}

public sealed partial record UnityShaderLayout
{
    /// <summary>Bind the properties declared by this shader. Undeclared serialized values stay available on the material.</summary>
    public IReadOnlyDictionary<string, UnityShaderValue> BindProperties(UnityMaterial material)
    {
        Dictionary<string, UnityShaderValue> result = new(Properties.Count, StringComparer.Ordinal);
        foreach ((string name, UnityShaderProperty property) in Properties)
        {
            UnityShaderValue fallback = property.ReadDefault();
            result.Add(name, fallback switch
            {
                UnityShaderNumber number when material.Floats.TryGetValue(name, out float value) => number with { Value = value },
                UnityShaderVector vector when material.Colors.TryGetValue(name, out Vector4 value) => vector with { Value = value },
                UnityShaderTexture texture when material.Textures.TryGetValue(name, out UnityTextureBinding? binding) => texture with { Binding = binding },
                _ => fallback
            });
        }
        return result;
    }
}
