using Albeoris.Games.FF8.MngrpBin.Abstractions;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.App.Tests;

public sealed class ClassicJunctionTextTests
{
    [Fact]
    public void ClassicLessonProjectsInstalledJunctionTextAndSelectedLocalization()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeMenuTables tables = NativeMenuTables.Read(assets.Resources);
        MngrpStringTable junction = tables.Menu.GetSection<MngrpStringTableGroupSection>(2).Tables[11]!;
        MngrpStringTable general = tables.Menu.GetSection<MngrpStringTableGroupSection>(0).Tables[0]!;
        UiPreferences preferences = new() { MenuPresentation = MenuPresentation.Classic, CustomJunctionLayout = JunctionMenuLayout.Classic };
        NativeTutorialPlayer lesson = new(assets.ReadNativeTutorialCatalog(), LiveMenuCatalog.ReadInstalled(assets), 1, readPreferences: () => preferences);
        MenuController menu = lesson.Menu;
        MenuEntry original = Assert.Single(menu.Entries, entry => entry.Id == "junction-options");
        Assert.Equal(menu.FormatNativeTutorialText(junction[0]!), original.Label);
        Assert.Equal(menu.FormatNativeTutorialText(junction[1]!), original.Help);
        Assert.Equal(menu.FormatNativeTutorialText(junction[10]!), menu.ClassicJunctionStatText("Str"));
        Assert.Equal(menu.FormatNativeTutorialText(general[116]!), menu.ClassicJunctionGeneralText(116, "Fallback"));
        Assert.Equal(menu.FormatNativeTutorialText(junction[78]!.Replace("{Dialog SelectedCharacter}", "Owner", StringComparison.Ordinal)), menu.ClassicJunctionOwnerText("Owner"));

        string language = assets.Resources.Source.Language;
        string commandKey = LocalizationSourceExporter.IndexedKey(language, "mngrp_slot002_table011", 0);
        string noticeKey = LocalizationSourceExporter.IndexedKey(language, "mngrp_slot000_table000", 116);
        assets.Resources.PrepareLocalization(new LocalizationCatalog(new Dictionary<string, LocalizationValue>
        {
            [commandKey] = new("Localized Junction", "fixture", "fixture"),
            [noticeKey] = new("Localized warning{Line}Continue?", "fixture", "fixture")
        })).Commit();
        menu.InvalidateLiveData();
        Assert.Equal("Localized Junction", menu.Entries.Single(entry => entry.Id == "junction-options").Label);
        Assert.Equal("Localized warning\nContinue?", menu.ClassicJunctionGeneralText(116, "Fallback"));
    }
}
