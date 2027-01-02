using System.Globalization;

namespace Memoria.Unity.Formats;

public sealed record UnityGlslVariable(string Storage, string? Precision, string Type, string Name, int Count, int? Location);

/// <summary>One stage of a combined GL program. Main retains the entry point as an unmodified source slice.</summary>
public sealed record UnityGlsl(string Profile, string Version, IReadOnlyList<string> Extensions, IReadOnlyList<string> Precision, IReadOnlyList<UnityGlslVariable> Variables, ReadOnlyMemory<char> Main) : UnityShaderCode(Profile)
{
    internal static (UnityGlsl Vertex, UnityGlsl Fragment) Read(UnityShaderProgram program)
    {
        string profile = program.Backend switch
        {
            "opengl" => "!!GLSL",
            "gles" => "!!GLES",
            "gles3" => "!!GLES3",
            "glcore" => "!!GL3x",
            _ => throw Invalid()
        };
        ReadOnlyMemory<char> source = program.Body.Trim();
        if (!source.Span.StartsWith(profile, StringComparison.Ordinal))
        {
            throw Invalid();
        }
        source = source[profile.Length..].TrimStart();
        string? common = source.Span.StartsWith("#version ", StringComparison.Ordinal) ? Line(ref source)["#version ".Length..] : null;
        UnityGlsl vertex = Stage(ref source, "VERTEX", profile, common);
        UnityGlsl fragment = Stage(ref source, "FRAGMENT", profile, common);
        if (!source.IsEmpty || vertex.Version != fragment.Version)
        {
            throw Invalid();
        }
        return (vertex, fragment);
    }

    private static UnityGlsl Stage(ref ReadOnlyMemory<char> source, string stage, string profile, string? version)
    {
        if (Line(ref source) != "#ifdef " + stage)
        {
            throw Invalid();
        }
        List<string> extensions = [];
        List<string> precision = [];
        List<UnityGlslVariable> variables = [];
        while (!source.Span.StartsWith("void main", StringComparison.Ordinal))
        {
            string line = Line(ref source);
            if (line.StartsWith("#version ", StringComparison.Ordinal) && version == null)
            {
                version = line["#version ".Length..];
            }
            else if (line.StartsWith("#extension ", StringComparison.Ordinal))
            {
                extensions.Add(line["#extension ".Length..]);
            }
            else if (line.StartsWith("precision ", StringComparison.Ordinal) && line.EndsWith(';'))
            {
                precision.Add(line["precision ".Length..^1]);
            }
            else
            {
                variables.Add(Variable(line));
            }
        }

        int end = source.Span.IndexOf("#endif", StringComparison.Ordinal);
        if (end < 0 || string.IsNullOrEmpty(version))
        {
            throw Invalid();
        }
        ReadOnlyMemory<char> main = source[..end].TrimEnd();
        int brace = main.Span.IndexOf('{');
        if (brace < 0 || main.Span[..brace].TrimEnd() is not ("void main ()" or "void main()") || !main.Span.EndsWith('}'))
        {
            throw Invalid();
        }
        int depth = 0;
        for (int i = brace; i < main.Length; i++)
        {
            if (main.Span[i] == '{')
            {
                depth++;
            }
            else if (main.Span[i] == '}' && --depth == 0 && i < main.Length - 1)
            {
                throw Invalid();
            }
        }
        if (depth != 0)
        {
            throw Invalid();
        }
        source = source[(end + "#endif".Length)..].TrimStart();
        return new UnityGlsl(profile, version, extensions, precision, variables, main);
    }

    private static UnityGlslVariable Variable(string definition)
    {
        ReadOnlySpan<char> line = definition;
        int? location = null;
        const string layout = "layout(location = ";
        if (line.StartsWith(layout, StringComparison.Ordinal))
        {
            int end = line.IndexOf(')');
            if (end <= layout.Length)
            {
                throw Invalid();
            }
            location = Number(line[layout.Length..end]);
            line = line[(end + 1)..].TrimStart();
        }
        if (!line.EndsWith(';'))
        {
            throw Invalid();
        }
        string[] words = line[..^1].ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2)
        {
            throw Invalid();
        }
        bool external = words[0] is "in" or "out" or "varying" or "uniform" or "attribute";
        int startType = external ? 1 : 0;
        bool precision = words[startType] is "highp" or "mediump" or "lowp";
        if (words.Length != startType + (precision ? 3 : 2) || !external && (location.HasValue || words[^2] is not ("float" or "bool" or "vec2" or "vec3" or "vec4" or "bvec4")))
        {
            throw Invalid();
        }
        string name = words[^1];
        int start = name.IndexOf('[');
        int count = 1;
        if (start >= 0)
        {
            if (!name.EndsWith(']') || start == 0)
            {
                throw Invalid();
            }
            count = Number(name.AsSpan(start + 1, name.Length - start - 2));
            if (count < 1)
            {
                throw Invalid();
            }
            name = name[..start];
        }
        return new UnityGlslVariable(external ? words[0] : "global", precision ? words[startType] : null, words[^2], name, count, location);
    }

    private static string Line(ref ReadOnlyMemory<char> source)
    {
        int end = source.Span.IndexOf('\n');
        if (end < 0)
        {
            throw Invalid();
        }
        string line = source.Span[..end].TrimEnd().ToString();
        source = source[(end + 1)..].TrimStart();
        return line;
    }

    private static int Number(ReadOnlySpan<char> value)
    {
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : throw Invalid();
    }

    private static InvalidDataException Invalid() => new("Malformed combined GLSL program.");
}
