using System.Globalization;

namespace Memoria.Unity.Formats;

/// <summary>First pass of a serialized ShaderLab subshader. Retains symbolic material
/// references in render state values for the material binding stage.</summary>
public sealed record UnityShaderPass(string Queue, string Blend, string BlendOperation, string DepthTest, string DepthWrite, string Cull, string ColorMask)
{
    public int QueueIndex
    {
        get
        {
            if (int.TryParse(Queue, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                return index;
            }
            int suffix = Queue.AsSpan().IndexOfAny('+', '-');
            string group = suffix < 0 ? Queue : Queue[..suffix];
            int order = group switch
            {
                "Background" => 1000,
                "Geometry" => 2000,
                "AlphaTest" => 2450,
                "Transparent" => 3000,
                "Overlay" => 4000,
                _ => throw new NotSupportedException($"Unsupported ShaderLab queue {Queue}.")
            };
            return suffix < 0 ? order : checked(order + int.Parse(Queue.AsSpan(suffix), CultureInfo.InvariantCulture));
        }
    }

    public static UnityShaderPass Read(UnityShader shader)
    {
        UnityShaderLayout layout = UnityShaderLayout.Read(shader);
        if (layout.SubShaders.Count == 0)
        {
            throw new NotSupportedException($"Shader {layout.Name} requires linked fallback '{layout.Fallback}'.");
        }
        return layout.SubShaders[0].Passes[0].State;
    }

    /// <summary>Apply a material's queue and numeric state overrides. Unbound global references remain symbolic.</summary>
    public UnityShaderPass Resolve(UnityMaterial material, IReadOnlyDictionary<string, UnityShaderProperty>? properties = null)
    {
        string blend = Blend;
        if (blend.Contains('['))
        {
            string[] groups = blend.Split(',', StringSplitOptions.TrimEntries);
            for (int i = 0; i < groups.Length; i++)
            {
                string[] factors = groups[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                for (int j = 0; j < factors.Length; j++)
                {
                    factors[j] = ResolveValue(factors[j], ["Zero", "One", "DstColor", "SrcColor", "OneMinusDstColor", "SrcAlpha", "OneMinusSrcColor", "DstAlpha", "OneMinusDstAlpha", "SrcAlphaSaturate", "OneMinusSrcAlpha"]);
                }
                groups[i] = string.Join(' ', factors);
            }
            blend = string.Join(", ", groups);
        }
        return this with
        {
            Queue = material.RenderQueue >= 0 ? material.RenderQueue.ToString(CultureInfo.InvariantCulture) : Queue,
            Blend = blend,
            BlendOperation = ResolveValue(BlendOperation, ["Add", "Sub", "RevSub", "Min", "Max"]),
            DepthWrite = ResolveValue(DepthWrite, ["Off", "On"]),
            DepthTest = ResolveValue(DepthTest, ["False", "Never", "Less", "Equal", "LEqual", "Greater", "NotEqual", "GEqual", "Always"]),
            Cull = ResolveValue(Cull, ["Off", "Front", "Back"]),
            ColorMask = ResolveValue(ColorMask, ["0", "A", "B", "BA", "G", "GA", "GB", "GBA", "R", "RA", "RB", "RBA", "RG", "RGA", "RGB", "RGBA"])
        };

        string ResolveValue(string source, ReadOnlySpan<string> values)
        {
            if (!source.StartsWith('[') || !source.EndsWith(']'))
            {
                return source;
            }
            string key = source[1..^1];
            if (!material.Floats.TryGetValue(key, out float value) && !float.TryParse(properties?.GetValueOrDefault(key)?.DefaultValue, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return source;
            }
            if ((uint)(int)value >= values.Length || value != (int)value)
            {
                throw new NotSupportedException($"Unsupported {key} value {value} on material {material.Name}.");
            }
            return values[(int)value];
        }
    }
}
