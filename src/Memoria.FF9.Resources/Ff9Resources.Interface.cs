using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private UnityAssetSet? uiFiles;
    private readonly Dictionary<string, (UnityArchive File, UnityObject Component)> atlases = new(StringComparer.Ordinal);

    public UnityUiAtlas ReadUiAtlas(string name)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (uiFiles == null)
        {
            UnityManagedTypes types = UnityManagedTypes.Read(Directory.EnumerateFiles(Path.Combine(data, "Managed"), "*.dll"));
            uiFiles = new UnityAssetSet(types, data);
            foreach (string path in Directory.EnumerateFiles(data, "sharedassets*.assets").Order(StringComparer.Ordinal))
            {
                UnityArchive file = uiFiles.Open(path);
                foreach (UnityObject item in file.Objects.Values)
                {
                    if (item.ClassId != 1)
                    {
                        continue;
                    }
                    UnityGameObject owner = file.ReadGameObject(item);
                    if (!owner.Name.EndsWith(" Atlas", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    foreach (UnityComponent reference in owner.Components)
                    {
                        if (reference.ClassId != 114)
                        {
                            continue;
                        }
                        (UnityArchive source, UnityObject component) = uiFiles.Resolve(file, reference.Object);
                        UnityMonoBehaviour behaviour = source.ReadMonoBehaviour(component);
                        (UnityArchive scripts, UnityObject script) = uiFiles.Resolve(source, behaviour.Script);
                        if (scripts.ReadMonoScript(script).ClassName == "UIAtlas")
                        {
                            atlases.Add(owner.Name, (source, component));
                        }
                    }
                }
            }
        }
        if (!atlases.TryGetValue(name, out var atlas))
        {
            throw new FileNotFoundException($"No installed interface atlas named {name}.");
        }
        return UnityUiAtlas.Read(uiFiles, atlas.File, atlas.Component);
    }
}
