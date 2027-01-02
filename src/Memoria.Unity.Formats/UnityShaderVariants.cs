namespace Memoria.Unity.Formats;

public sealed record UnityShaderStages(UnityDecodedProgram Vertex, UnityDecodedProgram Fragment);

/// <summary>Exact keyword matching within a backend and pass. Runtime lighting and platform keywords are supplied by the caller.</summary>
public sealed class UnityShaderVariants
{
    private readonly Stage vertex = new();
    private readonly Stage fragment = new();

    public UnityShaderVariants(UnityShaderPassLayout pass, string backend)
    {
        UnityShaderPassLayout selected = pass with { Programs = pass.Programs.Where(p => p.Backend == backend).ToArray() };
        foreach (UnityDecodedProgram program in selected.DecodePrograms())
        {
            Stage stage = program.Source.Stage == "vp" ? vertex : fragment;
            stage.Add(program);
        }
        if (vertex.Programs.Count == 0 || fragment.Programs.Count == 0)
        {
            throw new NotSupportedException($"No complete Unity shader for backend '{backend}'.");
        }
    }

    /// <summary>Unused keywords are ignored per stage. The vertex and fragment tables may have different variants.</summary>
    public UnityShaderStages Select(UnityMaterial material, IEnumerable<string> globals)
    {
        HashSet<string> keywords = new(material.Keywords.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
        keywords.UnionWith(globals);
        return new UnityShaderStages(vertex.Select(keywords), fragment.Select(keywords));
    }

    private sealed class Stage
    {
        private readonly HashSet<string> supported = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, UnityDecodedProgram> Programs = new(StringComparer.Ordinal);

        public void Add(UnityDecodedProgram program)
        {
            IReadOnlyList<string> keywords = program.Source.Keywords;
            supported.UnionWith(keywords);
            if (!Programs.TryAdd(Key(keywords), program))
            {
                throw new InvalidDataException("Duplicate Unity shader keyword combination.");
            }
        }

        public UnityDecodedProgram Select(HashSet<string> keywords)
        {
            if (!Programs.TryGetValue(Key(keywords.Where(supported.Contains)), out UnityDecodedProgram? program))
            {
                throw new NotSupportedException("No Unity shader variant matches the selected keywords.");
            }
            return program;
        }

        private static string Key(IEnumerable<string> names)
        {
            return string.Join('\0', names.Order(StringComparer.Ordinal));
        }
    }
}
