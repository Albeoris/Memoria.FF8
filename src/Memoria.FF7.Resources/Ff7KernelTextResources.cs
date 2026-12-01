using System.Collections.ObjectModel;

namespace Memoria.FF7.Resources;

public sealed class Ff7KernelTextResources
{
    internal Ff7KernelTextResources(Dictionary<int, string> names, Dictionary<int, string> descriptions)
    {
        ItemNames = new ReadOnlyDictionary<int, string>(names);
        ItemDescriptions = new ReadOnlyDictionary<int, string>(descriptions);
    }

    public IReadOnlyDictionary<int, string> ItemNames { get; }
    public IReadOnlyDictionary<int, string> ItemDescriptions { get; }

    public static Ff7KernelTextResources Load(Ff7Installation installation)
    {
        RequireEnglish(installation);
        return installation.KernelText.Items;
    }

    internal static void RequireEnglish(Ff7Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        if (!StringComparer.OrdinalIgnoreCase.Equals(installation.Language, "en"))
        {
            throw new NotSupportedException("This kernel menu text profile requires the original English string tables.");
        }
    }
}
