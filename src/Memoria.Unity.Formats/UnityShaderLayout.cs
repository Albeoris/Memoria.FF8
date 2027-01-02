using System.Globalization;

namespace Memoria.Unity.Formats;

/// <summary>Unity 5.2 serialized ShaderLab metadata. Program bodies remain inert slices of the selected shader.</summary>
public sealed partial record UnityShaderLayout(string Name, IReadOnlyDictionary<string, UnityShaderProperty> Properties, IReadOnlyList<UnitySubShader> SubShaders, string? Fallback)
{
    public static UnityShaderLayout Read(UnityShader shader)
    {
        return new UnityShaderReader(shader).Read();
    }

    /// <summary>Resolve a shader without its own passes through its named, linked dependency.</summary>
    public static UnityShaderPass FirstPass(UnityAssetSet files, UnityArchive archive, UnityObject asset)
    {
        HashSet<(UnityArchive Archive, long Id)> visited = [];
        while (visited.Add((archive, asset.PathId)))
        {
            UnityShader shader = archive.ReadShader(asset);
            UnityShaderLayout layout = Read(shader);
            if (layout.SubShaders.Count > 0)
            {
                return layout.SubShaders[0].Passes[0].State;
            }

            (UnityArchive Archive, UnityObject Asset)? linked = null;
            foreach (UnityReference dependency in shader.Dependencies)
            {
                if (dependency.IsNull)
                {
                    continue;
                }
                (UnityArchive source, UnityObject target) = files.Resolve(archive, dependency);
                if (target.ClassId == 48 && source.ReadShaderName(target) == layout.Fallback)
                {
                    linked = (source, target);
                    break;
                }
            }
            (archive, asset) = linked ?? throw new InvalidDataException($"Missing fallback '{layout.Fallback}' for shader {layout.Name}.");
        }
        throw new InvalidDataException("Cyclic Unity shader fallback.");
    }
}

public sealed partial record UnityShaderProperty(string DisplayName, string Type, string DefaultValue, IReadOnlyList<string> Attributes);
public sealed record UnitySubShader(int Lod, IReadOnlyDictionary<string, string> Tags, IReadOnlyList<UnityShaderPassLayout> Passes);
public sealed record UnityShaderPassLayout(string? Name, int? ProgramId, UnityShaderPass State, IReadOnlyDictionary<string, string> Tags, IReadOnlyDictionary<string, string> Directives, IReadOnlyDictionary<string, string> Stencil, IReadOnlyList<UnityShaderProgram> Programs);
public sealed record UnityShaderProgram(string Stage, string Backend, IReadOnlyList<string> Keywords, IReadOnlyList<UnityShaderBinding> Bindings, ReadOnlyMemory<char> Body);
public readonly record struct UnityShaderBinding(string Kind, string Declaration);

internal sealed class UnityShaderReader(UnityShader shader)
{
    private readonly string script = shader.Script;
    private readonly string name = shader.DeclaredName;
    private int position;

    public UnityShaderLayout Read()
    {
        Dictionary<string, UnityShaderProperty> properties = new(StringComparer.Ordinal);
        List<UnitySubShader> subShaders = [];
        string? fallback = null;
        Require(Line() == $"Shader \"{name}\" {{");
        string line;
        while ((line = Line()) != "}")
        {
            switch (line)
            {
                case "Properties {":
                    while ((line = Line()) != "}")
                    {
                        ReadProperty(properties, line);
                    }
                    break;
                case "SubShader {":
                    subShaders.Add(ReadSubShader());
                    break;
                case "Fallback Off":
                    break;
                default:
                    fallback = Quoted(line, "Fallback ");
                    break;
            }
        }
        Require(script.AsSpan(position).Trim().IsEmpty && (subShaders.Count > 0 || fallback != null));
        return new UnityShaderLayout(name, properties, subShaders, fallback);
    }

    private void ReadProperty(Dictionary<string, UnityShaderProperty> properties, string line)
    {
        List<string> attributes = [];
        while (line.StartsWith('['))
        {
            int end = line.IndexOf(']');
            Require(end > 1);
            attributes.Add(line[1..end]);
            line = line[(end + 1)..].TrimStart();
        }
        int start = line.IndexOf("(\"", StringComparison.Ordinal);
        int middle = line.IndexOf("\", ", StringComparison.Ordinal);
        int value = line.IndexOf(") = ", StringComparison.Ordinal);
        Require(start > 0 && middle >= start + 2 && value > middle + 3 && value + 4 < line.Length);
        string key = line[..start].TrimEnd();
        UnityShaderProperty property = new(line[(start + 2)..middle], line[(middle + 3)..value], line[(value + 4)..], attributes);
        Require(properties.TryAdd(key, property));
    }

    private UnitySubShader ReadSubShader()
    {
        Dictionary<string, string> tags = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> states = new(StringComparer.Ordinal);
        Dictionary<string, string> stencil = new(StringComparer.Ordinal);
        List<UnityShaderPassLayout> passes = [];
        int lod = 0;
        string line;
        while ((line = Line()) != "}")
        {
            if (line == "Pass {")
            {
                passes.Add(ReadPass(new(tags, tags.Comparer), new(states), new(stencil)));
            }
            else if (line.StartsWith("LOD ", StringComparison.Ordinal))
            {
                lod = Number(line.AsSpan(4));
            }
            else
            {
                ReadState(line, tags, states, stencil);
            }
        }
        Require(passes.Count > 0);
        return new UnitySubShader(lod, tags, passes);
    }

    private UnityShaderPassLayout ReadPass(Dictionary<string, string> tags, Dictionary<string, string> states, Dictionary<string, string> stencil)
    {
        string? passName = null;
        int? programId = null;
        List<UnityShaderProgram> programs = [];
        string line;
        while ((line = Line()) != "}")
        {
            if (line.StartsWith("Program ", StringComparison.Ordinal))
            {
                string stage = Quoted(line, "Program ", " {");
                while ((line = Line()) != "}")
                {
                    if (line.StartsWith("SubProgram ", StringComparison.Ordinal))
                    {
                        programs.Add(ReadProgram(stage, Quoted(line, "SubProgram ", " {").TrimEnd()));
                    }
                }
            }
            else if (line.StartsWith("Name ", StringComparison.Ordinal))
            {
                passName = Quoted(line, "Name ");
            }
            else if (line.StartsWith("GpuProgramID ", StringComparison.Ordinal))
            {
                programId = Number(line.AsSpan("GpuProgramID ".Length));
            }
            else
            {
                ReadState(line, tags, states, stencil);
            }
        }
        UnityShaderPass state = new(
            tags.GetValueOrDefault("QUEUE", "Geometry"),
            states.GetValueOrDefault("Blend", "Off"),
            states.GetValueOrDefault("BlendOp", "Add"),
            states.GetValueOrDefault("ZTest", "LEqual"),
            states.GetValueOrDefault("ZWrite", "On"),
            states.GetValueOrDefault("Cull", "Back"),
            states.GetValueOrDefault("ColorMask", "RGBA"));
        return new UnityShaderPassLayout(passName, programId, state, tags, states, stencil, programs);
    }

    private void ReadState(string line, Dictionary<string, string> tags, Dictionary<string, string> states, Dictionary<string, string> stencil)
    {
        if (line.StartsWith("Tags ", StringComparison.Ordinal))
        {
            Require(line.StartsWith("Tags {", StringComparison.Ordinal) && line.EndsWith('}'));
            ReadOnlySpan<char> data = line.AsSpan(6, line.Length - 7).Trim();
            while (!data.IsEmpty)
            {
                string key = StringValue(ref data);
                Require(data.StartsWith('='));
                data = data[1..].TrimStart();
                tags[key] = StringValue(ref data);
            }
        }
        else if (line == "Stencil {")
        {
            while ((line = Line()) != "}")
            {
                ReadValue(stencil, line);
            }
        }
        else
        {
            ReadValue(states, line);
        }
    }

    private UnityShaderProgram ReadProgram(string stage, string backend)
    {
        List<string> keywords = [];
        List<UnityShaderBinding> bindings = [];
        ReadOnlyMemory<char> body = default;
        while (true)
        {
            SkipWhiteSpace();
            if (script[position] == '"')
            {
                int end = script.IndexOf('"', ++position);
                Require(end >= position);
                body = script.AsMemory(position, end - position);
                position = end + 1;
                Require(Line() == "}");
                break;
            }
            string line = Line();
            if (line == "}")
            {
                break;
            }
            if (line.StartsWith("Keywords {", StringComparison.Ordinal))
            {
                Require(line.EndsWith('}'));
                ReadOnlySpan<char> values = line.AsSpan(10, line.Length - 11).Trim();
                while (!values.IsEmpty)
                {
                    keywords.Add(StringValue(ref values));
                }
            }
            else
            {
                int split = line.IndexOf(' ');
                Require(split > 0);
                bindings.Add(new UnityShaderBinding(line[..split], line[(split + 1)..].TrimStart()));
            }
        }
        return new UnityShaderProgram(stage, backend, keywords, bindings, body);
    }

    private string StringValue(ref ReadOnlySpan<char> data)
    {
        Require(data.StartsWith('"'));
        int end = data[1..].IndexOf('"') + 1;
        Require(end >= 1);
        string value = data[1..end].ToString();
        data = data[(end + 1)..].TrimStart();
        return value;
    }

    private string Quoted(string line, string prefix, string suffix = "")
    {
        Require(line.StartsWith(prefix, StringComparison.Ordinal) && line.EndsWith(suffix, StringComparison.Ordinal) && line.Length > prefix.Length + suffix.Length);
        ReadOnlySpan<char> text = line.AsSpan(prefix.Length, line.Length - prefix.Length - suffix.Length);
        string value = StringValue(ref text);
        Require(text.IsEmpty);
        return value;
    }

    private void ReadValue(Dictionary<string, string> values, string line)
    {
        int split = line.IndexOf(' ');
        Require(split > 0);
        values[line[..split]] = line[(split + 1)..].TrimStart();
    }

    private int Number(ReadOnlySpan<char> text)
    {
        Require(int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result));
        return result;
    }

    private string Line()
    {
        SkipWhiteSpace();
        int start = position;
        int end = script.IndexOf('\n', start);
        position = end < 0 ? script.Length : end + 1;
        return script[start..position].TrimEnd();
    }

    private void SkipWhiteSpace()
    {
        while (position < script.Length && char.IsWhiteSpace(script[position]))
        {
            position++;
        }
        Require(position < script.Length);
    }

    private void Require(bool valid)
    {
        if (!valid)
        {
            throw new InvalidDataException($"Invalid serialized ShaderLab layout for {name} at character {position}.");
        }
    }
}
