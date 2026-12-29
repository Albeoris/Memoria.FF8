using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private UnityAssetSet? uiFiles;
    private string[]? itemNames;
    private string[]? itemHelp;
    private string[]? battleItemHelp;
    private string[]? importantItems;
    private string[]? cards;
    private string[]? cardLevelNames;
    private string[]? abilities;
    private string[]? abilityHelp;
    private string[]? support;
    private string[]? supportHelp;
    private string[]? commands;
    private string[]? commandHelp;
    private readonly Dictionary<string, (UnityArchive File, UnityObject Component)> atlases = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> ItemNames => itemNames ??= ReadMenuText("item/itm_name");
    public IReadOnlyList<string> ItemHelp => itemHelp ??= ReadMenuText("item/itm_help");
    public IReadOnlyList<string> BattleItemHelp => battleItemHelp ??= ReadMenuText("item/itm_btl");
    public IReadOnlyList<string> ImportantItemNames => importantItems ??= ReadMenuText("keyitem/imp_name");
    public IReadOnlyList<string> CardNames => cards ??= ReadMenuText("etc/minista");
    public IReadOnlyList<string> CardLevelNames => cardLevelNames ??= ReadMenuText("etc/card");
    public IReadOnlyList<string> AbilityNames => abilities ??= ReadMenuText("ability/aa_name");
    public IReadOnlyList<string> AbilityHelp => abilityHelp ??= ReadMenuText("ability/aa_help");
    public IReadOnlyList<string> SupportNames => support ??= ReadMenuText("ability/sa_name");
    public IReadOnlyList<string> SupportHelp => supportHelp ??= ReadMenuText("ability/sa_help");
    public IReadOnlyList<string> CommandNames => commands ??= ReadMenuText("command/com_name");
    public IReadOnlyList<string> CommandHelp => commandHelp ??= ReadMenuText("command/com_help");

    private string[] ReadMenuText(string bank)
    {
        UnityArchive file = Archive(Path.Combine(data, "resources.assets"));
        return FieldMessages.ReadList(ReadBytes(file, $"embeddedasset/text/{Language}/{bank}.mes"));
    }

    public static bool IsUiAtlasName(string name) => name.EndsWith(" Atlas", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_Atlas", StringComparison.OrdinalIgnoreCase);

    public UnityUiAtlas ReadUiAtlas(string name)
    {
        UnityAssetSet links = InterfaceFiles();
        if (!atlases.TryGetValue(name, out var atlas))
        {
            throw new FileNotFoundException($"No installed interface atlas named {name}.");
        }
        UnityUiAtlas basis = UnityUiAtlas.Read(links, atlas.File, atlas.Component);
        return content?.Atlas(name, basis) ?? basis;
    }

    private UnityAssetSet InterfaceFiles()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (uiFiles == null)
        {
            UnityManagedTypes types = UnityManagedTypes.Read(Directory.EnumerateFiles(Path.Combine(data, "Managed"), "*.dll"));
            uiFiles = new UnityAssetSet(types, data) { SpriteTexture = content == null ? null : content.Sprite };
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
                    if (!IsUiAtlasName(owner.Name))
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
