using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9EquipmentStatusTests
{
    [Theory]
    [InlineData(0, 0x400, 0)]
    [InlineData(1, 0x400, 4)]
    [InlineData(5, 0x400, 4)]
    [InlineData(0, 0x800, 9)]
    [InlineData(9, 0x800, 11)]
    [InlineData(11, 0x400, 9)]
    public void EquipmentPageButtonsSelectTheLastRowOfTheDestinationPage(int cursor, int button, int expected)
    {
        Assert.Equal(expected, new Memoria.FF9.Runtime.MenuInput(button).MovePage(cursor, 12, 5));
    }

    [Fact]
    public void EmptyEquipmentInventoryStaysOpenUntilCancelledAndDoesNotRemoveAnything()
    {
        using Ff9Resources resources = Installed();
        Ff9Session game = Open(resources, PartyAction.Equipment);
        Press(game, Ff9Session.ConfirmButton, 103);
        Press(game, 0x40, 103);
        Press(game, 0x800, 1047);
        Assert.Equal(1, game.State.Menu!.Character);
        Assert.Equal(1, game.State.Menu.Slot);
        Press(game, 0x400, 1047);
        Press(game, Ff9Session.SelectButton, 682);
        Press(game, Ff9Session.ConfirmButton, 103);
        game = Ff9Session.Restore(resources, game.Capture());
        PartyMenu menu = game.State.Menu!;
        Assert.Equal(PartyPage.Equipment, menu.Page);
        Assert.True(menu.HelpVisible);
        Assert.Equal(255, Assert.Single(menu.Choices(resources.Party, game.Progress)));
        Press(game, 0x800);
        Press(game, Ff9Session.ConfirmButton, 102);
        Assert.Equal(PartyPage.Equipment, menu.Page);
        Assert.Equal(0, menu.Character);
        Assert.Equal(112, game.Progress.Party.Members[0].Equipment[1]);
        Assert.Empty(game.Progress.Inventory);
        Press(game, Ff9Session.SelectButton, 101);
        Press(game, Ff9Session.CancelButton, 101);
        Assert.Equal(PartyPage.Gear, menu.Page);
        Assert.Equal(1, menu.Slot);
        Press(game, Ff9Session.CancelButton, 101);
        Press(game, Ff9Session.SpecialButton, 103);
        Assert.Equal(PartyPage.Ability, menu.Page);
        Press(game, Ff9Session.SpecialButton, 103);
        Assert.Equal(PartyPage.EquipCommands, menu.Page);
        Assert.Equal(0, menu.Slot);
        Press(game, 0x80, 103);
        Press(game, Ff9Session.ConfirmButton, 103);
        Press(game, Ff9Session.ConfirmButton, 102);
        Assert.Equal(1, game.Progress.Party.Members[0].Equipment[0]);
        Press(game, 0x40, 103);
        Press(game, Ff9Session.ConfirmButton, 107);
        Press(game, Ff9Session.ConfirmButton, 102);
        Assert.Equal(1, game.Progress.ItemCount(112));
        Assert.Equal(255, game.Progress.Party.Members[0].Equipment[1]);
    }

    [Fact]
    public void EquipmentPagesUseFiveVisibleRowsAndASecondCopyPreservesInventoryAndOlderSelections()
    {
        using Ff9Resources resources = Installed();
        Ff9Session game = Open(resources, PartyAction.Equipment);
        for (int id = 12; id >= 1; id--)
        {
            game.Progress.AddItem(id, 1);
        }
        Press(game, Ff9Session.ConfirmButton, 103);
        Press(game, Ff9Session.ConfirmButton, 103);
        PartyMenu menu = game.State.Menu!;
        Assert.Equal(new[] { 1, 2, 3, 7, 8, 4, 9, 10, 5, 11, 12, 6 }, menu.Choices(resources.Party, game.Progress));
        Press(game, 0x800, 103);
        Assert.Equal(9, menu.Cursor);
        Press(game, 0x800, 103);
        Assert.Equal(11, menu.Cursor);
        Press(game, 0x400, 103);
        Press(game, 0x400, 103);
        Assert.Equal(4, menu.Cursor);
        Assert.Equal(0, menu.Character);
        Press(game, Ff9Session.CancelButton, 101);
        Press(game, Ff9Session.ConfirmButton, 103);
        Assert.Equal(0, menu.Cursor);
        game = Ff9Session.Restore(resources, game.Capture());
        Press(game, Ff9Session.ConfirmButton, 107);
        Assert.Equal(1, game.Progress.Party.Members[0].Equipment[0]);
        Assert.Equal(1, game.Progress.ItemCount(1));
        Press(game, Ff9Session.ConfirmButton, 103);
        JsonNode save = JsonNode.Parse(game.Capture())!;
        JsonObject savedMenu = save["Field"]!["Menu"]!.AsObject();
        Assert.True(savedMenu.Remove("CurrentListOrder"));
        savedMenu["Cursor"] = 2;
        game = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(save));
        Assert.Equal(3, game.State.Menu!.Cursor);
        Press(game, Ff9Session.ConfirmButton, 107);
        Assert.Equal(7, game.Progress.Party.Members[0].Equipment[0]);
        Assert.Equal(2, game.Progress.ItemCount(1));
        Assert.Equal(0, game.Progress.ItemCount(7));
    }

    [Fact]
    public void EquipmentAndOptimizeUseTheRosterIdentityDuringACommandPresetChange()
    {
        using Ff9Resources resources = Installed();
        Ff9Session game = Open(resources, PartyAction.Equipment);
        game.Progress.Party.Join(resources.Party, 0, false, 255, 255, 17);
        Assert.Equal(8, game.Progress.Party.Members[0].CharacterId);
        PartyMember buyer = game.Progress.Party.Members[0];
        ShopOffer weapon = new(2, 0, [], false);
        Assert.Equal(((int)resources.Party.Weapons[1].Power, (int)resources.Party.Weapons[2].Power), weapon.Compare(resources.Party, buyer)!.Value);
        Assert.Null(new ShopOffer(0, 0, [], false).Compare(resources.Party, buyer));
        game.Progress.AddItem(0, 1);
        game.Progress.AddItem(2, 1);
        Press(game, Ff9Session.ConfirmButton, 103);
        Press(game, Ff9Session.ConfirmButton, 103);
        Assert.Equal(2, Assert.Single(game.State.Menu!.Choices(resources.Party, game.Progress)));
        JsonNode save = JsonNode.Parse(game.Capture())!;
        Assert.True(save["Field"]!["Menu"]!.AsObject().Remove("CurrentListOrder"));
        Ff9Session older = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(save));
        Assert.Equal(PartyPage.Gear, older.State.Menu!.Page);
        Assert.Equal(1, older.Progress.Party.Members[0].Equipment[0]);
        Press(game, Ff9Session.ConfirmButton, 107);
        Assert.Equal(2, game.Progress.Party.Members[0].Equipment[0]);
        game.Progress.AddItem(3, 1);
        Press(game, Ff9Session.CancelButton, 101);
        Press(game, 0x20, 103);
        Press(game, Ff9Session.ConfirmButton, 107);
        Assert.Equal(3, game.Progress.Party.Members[0].Equipment[0]);
        Assert.Equal(1, game.Progress.ItemCount(0));
        Assert.Equal(1, game.Progress.ItemCount(2));
    }

    [Fact]
    public void StatusSheetsLockPartySwitchingRestoreAndCloseTogether()
    {
        using Ff9Resources resources = Installed();
        Ff9Session game = Open(resources, PartyAction.Status);
        Press(game, 0x40);
        Assert.Equal(0, game.State.Menu!.Character);
        Press(game, 0x400, 1047);
        Assert.Equal(1, game.State.Menu.Character);
        Press(game, Ff9Session.SelectButton, 682);
        for (int sheet = 1; sheet <= 6; sheet++)
        {
            Press(game, Ff9Session.ConfirmButton, 1047);
            Press(game, 0x800);
            Assert.Equal(sheet, game.State.Menu.StatusSheet);
            Assert.Equal(1, game.State.Menu.Character);
        }
        game = Ff9Session.Restore(resources, game.Capture());
        Assert.True(game.State.Menu!.HelpVisible);
        Assert.Equal(6, game.State.Menu.StatusSheet);
        Press(game, Ff9Session.SelectButton, 101);
        Press(game, Ff9Session.ConfirmButton, 1047);
        Assert.Equal(0, game.State.Menu.StatusSheet);
        Press(game, 0x800, 1047);
        Assert.Equal(0, game.State.Menu.Character);
        Press(game, Ff9Session.ConfirmButton, 1047);
        Press(game, Ff9Session.ConfirmButton, 1047);
        Press(game, Ff9Session.CancelButton, 1047);
        Assert.Equal(0, game.State.Menu.StatusSheet);
        Assert.Equal(PartyPage.Status, game.State.Menu.Page);
        Press(game, Ff9Session.CancelButton, 101);
        Assert.Equal(PartyPage.Main, game.State.Menu.Page);
        Assert.Equal(PartyAction.Status, game.State.Menu.Action);
    }

    [Fact]
    public void EquipmentShowsUnavailableSkillsAndStatusKeepsEarlierSheetsBehindTheActiveOne()
    {
        using Ff9Resources resources = Installed();
        Ff9Session game = Open(resources, PartyAction.Equipment);
        PartyMember hero = game.Progress.Party.Members[0];
        PartyLearning unavailable = Assert.Single(PartyMenu.EquipmentAbilities(resources.Party, hero, 112));
        Assert.Equal(25, unavailable.Ability);
        Assert.Equal(0, unavailable.Required);
        Assert.Null(hero.Learning(resources.Party, unavailable.Ability));
        Assert.Equal(new[] { 233, 197, 101 }, PartyMenu.EquipmentAbilities(resources.Party, hero, 194).Select(skill => skill.Ability));
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(1544, 1080);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Press(game, Ff9Session.ConfirmButton, 103);
        Press(game, 0x40, 103);
        Color[] gear = Draw();
        Press(game, Ff9Session.SelectButton, 682);
        Assert.False(gear.AsSpan().SequenceEqual(Draw()));
        Press(game, Ff9Session.ConfirmButton, 103);
        Color[] empty = Draw();
        Press(game, Ff9Session.SelectButton, 101);
        Assert.True(empty.AsSpan().SequenceEqual(Draw()));
        game = Open(resources, PartyAction.Status);
        hero = game.Progress.Party.Members[0];
        Color[] status = Draw();
        Press(game, Ff9Session.ConfirmButton, 1047);
        Color[] first = Draw();
        PartyWidget panel = resources.PartyHud("Status Container")["Ability Detail No1 Panel"];
        HudBox border = panel["Frame Background"]["Border"].Sprite.Bounds;
        int x = (int)Math.Round(target.Width / 2 + border.Center.X - border.Size.X / 2);
        int y = (int)Math.Round(target.Height / 2 - border.Center.Y);
        int edge = y * target.Width + x;
        Assert.False(status.AsSpan(edge, 24).SequenceEqual(first.AsSpan(edge, 24)));
        hero.AbilityPoints[0] = 1;
        Assert.False(first.AsSpan().SequenceEqual(Draw()));
        for (int sheet = 2; sheet <= 6; sheet++)
        {
            Press(game, Ff9Session.ConfirmButton, 1047);
            Color[] current = Draw();
            Assert.True(first.AsSpan(edge, 24).SequenceEqual(current.AsSpan(edge, 24)));
            hero.AbilityPoints[(sheet - 1) * 8] = 1;
            Assert.False(current.AsSpan().SequenceEqual(Draw()));
        }
        Color[] sheets = Draw();
        Press(game, Ff9Session.SelectButton, 682);
        Assert.False(sheets.AsSpan().SequenceEqual(Draw()));
        Press(game, Ff9Session.SelectButton, 101);
        Press(game, Ff9Session.CancelButton, 1047);
        Assert.True(status.AsSpan().SequenceEqual(Draw()));
        game.Progress.Party.Join(resources.Party, 0, false, 255, 255, 16);
        Press(game, Ff9Session.ConfirmButton, 1047);
        Color[] noSkills = Draw();
        Press(game, Ff9Session.CancelButton, 1047);
        Assert.False(noSkills.AsSpan().SequenceEqual(Draw()));

        Color[] Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(game, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    private static Ff9Resources Installed()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX menu resources.");
        return new Ff9Resources(path, "US");
    }

    private static Ff9Session Open(Ff9Resources resources, PartyAction action)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.Progress.Party.Slots = [0, -1, 1, -1];
        game.Machine.BindParty(game.Progress.Party.Slots);
        game.Progress.Inventory.Clear();
        game.State.Menu = new PartyMenu { Action = action };
        Press(game, Ff9Session.ConfirmButton, 103);
        Press(game, Ff9Session.ConfirmButton, 103);
        return game;
    }

    private static void Press(Ff9Session game, int button, int? cue = null)
    {
        List<int> cues = [];
        game.Sound += Collect;
        game.Tick(new FieldInput(button));
        game.Tick();
        game.Sound -= Collect;
        if (cue.HasValue)
        {
            Assert.Equal(cue.Value, Assert.Single(cues));
        }
        else
        {
            Assert.Empty(cues);
        }

        void Collect(FieldSound sound)
        {
            cues.Add(sound.Id);
        }
    }
}
