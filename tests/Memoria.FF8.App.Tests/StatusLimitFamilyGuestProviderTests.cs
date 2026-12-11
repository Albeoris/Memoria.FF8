using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class StatusLimitFamilyGuestProviderTests
{
    [Fact]
    public void ActualFf7GuestProviderKeepsMixedAssignedInnateFamiliesAndTheirNativeDescriptions()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root) && Directory.Exists(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets assets = new(ff8Root!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        BattleLimitFamily[] families = [BattleLimitFamily.FireCross, BattleLimitFamily.IceStrike, BattleLimitFamily.Desperado, BattleLimitFamily.BloodPain, BattleLimitFamily.MassiveAnchor];
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, false) with
        {
            BattleLoadouts = new() { Characters = new BattleLoadoutOverrides().Characters.Add(0, new() { LimitFamilies = families }) }
        };
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = initial with { Progress = initial.Progress with { Party = [0, 255, 255] } },
            Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)],
            MixedCombat = new(0)
        }, document);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        MenuController residents = Ff7ProfileTestResources.OpenFieldMenu(scene, batch, ff8Root!, source);
        residents.SelectEntry("main", "switch-party-menu");
        residents.Navigate(MenuInput.Confirm);
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        byte[]? before = scene.Capture().Ff8Payload;
        menu.SelectEntry("main", "status");
        menu.Navigate(MenuInput.Confirm);
        Assert.True(menu.IsSelectingCharacter);
        MenuCharacter subject = Assert.Single(menu.CharacterChoices, character => character.NativeId == 0);
        menu.ChooseCharacter(subject.Id);
        Assert.Equal("status", menu.ScreenId);
        menu.SelectEntry("status", "status-limit");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(0, menu.Character?.NativeId);
        Assert.Equal(families, menu.Character!.LimitSources.Select(owner => owner.LimitFamily!.Value));
        Assert.Equal(families.Length, menu.Entries.Select(entry => entry.Label).Distinct(StringComparer.Ordinal).Count());
        foreach (BattleLimitFamily family in new[] { BattleLimitFamily.Desperado, BattleLimitFamily.BloodPain, BattleLimitFamily.MassiveAnchor })
        {
            MenuCharacter owner = menu.Character.LimitSources.Single(owner => owner.LimitFamily == family);
            string route = Assert.Single(StatusLimitFamilyTests.Families, row => (BattleLimitFamily)row[0] == family)[1].ToString()!;
            Assert.Equal(Assert.Single(owner.LimitMoves).Name, Assert.Single(menu.Entries, entry => entry.Destination == route).Label);
        }
        foreach (BattleLimitFamily family in families)
        {
            string route = Assert.Single(StatusLimitFamilyTests.Families, row => (BattleLimitFamily)row[0] == family)[1].ToString()!;
            MenuCharacter owner = menu.Character!.LimitSources.Single(owner => owner.LimitFamily == family);
            MenuLimitMove move = Assert.Single(owner.LimitMoves);
            menu.SelectEntry("status-limit", route);
            menu.Navigate(MenuInput.Confirm);
            MenuEntry entry = Assert.Single(menu.Entries);
            Assert.Equal(move.Name, entry.Label);
            Assert.Equal(move.Description, entry.Help);
            Assert.False(string.IsNullOrWhiteSpace(entry.Help));
            BattleUiTests.TestCanvas canvas = new();
            menu.BuildView().Draw(canvas, menu.CreateTheme());
            Assert.Contains(move.Name, canvas.Texts);
            Assert.Contains(DescriptionTextLayout.Reflow(move.Description), canvas.Texts);
            menu.Navigate(MenuInput.Cancel);
        }
        Assert.Equal(before, scene.Capture().Ff8Payload);
    }
}
