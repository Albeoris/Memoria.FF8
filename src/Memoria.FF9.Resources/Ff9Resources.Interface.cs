using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private UnityAssetSet? uiFiles;
    private string[]? itemNames;
    private string[]? itemHelp;
    private string[]? importantItems;
    private string[]? cards;
    private string[]? abilities;
    private string[]? abilityHelp;
    private string[]? support;
    private string[]? supportHelp;
    private string[]? commands;
    private readonly Dictionary<string, (UnityArchive File, UnityObject Component)> atlases = new(StringComparer.Ordinal);

    public IReadOnlyList<string> ItemNames => itemNames ??= ReadMenuText("item/itm_name");
    public IReadOnlyList<string> ItemHelp => itemHelp ??= ReadMenuText("item/itm_help");
    public IReadOnlyList<string> ImportantItemNames => importantItems ??= ReadMenuText("keyitem/imp_name");
    public IReadOnlyList<string> CardNames => cards ??= ReadMenuText("etc/minista");
    public IReadOnlyList<string> AbilityNames => abilities ??= ReadMenuText("ability/aa_name");
    public IReadOnlyList<string> AbilityHelp => abilityHelp ??= ReadMenuText("ability/aa_help");
    public IReadOnlyList<string> SupportNames => support ??= ReadMenuText("ability/sa_name");
    public IReadOnlyList<string> SupportHelp => supportHelp ??= ReadMenuText("ability/sa_help");
    public IReadOnlyList<string> CommandNames => commands ??= ReadMenuText("command/com_name");

    private string[] ReadMenuText(string bank)
    {
        UnityArchive file = Archive(Path.Combine(data, "resources.assets"));
        return FieldMessages.ReadList(ReadBytes(file, $"embeddedasset/text/{Language}/{bank}.mes"));
    }

    public UnityUiAtlas ReadUiAtlas(string name)
    {
        UnityAssetSet links = InterfaceFiles();
        if (!atlases.TryGetValue(name, out var atlas))
        {
            throw new FileNotFoundException($"No installed interface atlas named {name}.");
        }
        return UnityUiAtlas.Read(links, atlas.File, atlas.Component);
    }

    private UnityAssetSet InterfaceFiles()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (uiFiles == null)
        {
            UnityManagedTypes types = UnityManagedTypes.Read(Directory.EnumerateFiles(Path.Combine(data, "Managed"), "*.dll"));
            uiFiles = new UnityAssetSet(types, data);
            foreach (string path in Directory.EnumerateFiles(data, "sharedassets*.assets").Order(StringComparer.Ordinal).Append(Path.Combine(data, "resources.assets")))
            {
                UnityArchive file = uiFiles.Open(path);
                foreach (UnityObject item in file.Objects.Values)
                {
                    if (item.ClassId != 1)
                    {
                        continue;
                    }
                    UnityGameObject owner = file.ReadGameObject(item);
                    if (!owner.Name.EndsWith(" Atlas", StringComparison.Ordinal) && !owner.Name.EndsWith("_Atlas", StringComparison.Ordinal))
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
        return uiFiles;
    }
}
