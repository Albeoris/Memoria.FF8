using System.Globalization;

namespace Memoria.Unity.Formats;

/// <summary>One stage decoded as inert data. Combined GL variants retain the bindings and keywords of each stage.</summary>
public sealed record UnityDecodedProgram(UnityShaderProgram Source, IReadOnlyList<UnityProgramBinding> Bindings, UnityShaderCode Code);

public abstract record UnityShaderCode(string Profile);

/// <summary>Index is a register for older programs and a byte offset for members of a constant buffer.
/// Count is a matrix row count, scalar component count, or buffer length in bytes for ConstBuffer.</summary>
public sealed record UnityProgramBinding(string Kind, string Name, int Index, int Count, string? Buffer = null, string? Semantic = null, int? Sampler = null)
{
    internal static IReadOnlyList<UnityProgramBinding> Read(UnityShaderProgram program)
    {
        List<UnityProgramBinding> result = [];
        Dictionary<string, int> buffers = new(StringComparer.Ordinal);
        HashSet<string> linked = new(StringComparer.Ordinal);
        string? active = null;
        foreach (UnityShaderBinding declaration in program.Bindings)
        {
            string kind = declaration.Kind;
            string[] words = declaration.Declaration.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2)
            {
                throw Invalid();
            }
            if (kind is "Bind" or "BindCB" or "ConstBuffer")
            {
                string name = ReadName(words[0], '"', '"');
                if (words.Length != 2)
                {
                    throw Invalid();
                }
                if (kind == "Bind")
                {
                    result.Add(new(kind, name, -1, 1, Semantic: words[1]));
                }
                else if (kind == "ConstBuffer")
                {
                    int size = Number(words[1]);
                    if (size == 0 || !buffers.TryAdd(name, size))
                    {
                        throw Invalid();
                    }
                    active = name;
                    result.Add(new(kind, name, -1, size));
                }
                else
                {
                    if (!buffers.ContainsKey(name) || !linked.Add(name))
                    {
                        throw Invalid();
                    }
                    result.Add(new(kind, name, Number(words[1]), 1));
                }
            }
            else
            {
                string name = ReadName(words[1], '[', ']');
                int index = Number(words[0]);
                if (kind == "SetTexture")
                {
                    if (words.Length != 4 || words[2] is not ("2D" or "3D" or "CUBE"))
                    {
                        throw Invalid();
                    }
                    result.Add(new(kind, name, index, 1, Semantic: words[2], Sampler: Number(words[3])));
                    continue;
                }

                if (kind is not ("Vector" or "VectorInt" or "Float" or "Matrix") || words.Length > 3)
                {
                    throw Invalid();
                }
                int count = words.Length == 3 ? Number(words[2]) : kind == "Float" ? 1 : 4;
                int width = kind == "Matrix" ? 16 : 4;
                if (count is < 1 or > 4 || active != null && (index % 4 != 0 || index + (long)count * width > buffers[active]))
                {
                    throw Invalid();
                }
                result.Add(new(kind, name, index, count, active));
            }
        }
        if (linked.Count != buffers.Count)
        {
            throw Invalid();
        }
        return result;
    }

    private static string ReadName(string value, char open, char close)
    {
        return value.Length > 2 && value[0] == open && value[^1] == close ? value[1..^1] : throw Invalid();
    }

    private static int Number(string value)
    {
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : throw Invalid();
    }

    private static InvalidDataException Invalid() => new("Malformed Unity shader resource binding.");
}

public static class UnityShaderPrograms
{
    /// <summary>Decode every variant of one installed pass without loading drivers or invoking shader compilers.</summary>
    public static IReadOnlyList<UnityDecodedProgram> DecodePrograms(this UnityShaderPassLayout pass)
    {
        UnityDecodedProgram[] result = new UnityDecodedProgram[pass.Programs.Count];
        Dictionary<(string Backend, string Keywords), UnityGlsl> fragments = [];
        for (int i = 0; i < result.Length; i++)
        {
            UnityShaderProgram program = pass.Programs[i];
            if (program.Stage is not ("vp" or "fp") || program.Body.IsEmpty || program.Body.Length > 16 * 1024 * 1024)
            {
                throw new InvalidDataException("Invalid Unity shader stage or body extent.");
            }
            if (program.Stage == "vp" && program.Backend is "opengl" or "gles" or "gles3" or "glcore")
            {
                (UnityGlsl vertex, UnityGlsl fragment) = UnityGlsl.Read(program);
                if (!fragments.TryAdd(Key(program), fragment))
                {
                    throw new InvalidDataException("Duplicate Unity GLSL variant.");
                }
                result[i] = new(program, UnityProgramBinding.Read(program), vertex);
            }
        }

        for (int i = 0; i < result.Length; i++)
        {
            if (result[i] != null)
            {
                continue;
            }

            UnityShaderProgram program = pass.Programs[i];
            UnityShaderCode code = program.Backend switch
            {
                "d3d9" => UnityShaderAssembly.Read(program),
                "d3d11" or "d3d11_9x" => UnityDxbc.Read(program),
                "opengl" or "gles" or "gles3" or "glcore" => fragments.Remove(Key(program), out UnityGlsl? fragment) && program.Body.Span.Trim().SequenceEqual(fragment.Profile) ? fragment : throw new InvalidDataException("Missing Unity GLSL vertex program or invalid fragment marker."),
                _ => throw new NotSupportedException($"Unsupported Unity shader backend '{program.Backend}'.")
            };
            result[i] = new(program, UnityProgramBinding.Read(program), code);
        }
        if (fragments.Count != 0)
        {
            throw new InvalidDataException("Missing Unity GLSL fragment marker.");
        }
        return result;

        static (string Backend, string Keywords) Key(UnityShaderProgram program)
        {
            return (program.Backend, string.Join('\0', program.Keywords));
        }
    }
}
