using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Microsoft.Xna.Framework.Graphics;
using Ff9Session = Memoria.FF9.Runtime.Ff9Session;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7VisitorFieldTests
{
    [Theory]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    public void FieldItemAndOrderUpdateTheVisitorThroughTheNextBattle(int item, bool fullHp)
    {
        string? seventh = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? eighth = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ninth = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(seventh) && Directory.Exists(eighth) && Directory.Exists(ninth), "Select installed VII, VIII and IX resources.");
        Ff7Installation installation = Ff7Installation.Discover(seventh!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        using Ff9Resources resources = new(ninth!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        var vivi = nine.Progress.Party.Members[1];
        nine.Award(vivi, 500000, 0);
        Assert.True(vivi.MaxMp > 100);
        byte[] resident = initial.Progress.Characters.Single(character => character.Id == 0).NativeRecord.ToArray();
        bool residentBack = (resident[32] & 1) == 0;
        vivi.Row = residentBack ? 0 : 1;
        vivi.Mp = 0;
        vivi.Hp = fullHp ? vivi.MaxHp : 1;
        CombinedSessionSave source = new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = initial with { Progress = initial.Progress with { Party = [0, 255, 255], Inventory = [new(item, 2)] } },
            Ff9Payload = nine.Capture(),
            Mappings = CharacterMappingAssociations.Assign([], SessionGame.Ff7, 0, SessionGame.Ff9, 1)
        };
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        LaunchOptions options = new() { GameDirectory = eighth!, Ff7GameDirectory = seventh, Ff9GameDirectory = ninth };
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false, appearanceOptions: options) { Ff9GameDirectory = ninth };
        MenuController menu = Ff7ProfileTestResources.OpenFieldMenu(scene, batch, eighth!, source);
        Ff7Session session = scene.Session!;
        Choose("main", "items");
        Choose("ff7-item-commands", "use");
        Choose("ff7-items", "ff7-item/" + item);
        Choose("ff7-item-target", "ff7-character/0");
        int mp = item == 3 ? 100 : vivi.MaxMp;
        Assert.Equal(1, Assert.Single(session.Progress.Inventory).Quantity);
        MenuCharacter shown = Assert.Single(menu.Data.Characters, character => character.InParty);
        Assert.Equal(mp, shown.Stats["MP"]);
        Assert.Equal(item == 5 ? vivi.MaxHp : 1, shown.CurrentHp);
        Assert.Equal(mp < vivi.MaxMp, session.CanUseFieldItem(item, 0));
        if (mp == vivi.MaxMp)
        {
            Assert.False(session.TryUseFieldItem(item, 0));
        }
        Assert.Equal(1, Assert.Single(session.Progress.Inventory).Quantity);
        for (int i = 0; i < 6 && menu.ScreenId != "main"; i++)
        {
            menu.Navigate(MenuInput.Cancel);
        }
        Choose("main", "order");
        Choose("ff7-order", "ff7-character/0");
        Assert.Equal(!residentBack, Assert.Single(menu.Data.Characters, character => character.InParty).Ff7BackRow);
        Choose("ff7-order-character", "ff7-character/0");
        Assert.Equal(residentBack, Assert.Single(menu.Data.Characters, character => character.InParty).Ff7BackRow);
        Assert.Equal(resident, session.Progress.Characters.Single(character => character.Id == 0).NativeRecord);
        menu.Execute(new("ff7-close"));
        byte[] payload = scene.Capture().Ff9Payload!;
        using CrossoverFf9Guest visitors = new(ninth, payload);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7BattleVisitor next = Ff7Scene.PrepareBattleVisitor(0, visitors, 1, Ff7NativeBattleSpells.Catalog(kernel).ToArray());
        Assert.Equal(mp, next.Mp);
        Assert.Equal(residentBack, next.Stats.Actor.BackRow);
        Assert.Equal(item == 5 ? vivi.MaxHp : 1, next.Hp);

        void Choose(string screen, string id)
        {
            menu.SelectEntry(screen, id);
            Assert.True(menu.Entries.Single(entry => entry.Id == id).Enabled, id);
            menu.Navigate(MenuInput.Confirm);
            menu.BuildView();
        }
    }
}
