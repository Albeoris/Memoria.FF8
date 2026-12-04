using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GuardianForceResetNavigationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResetRequiresConfirmationAfterSelectingGuardians(bool all)
    {
        NativeCharacterVitals vitals = CompletedSaveFixture.State().CharacterVitals!;
        List<int[]> changes = [];
        MenuController menu = new(() => new MenuData());
        menu.ConnectGuardianForceReset(() => vitals, id => $"Guardian {id}", ids => changes.Add(ids.ToArray()));
        menu.Open("debug-session", true);
        menu.SelectEntry("debug-session", MenuController.GuardianForceResetScreen);
        menu.Navigate(MenuInput.Confirm);

        Assert.Equal(MenuController.GuardianForceResetScreen, menu.ScreenId);
        Assert.False(menu.Entries.Single(entry => entry.Id == "selected").Enabled);
        foreach (string id in new[] { "2", "5" })
        {
            menu.SelectEntry(menu.ScreenId, id);
            menu.Navigate(MenuInput.Confirm);
            Assert.StartsWith("[x]", menu.SelectedEntry!.Label);
        }

        string scope = all ? "all" : "selected";
        menu.SelectEntry(menu.ScreenId, scope);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("cancel", menu.SelectedEntry!.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Empty(changes);
        Assert.Equal(MenuController.GuardianForceResetScreen, menu.ScreenId);
        Assert.StartsWith("[x]", menu.Entries.Single(entry => entry.Id == "2").Label);

        menu.SelectEntry(menu.ScreenId, scope);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Down);
        Assert.Equal("reset", menu.SelectedEntry!.Id);
        menu.Navigate(MenuInput.Confirm);

        int[] expected = all ? Enumerable.Range(0, 16).ToArray() : [2, 5];
        Assert.Equal(expected, Assert.Single(changes));
        Assert.Equal(MenuController.GuardianForceResetScreen, menu.ScreenId);
        Assert.False(menu.Entries.Single(entry => entry.Id == "selected").Enabled);
    }

    [Fact]
    public void ResetTextIsAvailableToLocalization()
    {
        Assert.Equal("Reset Guardian Force progress", SystemTextCatalog.Defaults["debug.gf-reset.title"]);
        Assert.Equal("Сброс прогресса стражей", SystemTextCatalog.Translate(null, "debug.gf-reset.title", MenuController.GuardianForceResetTitle, "ru"));
    }

    [Fact]
    public void GuestResetPersistsAcrossCombinedSaveCapture()
    {
        GameplaySaveComponentDocument source = CompletedSaveFixture.Document();
        NativeCharacterVital[] rows = source.Characters.Records.Select(record => record with { GuardianForceCompatibility = Enumerable.Repeat((ushort)800, 16).ToArray() }).ToArray();
        source = source with { Characters = source.Characters with { Records = rows } };
        var envelope = CrossoverSaveAdapter.WithFf8(new(), source);
        CrossoverSuspendedGuestState owner = new(envelope);
        NativeCharacterVitals initial = CompletedSaveFixture.State().CharacterVitals!;
        for (int row = 0; row < initial.Records.Length; row++)
        {
            initial.Records[row] = initial.Records[row] with { GuardianForceCompatibility = Enumerable.Repeat((ushort)(500 + row), 16).ToArray() };
        }

        NativeCharacterVitals before = owner.ReadFieldVitals(() => initial);
        owner.ResetGuardianForceProgress(owner.Revision, [3], initial);
        Assert.Equal(0u, owner.ReadFieldVitals(() => initial).GuardianForces[3].Experience);
        NativeCharacterVitals restored = new CrossoverSuspendedGuestState(owner.Capture(envelope)).ReadFieldVitals(() => initial);

        Assert.Equal(0u, restored.GuardianForces[3].Experience);
        Assert.Equal(before.GuardianForces[3].LearnedBank, restored.GuardianForces[3].LearnedBank);
        Assert.Equal(before.GuardianForces[4].Experience, restored.GuardianForces[4].Experience);
        for (int row = 0; row < restored.Records.Length; row++)
        {
            Assert.Equal((ushort)(500 + row), restored.Records[row].GuardianForceCompatibility![3]);
            Assert.Equal((ushort)800, restored.Records[row].GuardianForceCompatibility![4]);
            Assert.Equal(before.Records[row].Experience, restored.Records[row].Experience);
        }
    }
}
