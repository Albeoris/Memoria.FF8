using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Microsoft.Xna.Framework.Graphics;
using Ff9Session = Memoria.FF9.Runtime.Ff9Session;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7GuestCharacterMenuTests
{
    [Theory]
    [InlineData(SessionGame.Ff8)]
    [InlineData(SessionGame.Ff9)]
    public void ReservePreviewMatchesTheGuestAfterPartyExchange(SessionGame origin)
    {
        string? seventh = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? eighth = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ninth = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(seventh) && Directory.Exists(eighth) && (origin != SessionGame.Ff9 || Directory.Exists(ninth)), "Select installed FFVII, FFVIII and visiting resources.");
        Ff7Installation installation = Ff7Installation.Discover(seventh!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        original.Machine.Variables.WriteByte(FieldBank.Persistent0Byte, 29, 1);
        original.Machine.Variables.WriteByte(FieldBank.Persistent0Byte, 31, 0);
        Ff7SessionSave initial = original.Capture();
        CombinedSessionSave source = new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = initial with { Progress = initial.Progress with { Party = [0, 255, 255], AvailableCharacters = 3, LockedCharacters = 0 } },
            Mappings = CharacterMappingAssociations.Assign([], SessionGame.Ff7, 1, origin, 0)
        };
        if (origin == SessionGame.Ff8)
        {
            using GameAssets assets = new(eighth!);
            source = CrossoverSaveAdapter.WithFf8(source, GameplaySaveSessionLoaderTests.Document(assets, false));
        }
        else
        {
            using Ff9Resources resources = new(ninth!);
            source = source with { Ff9Payload = Ff9Session.NewGame(resources).Capture() };
        }

        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        LaunchOptions options = new() { GameDirectory = eighth!, Ff7GameDirectory = seventh, Ff9GameDirectory = ninth };
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false, appearanceOptions: options) { Ff9GameDirectory = ninth };
        MenuController menu = Ff7ProfileTestResources.OpenFieldMenu(scene, batch, eighth!, source);
        menu.SelectEntry("main", "phs");
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry("ff7-phs", "ff7-character/0");
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry("ff7-phs-reserve", "ff7-character/1");
        menu.BuildView();
        MenuCharacter preview = menu.Data.Characters.Single(character => character.Id == "ff7-character/1");
        Assert.False(preview.InParty);
        Assert.Equal([0, 255, 255], scene.Session!.Progress.Party);
        Assert.Null(preview.Ff7LimitGauge);
        Assert.Equal(origin == SessionGame.Ff9, preview.Stats.ContainsKey("MP"));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("ff7-phs", menu.ScreenId);
        MenuCharacter active = Assert.Single(menu.Data.Characters, character => character.InParty);
        Assert.Equal(preview.Id, active.Id);
        Assert.Equal(preview.Level, active.Level);
        Assert.Equal(preview.Experience, active.Experience);
        Assert.Equal(menu.Ff7SheetHitPoints(preview), menu.Ff7SheetHitPoints(active));
        Assert.Equal(menu.Ff7SheetMagicPoints(preview), menu.Ff7SheetMagicPoints(active));

        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry("ff7-phs-reserve", "ff7-character/0");
        menu.Navigate(MenuInput.Confirm);
        menu.Execute(new("ff7-close"));
        Ff7Session session = scene.Session!;
        FieldHostRequest request = new((1L << 40) + 1, session.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(7, 0));
        Assert.False(session.Host.Execute(request).Completed);
        scene.Update(new Microsoft.Xna.Framework.GameTime(), default);
        menu.SelectEntry("ff7-story-party", "slot-1");
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry("ff7-story-party-reserve", "ff7-character/1");
        menu.BuildView();
        MenuCharacter draft = menu.Data.Characters.Single(character => character.Id == active.Id);
        Assert.Equal(menu.Ff7SheetHitPoints(active), menu.Ff7SheetHitPoints(draft));
        Assert.Equal(menu.Ff7SheetMagicPoints(active), menu.Ff7SheetMagicPoints(draft));
        Assert.Equal([0, 255, 255], session.Progress.Party);
    }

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
