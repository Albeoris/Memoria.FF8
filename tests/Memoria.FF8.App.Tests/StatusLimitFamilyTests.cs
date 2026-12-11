using System.Text.Json;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class StatusLimitFamilyTests
{
    public static IEnumerable<object[]> Families =>
    [
        new object[] { BattleLimitFamily.Renzokuken, "status-renzokuken" },
        new object[] { BattleLimitFamily.FireCross, "status-fire-cross" },
        new object[] { BattleLimitFamily.Desperado, "status-desperado" },
        new object[] { BattleLimitFamily.BloodPain, "status-blood-pain" },
        new object[] { BattleLimitFamily.MassiveAnchor, "status-massive-anchor" },
        new object[] { BattleLimitFamily.Shot, "status-shot" },
        new object[] { BattleLimitFamily.Combine, "status-angelo" },
        new object[] { BattleLimitFamily.AngelWing, "status-angel-wing" },
        new object[] { BattleLimitFamily.IceStrike, "status-ice-strike" },
        new object[] { BattleLimitFamily.Slot, "status-slot" },
        new object[] { BattleLimitFamily.BlueMagic, "status-blue-magic" },
        new object[] { BattleLimitFamily.Duel, "status-duel" }
    ];

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [MemberData(nameof(Families))]
    public void TypedFamiliesNavigateWithLocalizedNamesWithoutNativeCommandAliases(BattleLimitFamily family, string expectedRoute)
    {
        MenuCharacter owner = Owner(family);
        owner.NativeLimitCommand = family == BattleLimitFamily.BlueMagic ? 11 : 15;
        MenuData data = new();
        data.Characters.Add(owner);
        string before = JsonSerializer.Serialize(data);
        MenuController menu = new(() => data);
        menu.Open("status-limit");
        MenuEntry route = Assert.Single(menu.Entries);
        Assert.Equal(expectedRoute, route.Destination);
        Assert.Equal(family == BattleLimitFamily.Combine ? "Comet" : owner.LimitBreak, route.Label);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(route.Destination, menu.ScreenId);
        BattleUiTests.TestCanvas canvas = new();
        menu.BuildView().Draw(canvas, menu.CreateTheme());
        if (family == BattleLimitFamily.AngelWing)
        {
            Assert.Empty(menu.Entries);
            Assert.Contains("Recorded wing effect", canvas.Texts);
        }
        else
        {
            Assert.Contains(menu.Entries, entry => entry.Id == "known");
            Assert.Contains("Recorded technique", canvas.Texts);
            menu.SelectEntry(menu.ScreenId, "known");
            Assert.Equal("Recorded effect", menu.SelectedEntry?.Help);
        }
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("status-limit", menu.ScreenId);
        Assert.Equal(before, JsonSerializer.Serialize(data));
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void MixedTypedFamiliesUseTheirOwnFactsAndRefreshRestoresTheRemainingRoute()
    {
        MenuCharacter selected = new() { Id = "receiver", Name = "Renamed receiver", InParty = true };
        MenuCharacter duel = Owner(BattleLimitFamily.Duel);
        MenuCharacter combine = Owner(BattleLimitFamily.Combine);
        MenuCharacter innate = Owner(BattleLimitFamily.FireCross);
        selected.LimitSources.AddRange([duel, combine, innate]);
        MenuData data = new();
        data.Characters.Add(selected);
        data.SupportedActions.Add("angelo-learn");
        List<MenuAction> writes = [];
        MenuController menu = new(() => data, writes.Add);
        menu.Open("status-limit");
        Assert.Equal(new[] { "status-duel", "status-angelo", "status-fire-cross" }, menu.Entries.Select(entry => entry.Destination));
        menu.SelectEntry(menu.ScreenId, "status-angelo");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("status-angelo-warning", menu.ScreenId);
        menu.SelectEntry(menu.ScreenId, "yes");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("receiver", Assert.Single(writes).TargetId);
        menu.Open("status-fire-cross");
        MenuNavigationState saved = menu.CaptureNavigation();
        MenuController restored = new(() => data);
        restored.RestoreNavigation(saved);
        Assert.Equal("Recorded effect", Assert.Single(restored.Entries).Help);
        selected.LimitSources.Remove(innate);
        restored.InvalidateLiveData();
        Assert.Equal("status-limit", restored.ScreenId);
        Assert.DoesNotContain(restored.Entries, entry => entry.Destination == "status-fire-cross");
        Assert.Equal(new[] { "status-duel", "status-angelo" }, restored.Entries.Select(entry => entry.Destination));
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData("fr")]
    [InlineData("de")]
    [InlineData("it")]
    [InlineData("es")]
    [InlineData("ja")]
    [InlineData("ru")]
    public void OverviewShortcutHelpIsLocalizedAndRepeatedShortcutDoesNotPushItself(string language)
    {
        MenuData data = new();
        data.Characters.Add(Owner(BattleLimitFamily.Duel));
        MenuController menu = new(() => data);
        menu.ConnectLocalizationText((_, original) => original, () => language);
        menu.Open("status");
        menu.SelectEntry("status", "status-limit");
        Assert.DoesNotContain("S opens", menu.SelectedEntry!.Help, StringComparison.Ordinal);
        Assert.NotEqual("View Limit Break information.", menu.SelectedEntry.Help);
        menu.Navigate(MenuInput.Alternate);
        menu.Navigate(MenuInput.Alternate);
        menu.Navigate(MenuInput.Alternate);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("status", menu.ScreenId);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(11, "Localized Duel", "status-duel")]
    [InlineData(null, "Duel", "status-duel")]
    [InlineData(null, "Sorcery", "status-ice-strike")]
    public void ExistingUntypedProviderRepresentationsRemainReadable(int? nativeCommand, string name, string route)
    {
        MenuCharacter owner = new() { Id = "legacy", InParty = true, NativeLimitCommand = nativeCommand, LimitBreak = name };
        owner.LimitMoves.Add(new MenuLimitMove { Id = "known", Name = "Recorded technique", Description = "Recorded effect", Learned = true });
        MenuData data = new();
        data.Characters.Add(owner);
        MenuController menu = new(() => data);
        menu.Open("status-limit");
        Assert.Equal(route, Assert.Single(menu.Entries).Destination);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("Recorded effect", Assert.Single(menu.Entries).Help);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(17, "status-fire-cross")]
    [InlineData(18, "status-ice-strike")]
    [InlineData(20, "status-desperado")]
    [InlineData(21, "status-blood-pain")]
    [InlineData(22, "status-massive-anchor")]
    public void LegacyGuestCommandIdentityOverridesTheReceivingBodyAndDisplayName(int command, string route)
    {
        MenuCharacter owner = new() { Id = "receiver", NativeId = 0, Name = "Foreign receiver", LimitBreak = "Localized provider name", NativeLimitCommand = command };
        owner.LimitMoves.Add(new MenuLimitMove { Id = "known", Name = "Native technique", Description = "Native description" });
        MenuData data = new();
        data.Characters.Add(owner);
        MenuController menu = new(() => data);
        menu.Open("status-limit");
        Assert.Equal(route, Assert.Single(menu.Entries).Destination);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("Native description", Assert.Single(menu.Entries).Help);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(255)]
    public void ReceivingCharacterIdentityDoesNotInventAFamilyForANoneOrUnknownProjection(int? command)
    {
        MenuData data = new();
        MenuCharacter owner = new() { Id = "receiver", NativeId = 0, LimitBreak = "None", NativeLimitCommand = command };
        owner.LimitMoves.Add(new MenuLimitMove { Id = "old", Name = "Stale technique", Description = "Stale effect", Learned = true });
        data.Characters.Add(owner);
        MenuController menu = new(() => data);
        menu.Open("status-limit");
        Assert.Empty(menu.Entries);
        Assert.DoesNotContain("Stale technique", menu.CurrentScreen.Details(menu));
        menu.Open("status-renzokuken");
        Assert.Empty(menu.Entries);
    }

    private static MenuCharacter Owner(BattleLimitFamily family)
    {
        MenuCharacter owner = new() { Id = "receiver", Name = "Renamed receiver", InParty = true, LimitFamily = family, LimitBreak = "Localized " + family };
        owner.LimitMoves.Add(new MenuLimitMove { Id = "known", Name = "Recorded technique", Description = "Recorded effect", Learned = true });
        if (family == BattleLimitFamily.Combine)
        {
            owner.LimitSettings["Angelo name"] = "Comet";
        }
        if (family == BattleLimitFamily.AngelWing)
        {
            owner.LimitMoves.Clear();
            owner.LimitAvailability["Angel Wing"] = true;
            owner.LimitDescriptions["Angel Wing"] = "Recorded wing effect";
        }
        return owner;
    }
}
