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
        int sub = shader.Script.IndexOf("SubShader", StringComparison.Ordinal);
        if (sub < 0)
        {
            throw new InvalidDataException($"Missing subshader in {shader.DeclaredName}.");
        }

        string queue = "Geometry";
        string blend = "Off";
        string operation = "Add";
        string test = "LEqual";
        string write = "On";
        string cull = "Back";
        string mask = "RGBA";
        bool pass = false;
        foreach (ReadOnlySpan<char> source in shader.Script.AsSpan(sub).EnumerateLines())
        {
            ReadOnlySpan<char> line = source.Trim();
            if (line.StartsWith("Program ", StringComparison.Ordinal) || pass && line.SequenceEqual("}"))
            {
                break;
            }
            if (line.StartsWith("Pass ", StringComparison.Ordinal))
            {
                pass = true;
            }
            int space = line.IndexOf(' ');
            if (space <= 0)
            {
                continue;
            }

            ReadOnlySpan<char> value = line[(space + 1)..].Trim();
            switch (line[..space])
            {
                case "Tags":
                    const string marker = "\"QUEUE\"=\"";
                    int start = value.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                    if (start >= 0)
                    {
                        ReadOnlySpan<char> name = value[(start + marker.Length)..];
                        int end = name.IndexOf('"');
                        if (end <= 0)
                        {
                            throw new InvalidDataException("Malformed ShaderLab queue tag.");
                        }
                        queue = name[..end].ToString();
                    }
                    break;
                case "Blend":
                    blend = value.ToString();
                    break;
                case "BlendOp":
                    operation = value.ToString();
                    break;
                case "ZTest":
                    test = value.ToString();
                    break;
                case "ZWrite":
                    write = value.ToString();
                    break;
                case "Cull":
                    cull = value.ToString();
                    break;
                case "ColorMask":
                    mask = value.ToString();
                    break;
            }
        }
        if (!pass)
        {
            throw new NotSupportedException($"Missing explicit first pass in {shader.DeclaredName}.");
        }
        return new UnityShaderPass(queue, blend, operation, test, write, cull, mask);
    }
}
