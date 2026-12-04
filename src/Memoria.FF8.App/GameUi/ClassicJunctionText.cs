using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.GameUi;

public sealed partial class LiveMenuCatalog
{
    internal string? ReadClassicJunctionText(int ordinal, bool general)
    {
        var source = general ? generalMenuText : junctionMenuText;
        if (source is null || (uint)ordinal >= source.Entries.Count)
        {
            return null;
        }
        return LocalizedTable(general ? "mngrp_slot000_table000" : "mngrp_slot002_table011", ordinal, source[ordinal]);
    }
}

public sealed partial class MenuController
{
    internal string ClassicJunctionText(int ordinal, string fallback) => ClassicJunctionResourceText(ordinal, general: false, fallback);

    internal string ClassicJunctionGeneralText(int ordinal, string fallback) => ClassicJunctionResourceText(ordinal, general: true, fallback);

    internal string ClassicJunctionOwnerText(string character) => ClassicJunctionResourceText(78, general: false, character, character);

    private string ClassicJunctionResourceText(int ordinal, bool general, string fallback, string? character = null)
    {
        if (!UsesClassicJunctionLayout || Data.ReadClassicJunctionText?.Invoke(ordinal, general) is not { Length: > 0 } source)
        {
            return fallback;
        }
        if (character is not null)
        {
            LocalizationTextBinding? binding = LocalizationTextTrace.Find(source);
            source = source.Replace("{Dialog SelectedCharacter}", character, StringComparison.Ordinal);
            if (binding is not null)
            {
                source = LocalizationTextTrace.Attach(source, binding with { Arguments = [character] });
            }
        }
        return FormatNativeTutorialText(source);
    }

    internal MenuEntry WithClassicJunctionText(MenuEntry entry, int labelOrdinal, int helpOrdinal) => entry with
    {
        Label = ClassicJunctionText(labelOrdinal, entry.Label),
        Help = ClassicJunctionText(helpOrdinal, entry.Help)
    };

    internal string ClassicJunctionTabText(int tab) => ClassicJunctionText(tab * 2, JunctionTabText(tab));

    internal string ClassicJunctionStatText(string slot)
    {
        (int ordinal, string suffix) = ClassicJunctionSlotText(slot);
        return ordinal >= 0 ? ClassicJunctionText(ordinal, StatText(slot[..(slot.Length - suffix.Length)])) + suffix : StatText(slot);
    }

    internal string ClassicJunctionSlotHelp(string slot, string fallback)
    {
        (int ordinal, _) = ClassicJunctionSlotText(slot);
        return ClassicJunctionText(ordinal < 0 ? 76 : ordinal + 1, fallback);
    }

    private static (int Ordinal, string Suffix) ClassicJunctionSlotText(string slot)
    {
        (string key, string suffix) = slot.StartsWith("ST-Def ", StringComparison.Ordinal) || slot.StartsWith("Elem-Def ", StringComparison.Ordinal)
            ? (slot[..slot.IndexOf(' ')], slot[slot.IndexOf(' ')..])
            : (slot, "");
        int ordinal = key switch
        {
            "HP" => 8,
            "Str" => 10,
            "Vit" => 12,
            "Mag" => 14,
            "Spr" => 16,
            "Spd" => 18,
            "Luck" => 20,
            "Eva" => 22,
            "Hit" => 24,
            "ST-Atk" => 26,
            "ST-Def" => 28,
            "Elem-Atk" => 30,
            "Elem-Def" => 32,
            _ => -1
        };
        return (ordinal, suffix);
    }
}
