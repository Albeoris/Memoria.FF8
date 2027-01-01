using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public static class ModCompatibility
{
    public static bool IsCompatibleWithFf7(ModFormat format) => format is ModFormat.Memoria or ModFormat.SeventhHeaven;

    public static bool IsCompatible(GameDataEdition edition, ModFormat format)
    {
        return edition is GameDataEdition.Classic or GameDataEdition.Remastered
            && format is ModFormat.Demaster or ModFormat.SeventhHeaven or ModFormat.Tonberry or ModFormat.Junction or ModFormat.Memoria;
    }
}
