using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9PartyRenderingTests
{
    [Theory]
    [InlineData("US", "Front row", "Back row")]
    [InlineData("UK", "Front row", "Back row")]
    [InlineData("FR", "Rang avant", "Rang arrière")]
    [InlineData("GR", "Vordere Reihe", "Hintere Reihe")]
    [InlineData("IT", "Prima fila", "Seconda fila")]
    [InlineData("ES", "Fila delantera", "Fila trasera")]
    [InlineData("JP", "前列", "後列")]
    public void PartyRowLabelsFollowTheSelectedLanguage(string language, string front, string back)
    {
        Assert.Equal(front, Ff9Scene.PartyRowLabel(language, 1));
        Assert.Equal(back, Ff9Scene.PartyRowLabel(language, 0));
    }

    [Fact]
    public void ConfirmingRowChangeUpdatesTheMembersFirstLine()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX menu resources.");
        using Ff9Resources resources = new(path, "FR");
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [-1, 0, -1, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu { Action = PartyAction.Row };
        PartyMember hero = session.Progress.Party.Members[0];
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(640, 480);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();

        Confirm();
        Assert.Equal(PartyPage.Character, session.State.Menu?.Page);
        int row = hero.Row;
        Color[] first = DrawFirstLine();
        Confirm();
        Assert.Equal(row ^ 1, hero.Row);
        Assert.False(first.AsSpan().SequenceEqual(DrawFirstLine()));
        Confirm();
        Assert.Equal(row, hero.Row);
        Assert.True(first.AsSpan().SequenceEqual(DrawFirstLine()));

        void Confirm()
        {
            session.Tick(new FieldInput(Ff9Session.ConfirmButton));
            session.Tick();
        }

        Color[] DrawFirstLine()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            Color[] pixels = GpuTestDevice.Read(target);
            return Enumerable.Range(36, 24).SelectMany(y => pixels[(y * target.Width + 110)..(y * target.Width + 412)]).ToArray();
        }
    }

    [Fact]
    public void TreatmentAvailabilityMatchesTheResultOfConfirmingTheTarget()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX menu resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [-1, 0, -1, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        PartyMember hero = session.Progress.Party.Members[0];
        hero.Hp = 0;
        Check(236, false);
        Check(240, true);
        Check(240, false);
        hero.Status = 0x41;
        Check(236, false);
        Check(242, true);
        Check(242, false);
        Check(245, true);
        Check(236, true);
        hero.Hp = hero.MaxHp;
        hero.Mp = 0;
        Check(236, false);
        Check(238, true);
        hero.Mp = 0;
        Check(239, true);
        Check(239, false);
        Check(132, false);

        void Check(int item, bool allowed)
        {
            session.Progress.AddItem(item, 1);
            int count = session.Progress.ItemCount(item);
            PartyMenu menu = new() { Action = PartyAction.Item, Page = PartyPage.Target };
            menu.Cursor = Array.IndexOf(menu.Choices(resources.Party, session.Progress), item);
            session.State.Menu = menu;
            ulong random = session.Progress.Random.State;
            Assert.Equal(allowed, PartyMenu.CanUseItem(item, resources.Party, hero));
            Assert.Equal(random, session.Progress.Random.State);
            session.Tick(new FieldInput(Ff9Session.ConfirmButton));
            session.Tick();
            Assert.Equal(allowed ? count - 1 : count, session.Progress.ItemCount(item));
        }
    }

    [Theory]
    [InlineData("US", 320, 224)]
    [InlineData("UK", 640, 480)]
    [InlineData("FR", 960, 660)]
    [InlineData("GR", 640, 480)]
    [InlineData("IT", 960, 660)]
    [InlineData("ES", 960, 660)]
    [InlineData("JP", 1280, 720)]
    public void EquipmentPreviewAndTreatmentTargetsUseInstalledMenuData(string language, int width, int height)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX menu resources.");
        using Ff9Resources resources = new(path, language);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [0, -1, 2, 1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        PartyMember hero = session.Progress.Party.Members[0];
        PartyCatalog catalog = resources.Party;
        session.Progress.AddItem(132, 1);
        PartyMenu menu = new() { Action = PartyAction.Equipment, Page = PartyPage.Equipment, Slot = 1 };
        session.State.Menu = menu;
        menu.Cursor = Array.IndexOf(menu.Choices(catalog, session.Progress), 132);
        Assert.True(menu.Cursor >= 0);
        PartyLearning[] learning = PartyMenu.EquipmentAbilities(catalog, hero, 132);
        Assert.Equal(3, learning.Length);
        Assert.All(learning, skill => Assert.True(skill.Points == 0 && !skill.Mastered));
        Assert.Contains(learning, x => x.Ability < catalog.Abilities.Length);
        Assert.Contains(learning, x => x.Ability >= catalog.Abilities.Length);
        Assert.Empty(PartyMenu.EquipmentAbilities(catalog, hero, 255));
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(width, height);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();

        Rectangle skills = new(width * 2 / 3, height / 2, width / 3, height / 4);
        Color[] preview = Draw(skills);
        foreach (PartyLearning skill in learning)
        {
            int index = Array.FindIndex(catalog.Learnable[hero.MenuType], row => row.Id == skill.Ability);
            hero.AbilityPoints[index] = skill.Required / 2;
            Assert.Equal(skill.Required / 2, hero.Learning(catalog, skill.Ability)?.Points);
            Color[] partial = Draw(skills);
            Assert.False(preview.AsSpan().SequenceEqual(partial));
            hero.AbilityPoints[index] = skill.Required;
            Assert.True(hero.Learning(catalog, skill.Ability)?.Mastered);
            Color[] mastered = Draw(skills);
            Assert.False(partial.AsSpan().SequenceEqual(mastered));
            preview = mastered;
        }
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(PartyPage.Gear, menu.Page);
        Assert.Equal(132, hero.Equipment[1]);
        Assert.True(preview.AsSpan().SequenceEqual(Draw(skills)));
        session = Ff9Session.Restore(resources, session.Capture());
        hero = session.Progress.Party.Members[0];
        Assert.True(preview.AsSpan().SequenceEqual(Draw(skills)));

        int potions = session.Progress.ItemCount(236);
        menu = new PartyMenu { Action = PartyAction.Item, Page = PartyPage.Inventory };
        session.State.Menu = menu;
        menu.Cursor = Array.IndexOf(menu.Choices(catalog, session.Progress), 236);
        hero.Hp = 1;
        hero.Status = 1;
        session.Progress.Party.Members[2].Hp = 0;
        session.Progress.Party.Members[1].Status = 0x7f;
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(PartyPage.Target, menu.Page);
        Rectangle advice = new(width / 5, height / 6, width / 4, height / 10);
        Rectangle effects = new(width / 2, height / 6, width / 7, height / 10);
        Color[] blocked = Draw(advice);
        Color[] stone = Draw(effects);
        session = Ff9Session.Restore(resources, session.Capture());
        hero = session.Progress.Party.Members[0];
        Assert.True(stone.AsSpan().SequenceEqual(Draw(effects)));
        Assert.True(blocked.AsSpan().SequenceEqual(Draw(advice)));
        Assert.False(PartyMenu.CanUseItem(236, catalog, hero));
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(potions, session.Progress.ItemCount(236));
        hero.Status = 0x40;
        Assert.False(stone.AsSpan().SequenceEqual(Draw(effects)));
        Assert.True(blocked.AsSpan().SequenceEqual(Draw(advice)));
        hero.Status = 0;
        Assert.True(PartyMenu.CanUseItem(236, catalog, hero));
        Assert.False(blocked.AsSpan().SequenceEqual(Draw(advice)));
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(potions - 1, session.Progress.ItemCount(236));
        Assert.True(hero.Hp > 1);

        void Press(int buttons)
        {
            session.Tick(new FieldInput(buttons));
            session.Tick();
        }

        Color[] Draw(Rectangle area)
        {
            ulong random = session.Progress.Random.State;
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            Color[] pixels = GpuTestDevice.Read(target);
            Assert.Equal(random, session.Progress.Random.State);
            return Enumerable.Range(area.Y, area.Height).SelectMany(y => pixels[(y * width + area.X)..(y * width + area.Right)]).ToArray();
        }
    }
}
