using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

/// <summary>Localized text from one installation's KERNEL2 archive.</summary>
public sealed class Ff7KernelTextCatalog
{
    private readonly IReadOnlyList<ReadOnlyMemory<byte>> sections;
    private readonly bool japanese;
    private readonly Lazy<Ff7KernelTextResources> items;
    private readonly Lazy<Ff7BattleCommandResources> battleCommands;
    private readonly Lazy<Ff7BattleSystemMessages> battleSystemMessages;
    private readonly Lazy<IReadOnlyList<string>> spellNames;
    private readonly Lazy<IReadOnlyList<string>> limitAbilityNames;
    private readonly Lazy<IReadOnlyList<string>> materiaNames;
    private readonly Lazy<IReadOnlyList<string>> materiaDescriptions;

    internal Ff7KernelTextCatalog(string path, string language = "en")
    {
        japanese = language == "ja";
        sections = KernelTextArchive.Read(File.ReadAllBytes(path));
        items = new(ReadItems);
        battleCommands = new(() => Ff7BattleCommandResources.Read(sections[8].Span, japanese));
        battleSystemMessages = new(() => Ff7BattleSystemMessages.Read(sections[16].Span, Items.ItemNames, japanese));
        spellNames = new(() => ReadPlain(9, 128));
        limitAbilityNames = new(() => ReadPlain(9, 0xB8));
        materiaNames = new(() => ReadPlain(14, 96));
        materiaDescriptions = new(() => ReadPlain(6, 96));
    }

    public IReadOnlyList<string> SpellNames => spellNames.Value;
    public IReadOnlyList<string> LimitAbilityNames => limitAbilityNames.Value;
    public IReadOnlyList<string> MateriaNames => materiaNames.Value;
    public IReadOnlyList<string> MateriaDescriptions => materiaDescriptions.Value;
    internal Ff7KernelTextResources Items => items.Value;
    internal Ff7BattleCommandResources BattleCommands => battleCommands.Value;
    internal Ff7BattleSystemMessages BattleSystemMessages => battleSystemMessages.Value;

    private IReadOnlyList<string> ReadPlain(int section, int count) => KernelTextArchive.ReadPlainStrings(sections[section].Span, count, japanese: japanese);

    private Ff7KernelTextResources ReadItems()
    {
        Dictionary<int, string> names = new(320);
        Dictionary<int, string> descriptions = new(320);
        Add(0, 128, 10, 2);
        Add(128, 128, 11, 3);
        Add(256, 32, 12, 4);
        Add(288, 32, 13, 5);
        return new(names, descriptions);

        void Add(int first, int count, int nameSection, int descriptionSection)
        {
            IReadOnlyList<string> nativeNames = ReadPlain(nameSection, count);
            IReadOnlyList<string> nativeDescriptions = ReadPlain(descriptionSection, count);
            for (int index = 0; index < count; index++)
            {
                names.Add(first + index, nativeNames[index]);
                descriptions.Add(first + index, nativeDescriptions[index]);
            }
        }
    }
}
