using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private ILookup<string, UnityObject>? shaders;
    private readonly Dictionary<string, UnityShaderPass> passes = new(StringComparer.Ordinal);

    public UnityShaderPass ReadShaderPass(string name)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (passes.TryGetValue(name, out UnityShaderPass? cached))
        {
            return cached;
        }

        UnityArchive file = Archive(Path.Combine(data, "resources.assets"));
        shaders ??= file.Objects.Values.Where(item => item.ClassId == 48).ToLookup(file.ReadShaderName, StringComparer.Ordinal);
        UnityShaderPass? pass = null;
        foreach (UnityObject item in shaders[name])
        {
            UnityShaderPass candidate = UnityShaderPass.Read(file.ReadShader(item));
            if (pass != null && pass != candidate)
            {
                throw new InvalidDataException($"Ambiguous render state for Unity shader {name}.");
            }
            pass = candidate;
        }
        if (pass == null)
        {
            throw new FileNotFoundException($"Missing Unity shader {name}.");
        }
        passes.Add(name, pass);
        return pass;
    }
}
