using System.Text;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private static void TestManifests()
    {
        byte[] csv = Encoding.UTF8.GetBytes("KEY,First,Second\r\nSymbol,US,JP\r\nkey,\"part, two\",second\r\nshort,first");
        Require(GameManifest.LocalizedStrings(csv, "US")["key"] == "part, two" && !GameManifest.LocalizedStrings(csv, "JP").ContainsKey("short"), "quoted localization cells and sparse language rows");
        Expect<InvalidDataException>(() => GameManifest.LocalizedStrings(csv, "IT"));
        Expect<InvalidDataException>(() => GameManifest.Fields("0,name,1"u8));
        Expect<InvalidDataException>(() => GameManifest.Battles("0,a\n0,b"u8));
        Expect<InvalidDataException>(() => GameManifest.AnimationFolders("folder:a,,b"u8));
        Expect<InvalidDataException>(() => GameManifest.BattleMessages("0.dat"u8));
    }

    private static void TestInstalledManifests(Ff9Resources resources)
    {
        Require(resources.InterfaceText["Symbol"] == resources.Language && resources.InterfaceText.Count == (resources.Language == "US" ? 455 : 451), "installed interface text");
        Require(resources.ReadTitleWarning().Length > 0 && resources.ReadBattleMessageList().Distinct().Count() == 562, "localized title and battle message indices");
        if (resources.Language != "US")
        {
            return;
        }

        HashSet<string> clips = resources.Catalog.Animations.Values.ToHashSet(StringComparer.Ordinal);
        string[] names = resources.AnimationFolders.Values.SelectMany(folder => folder).ToArray();
        Require(resources.AnimationFolders.Count == 708 && names.Length == 9347 && names.All(clips.Contains), "animation folder references");
        Require(resources.ReadModelList().Length == 663 && resources.ReadFieldMapList().Count == 673, "installed model and map lists");
        IReadOnlyDictionary<int, string> maps = resources.ReadBattleMapList();
        Require(maps.Count == 564 && maps.OrderBy(pair => pair.Key).SequenceEqual(resources.ReadBattleMapList(alternate: true).OrderBy(pair => pair.Key)), "matching battle catalogs");
        Require(resources.ReadCredits().Length > 0 && resources.ReadLicenseText().Length > 0 && resources.ReadSaveIconMap().Count == 3, "Steam text and icon map");
        Require(!resources.ReadFieldPreviewSettings().GetProperty("enable").GetBoolean(), "field preview settings");
    }
}
