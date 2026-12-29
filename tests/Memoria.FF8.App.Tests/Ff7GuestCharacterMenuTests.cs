using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7GuestCharacterMenuTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GuestCanInspectStatusAndChooseOnlyBraceletsWithOrWithoutResidents(bool includeResident)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets assets = new(ff8Root!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = initial with { Progress = initial.Progress with { Party = [0, includeResident ? 1 : 255, 255] } },
            Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)],
            MixedCombat = new(0)
        }, GameplaySaveSessionLoaderTests.Document(assets, false));
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        MenuController menu = Ff7ProfileTestResources.OpenFieldMenu(scene, batch, ff8Root!, source);
        Assert.True(menu.Entries.Single(entry => entry.Id == "equip").Enabled);
        Assert.All(menu.Entries.Where(entry => entry.Id is "materia" or "magic" or "limit"), entry => Assert.Equal(includeResident, entry.Enabled));
        menu.SelectEntry("main", "status");
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry("ff7-status", "ff7-character/0");
        menu.BuildView().Resize(960, 720);
        Assert.Null(menu.Ff7SheetMagicPoints(menu.Data.Characters.Single(character => character.Id == "ff7-character/0")));
        menu.Navigate(MenuInput.Cancel);
        menu.SelectEntry("main", "equip");
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry("ff7-equip", "ff7-character/0");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("ff7-equip-character", menu.ScreenId);
        Assert.Equal("Armor", Assert.Single(menu.Entries).Id);
        menu.Execute(new("ff7-equip-slot", "Weapon"));
        menu.Execute(new("ff7-equip-slot", "Accessory"));
        Assert.Equal("ff7-equip-character", menu.ScreenId);
        menu.Navigate(MenuInput.Cancel);
        if (includeResident)
        {
            menu.SelectEntry("ff7-equip", "ff7-character/1");
            menu.Navigate(MenuInput.Confirm);
            Assert.Equal("ff7-equip-character", menu.ScreenId);
            Assert.Equal(["Weapon", "Armor", "Accessory"], menu.Entries.Select(entry => entry.Id));
        }
        Assert.Equal(source.Ff8Payload, scene.Capture().Ff8Payload);
    }
}
