using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

/// <summary>Localized text from one installation's KERNEL2 archive.</summary>
public sealed class Ff7KernelTextCatalog
{
    private readonly IReadOnlyList<ReadOnlyMemory<byte>> sections;
    private readonly Lazy<IReadOnlyList<string>>[] localized;
    private readonly bool japanese;
    private readonly IFf7TextLocalizer? localizer;
    private readonly Lazy<Ff7KernelTextResources> items;
    private readonly Lazy<Ff7BattleCommandResources> battleCommands;
    private readonly Lazy<Ff7BattleSystemMessages> battleSystemMessages;
    private readonly Lazy<IReadOnlyList<string>> spellNames;
    private readonly Lazy<IReadOnlyList<string>> limitAbilityNames;
    private readonly Lazy<IReadOnlyList<string>> materiaNames;
    private readonly Lazy<IReadOnlyList<string>> materiaDescriptions;

    internal Ff7KernelTextCatalog(string path, string language = "en", IFf7TextLocalizer? localizer = null)
    {
        japanese = language == "ja";
        this.localizer = localizer;
        sections = KernelTextArchive.Read(File.ReadAllBytes(path));
        localized = Enumerable.Range(0, sections.Count).Select(section => new Lazy<IReadOnlyList<string>>(() =>
        {
            IReadOnlyList<string> native = Ff7GameTextExport.ReadKernelSection(sections[section].Span, japanese);
            return Array.AsReadOnly(native.Select((value, index) => localizer?.Find(Ff7TextKeys.Kernel(section, index)) ?? value).ToArray());
        })).ToArray();
        items = new(ReadItems);
        battleCommands = new(() => Ff7BattleCommandResources.Read(sections[8].Span, japanese, localizer));
        battleSystemMessages = new(() => Ff7BattleSystemMessages.Read(sections[16].Span, Items.ItemNames, japanese, localizer));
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

    /// <summary>Returns the entire section, including battle parameter and color markers.</summary>
    public IReadOnlyList<string> ReadSection(int section) => localized[section].Value;

    private IReadOnlyList<string> ReadPlain(int section, int count)
    {
        IReadOnlyList<string> native = KernelTextArchive.ReadPlainStrings(sections[section].Span, count, japanese: japanese);
        return LocalizePlain(native, section, localizer);
    }

    internal static IReadOnlyList<string> LocalizePlain(IReadOnlyList<string> native, int section, IFf7TextLocalizer? localizer)
    {
        if (localizer is null)
        {
            return native;
        }
        return Array.AsReadOnly(native.Select((value, index) => localizer.Find(Ff7TextKeys.Kernel(section, index)) is { } translated ? Ff7BattleText.Plain(translated) : value).ToArray());
    }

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
