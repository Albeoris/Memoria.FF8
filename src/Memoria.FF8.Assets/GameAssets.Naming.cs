using Albeoris.Games.FF8.MngrpBin;
using Albeoris.Games.FF8.MngrpBin.Abstractions;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private MngrpStringTable? nativeNamingTable;
    private long nativeNamingGeneration = -1;

    public string ReadNameDefault(int subject)
    {
        string fallback = GameNames.DefaultName(subject);
        int ordinal = subject switch
        {
            0 or 1 or 2 => 16 + subject * 2,
            >= 16 and <= 31 => 22 + (subject - 16) * 2,
            GameNames.BokoSubject => 106,
            GameNames.GrieverSubject => 108,
            _ => -1
        };
        if (ordinal < 0)
        {
            return fallback;
        }

        long generation = resources.CatalogGeneration;
        string language = resources.Source.Language;
        if (nativeNamingTable is null || nativeNamingGeneration != generation)
        {
            MngrpStringTableGroupSection group = (MngrpStringTableGroupSection)MngrpArchive.ReadSection(ReadResource(new ResourceKey("menu/mngrp.bin")), ReadResource(new ResourceKey("menu/mngrphd.bin")), NativeTextEncoding.Create(resources.TextLanguage(new("menu/mngrp.bin"))), 2);
            nativeNamingTable = group.Tables[5] ?? throw new InvalidDataException("Missing native naming table.");
            nativeNamingGeneration = generation;
        }

        string original = nativeNamingTable[ordinal] ?? fallback;
        string translated = resources.Localize(LocalizationSourceExporter.IndexedKey(language, "mngrp_slot002_table005", ordinal), original);
        return ValidName(translated) ?? ValidName(original) ?? fallback;
    }

    private static string? ValidName(string text)
    {
        string name = text.Trim();
        return name.Length != 0 && GameNames.IsValidDraft(text) && !name.Contains('{') && !name.Contains('}') ? name : null;
    }
}
