using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7ScriptedPromptTests
{
    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void ReformPreviewsSwapsWithoutChangingTheDraftAndKeepsLockedSlotsFixed(MenuPresentation presentation)
    {
        MenuData data = Party();
        int[] draft = [0, 1, 255];
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.ConnectLocalizationText((_, text) => text, () => "ru");
        Ff7Progress progress = new() { InitialKernelData = [], Characters = [], Party = draft.ToArray(), Inventory = [], Materia = [], AvailableCharacters = 7, LockedCharacters = 1 };
        Ff7Scene.RegisterStoryPartyPrompt(menu, () => draft, () => 1, () => Ff7StoryPartySelection.Read(0), () => progress);
        menu.Open("ff7-story-party");
        Assert.Equal("Состав отряда", menu.CurrentScreen.Title);
        Assert.False(menu.Entries[0].Enabled);
        Assert.True(menu.Entries[2].Enabled);
        Assert.Equal("Свободное место", menu.Entries[2].Label);
        Assert.False(menu.Entries[3].Enabled);
        menu.SelectEntry(menu.ScreenId, "slot-0", allowDisabled: true);
        Assert.Contains("На этом этапе сюжета замена невозможна.", Labels(menu.BuildView().Root));
        menu.SelectEntry(menu.ScreenId, "slot-1");
        Assert.Equal(new MenuAction("ff7-story-party-slot", "1"), menu.SelectedEntry?.Action);
        Assert.Contains("Second", SlotLabels(menu, 1));
        Assert.Contains("Свободное место", SlotLabels(menu, 2));

        menu.Push("ff7-story-party-reserve");
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "ff7-character/1");
        menu.SelectEntry(menu.ScreenId, "ff7-character/0", allowDisabled: true);
        Assert.Contains("First", SlotLabels(menu, 0));
        Assert.Contains("Second", SlotLabels(menu, 1));
        menu.SelectEntry(menu.ScreenId, "ff7-character/2");
        Assert.Equal(new MenuAction("ff7-story-party-member", "ff7-character/2"), menu.SelectedEntry?.Action);
        Assert.Contains("Third", SlotLabels(menu, 1));
        Assert.Contains("Свободное место", SlotLabels(menu, 2));
        menu.Navigate(MenuInput.Cancel);
        Assert.Contains("Second", SlotLabels(menu, 1));
        Assert.Equal([0, 1, 255], draft);

        draft[2] = 2;
        menu.Push("ff7-story-party-reserve");
        menu.SelectEntry(menu.ScreenId, "ff7-character/2");
        Assert.Contains("Third", SlotLabels(menu, 1));
        Assert.Contains("Second", SlotLabels(menu, 2));
        Assert.Equal([0, 1, 2], draft);
        menu.Navigate(MenuInput.Cancel);
        menu.SelectEntry(menu.ScreenId, "confirm");
        Assert.Equal("Подтвердить состав", menu.SelectedEntry?.Label);
        Assert.Equal(new MenuAction("ff7-story-party-confirm"), menu.SelectedEntry?.Action);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void FinalReformPreviewsAnEmptySlotAndRequiresOnlyTwoMembers(MenuPresentation presentation)
    {
        MenuData data = Party();
        int[] draft = [0, 1, 2];
        Ff7Progress progress = new() { InitialKernelData = [], Characters = [], Party = draft.ToArray(), Inventory = [], Materia = [], AvailableCharacters = 7, LockedCharacters = 1 };
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.ConnectLocalizationText((_, text) => text, () => "ru");
        Ff7Scene.RegisterStoryPartyPrompt(menu, () => draft, () => 1, () => Ff7StoryPartySelection.Read(8), () => progress);
        menu.Open("ff7-story-party");
        Assert.Equal("Отряд 3 из 3", menu.CurrentScreen.Title);
        Assert.Equal("Требуется бойцов: 2", menu.CurrentScreen.Help);
        Assert.False(menu.Entries[3].Enabled);
        menu.Push("ff7-story-party-reserve");
        menu.SelectEntry(menu.ScreenId, "remove");
        Assert.Equal(new MenuAction("ff7-story-party-member", "ff7-character/255"), menu.SelectedEntry?.Action);
        Assert.Contains("Свободное место", SlotLabels(menu, 1));
        Assert.Contains("Third", SlotLabels(menu, 2));
        Assert.Equal([0, 1, 2], draft);
        menu.Navigate(MenuInput.Cancel);
        draft[1] = 255;
        menu.Open("ff7-story-party");
        Assert.True(menu.Entries[3].Enabled);
        menu.Push("ff7-story-party-reserve");
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "remove");
    }

    [Theory]
    [InlineData("en", "Save", "Cancel")]
    [InlineData("ru", "Сохранить", "Отмена")]
    public void SavePromptDisplaysCurrentPartyAndHonorsSaveAvailability(string language, string save, string cancel)
    {
        MenuData data = Party();
        data.SupportedActions.UnionWith(["ff7-native-save", "ff7-native-save-cancel"]);
        List<MenuAction> actions = [];
        bool enabled = false;
        MenuController menu = new(() => data, actions.Add);
        menu.ConnectLocalizationText((_, text) => text, () => language);
        Ff7Scene.RegisterNativeSavePrompt(menu, () => enabled);
        menu.Open("ff7-native-save");
        Assert.Equal(save, menu.CurrentScreen.Title);
        Assert.Equal([save, cancel], menu.Entries.Select(entry => entry.Label));
        menu.SelectEntry(menu.ScreenId, "save", allowDisabled: true);
        string[] labels = Labels(menu.BuildView().Root).ToArray();
        Assert.Contains("First", labels);
        Assert.Contains("Second", labels);
        Assert.DoesNotContain("Third", labels);
        Assert.Contains("Station", labels);
        Assert.Contains("145", labels);
        menu.Navigate(MenuInput.Confirm);
        Assert.Empty(actions);
        Assert.Equal(menu.Entries[0].Help, menu.Message);
        menu.Navigate(MenuInput.Down);
        Assert.Contains(menu.Entries[1].Help, Labels(menu.BuildView().Root));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("ff7-native-save-cancel"), Assert.Single(actions));
        enabled = true;
        menu.SelectEntry(menu.ScreenId, "save");
        Assert.Contains(menu.Entries[0].Help, Labels(menu.BuildView().Root));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(new MenuAction("ff7-native-save"), actions[1]);
    }

    private static MenuData Party()
    {
        MenuData data = new() { Location = "Station", Currency = 145 };
        data.Characters.Add(new() { Id = "ff7-character/0", Name = "First", InParty = true, Ff7PartySlot = 0 });
        data.Characters.Add(new() { Id = "ff7-character/1", Name = "Second", InParty = true, Ff7PartySlot = 1 });
        data.Characters.Add(new() { Id = "ff7-character/2", Name = "Third" });
        return data;
    }

    private static IEnumerable<string> SlotLabels(MenuController menu, int index)
    {
        UiElement slot = Assert.Single(Elements(menu.BuildView().Root), element => element.Id == $"ff7-reform-slot-{index}");
        return Labels(slot);
    }

    private static IEnumerable<string> Labels(UiElement element) => Elements(element).OfType<UiLabel>().Select(label => label.Text);

    private static IEnumerable<UiElement> Elements(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children.SelectMany(Elements))
        {
            yield return child;
        }
    }
}
