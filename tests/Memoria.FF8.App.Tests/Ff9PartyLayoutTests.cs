using System.Text.Json;
using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9PartyLayoutTests
{
    [Fact]
    public void RepeatedWidgetLookupsReuseTheLoadedHierarchyWithoutPerFrameAllocations()
    {
        using Ff9Resources resources = Installed();
        PartyWidget main = resources.PartyHud("Main Menu Container");
        PartyWidget avatar = main["Characters Panel"]["Character 2"]["Avatar Background"];
        long start = GC.GetAllocatedBytesForCurrentThread();
        PartyWidget? last = null;
        for (int i = 0; i < 1000; i++)
        {
            last = main["Characters Panel"]["Character 2"]["Avatar Background"];
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Same(avatar, last);
        Assert.Equal(0, allocated);
    }

    [Theory]
    [InlineData(0, PartyAction.Equipment, 2)]
    [InlineData(1, PartyAction.Item, 0)]
    [InlineData(2, PartyAction.Status, 3)]
    [InlineData(3, PartyAction.Row, 4)]
    [InlineData(4, PartyAction.Support, 1)]
    [InlineData(5, PartyAction.Magic, 1)]
    [InlineData(6, PartyAction.Card, 5)]
    [InlineData(7, PartyAction.Config, 6)]
    public void SavedCommandsKeepTheirMeaningInTheOriginalList(int stored, PartyAction expected, int index)
    {
        PartyMenu menu = JsonSerializer.Deserialize<PartyMenu>($"{{\"Action\":{stored}}}")!;
        Assert.Equal(expected, menu.Action);
        Assert.Equal(index, menu.CommandIndex);
        Assert.Equal(PartyAction.Item, new PartyMenu().Action);
    }

    [Fact]
    public void MovingTheCursorOnAnUltrawideDisplayChangesOnlyTheInstalledCommandColumn()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [1, -1, -1, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu();
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(2580, 1080);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Color[] first = Render();
        session.State.Menu.Action = PartyAction.Magic;
        Color[] second = Render();
        PartyWidget panel = resources.PartyHud("Submenu Container")["SubMenu Panel"];
        IReadOnlyList<PartyWidget> rows = panel["Content Panel"]["Table"].Children;
        Assert.Equal(["Item", "Ability", "Equip", "Status", "Order", "Card", "Config"], rows.Select(row => row["Label"].Label.Caption));
        int left = target.Width / 2 + (int)(rows[0].Origin.X - rows[0].Bounds.Size.X / 2);
        int right = left + (int)rows[0].Bounds.Size.X;
        int top = target.Height / 2 - (int)(rows[0].Origin.Y + rows[0].Bounds.Size.Y / 2);
        int bottom = target.Height / 2 - (int)(rows[1].Origin.Y - rows[1].Bounds.Size.Y / 2);
        int changed = 0;
        for (int i = 0; i < first.Length; i++)
        {
            if (first[i] != second[i])
            {
                changed++;
                Assert.InRange(i % target.Width, left - 48, right + 1);
                Assert.InRange(i / target.Width, top - 1, bottom + 1);
            }
        }
        Assert.True(changed > 30000);
        foreach (PartyWidget slot in resources.PartyHud("Main Menu Container")["Characters Panel"].Children)
        {
            int x = target.Width / 2 + (int)slot.Origin.X;
            int y = target.Height / 2 - (int)slot.Origin.Y;
            Assert.True(first[y * target.Width + x].R > first[y * target.Width + 10].R);
        }

        Color[] Render()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    [Fact]
    public void KeyItemsAndFormationPreserveTheirSelectionAcrossRestore()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [1, -1, 0, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu();
        session.Progress.AddItem(256, 1);
        session.Progress.AddItem(258, 1);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.SpecialButton);
        Press(0x20);
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.Equal(PartyPage.KeyItems, session.State.Menu!.Page);
        Assert.Equal(2, session.State.Menu.Choices(resources.Party, session.Progress)[session.State.Menu.Cursor]);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(PartyPage.KeyItemDetails, session.State.Menu.Page);
        Press(Ff9Session.CancelButton);
        Assert.Equal(1, session.State.Menu.Cursor);
        Press(Ff9Session.CancelButton);
        Assert.Equal(PartyPage.ItemCommands, session.State.Menu.Page);
        Assert.Equal(2, session.State.Menu.Subcommand);
        Press(Ff9Session.CancelButton);
        Press(0x10);
        Press(0x10);
        Press(0x10);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(PartyPage.Order, session.State.Menu.Page);
        Press(0x40);
        session = Ff9Session.Restore(resources, session.Capture());
        Press(Ff9Session.ConfirmButton);
        Assert.Equal([-1, 1, 0, -1], session.Progress.Party.Slots);
        Assert.Equal(0, session.State.Menu!.Character);
        Press(Ff9Session.ConfirmButton);
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal([-1, 0, 1, -1], session.Progress.Party.Slots);
        Assert.Equal(1, session.State.Menu.Character);

        void Press(int button)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
        }
    }

    [Fact]
    public void HeldMovementOnlyRepeatsOnMenuPulsesAndCannotConfirmAnAction()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources);
        PartyMenu menu = new();
        session.State.Menu = menu;
        Ff9GameInput input = new();
        Runtime.InputFrame down = new(0, 1, false, false, false, false);
        input.Sample(down with { MenuVertical = 1 }, 0);
        session.Tick(input.Take());
        Assert.Equal(PartyAction.Magic, menu.Action);
        input.Sample(down, 0);
        session.Tick(input.Take());
        Assert.Equal(PartyAction.Magic, menu.Action);
        input.Sample(down with { MenuVertical = 1 }, 0);
        session.Tick(input.Take());
        Assert.Equal(PartyAction.Equipment, menu.Action);
        session.Tick(input.Take() with { MenuDirections = Ff9Session.ConfirmButton });
        Assert.Equal(PartyAction.Equipment, menu.Action);
        Assert.Equal(PartyPage.Main, menu.Page);
    }

    [Theory]
    [InlineData(PartyAction.Equipment, PartyPage.EquipCommands)]
    [InlineData(PartyAction.Magic, PartyPage.Ability)]
    [InlineData(PartyAction.Status, PartyPage.Status)]
    public void CharacterMenusReturnToCommandsAndRememberTheSelectedPartySlot(PartyAction action, PartyPage page)
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [1, -1, 0, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu { Action = action };
        Press(Ff9Session.ConfirmButton);
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(page, session.State.Menu.Page);
        session = Ff9Session.Restore(resources, session.Capture());
        Press(Ff9Session.CancelButton);
        Assert.Equal(PartyPage.Main, session.State.Menu!.Page);
        Assert.Equal(action, session.State.Menu.Action);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(PartyPage.Character, session.State.Menu.Page);
        Assert.Equal(2, session.State.Menu.SelectedSlot(session.Progress));

        void Press(int button)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
        }
    }

    [Fact]
    public void OrderCanStartOnAnEmptySlotAndStillSwapAfterRestoration()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [-1, 0, -1, 1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu { Action = PartyAction.Row };
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(0, session.State.Menu.SelectedSlot(session.Progress));
        session = Ff9Session.Restore(resources, session.Capture());
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal([0, -1, -1, 1], session.Progress.Party.Slots);
        Assert.Equal(PartyPage.Character, session.State.Menu!.Page);
        Assert.Equal(1, session.State.Menu.SelectedSlot(session.Progress));

        void Press(int button)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
        }
    }

    [Fact]
    public void MenuAudioFollowsTheAcceptedActionAndSilentFramesStaySilent()
    {
        using Ff9Resources resources = Installed();
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [1, -1, 0, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu();
        List<int> cues = [];
        session.Sound += sound => cues.Add(sound.Id);
        Press(Ff9Session.SelectButton, 682);
        Press(Ff9Session.SelectButton, 101);
        Press(0x40, 103);
        Press(Ff9Session.ConfirmButton, 103);
        Press(Ff9Session.ConfirmButton, 103);
        Assert.Equal(PartyPage.Ability, session.State.Menu.Page);
        Press(Ff9Session.ConfirmButton, 103);
        Assert.Equal(PartyPage.Magic, session.State.Menu.Page);
        Press(Ff9Session.ConfirmButton, 102);
        Assert.Equal(PartyPage.Magic, session.State.Menu.Page);
        Press(Ff9Session.CancelButton, 101);
        Press(0x800, 1047);
        Assert.Equal(1, session.State.Menu.Character);
        Press(0x20, 103);
        Press(Ff9Session.ConfirmButton, 103);
        Assert.Equal(PartyPage.Support, session.State.Menu.Page);
        Press(Ff9Session.ConfirmButton, 107);
        Assert.NotEqual(0UL, session.Progress.Party.Members[0].EquippedSupport);

        void Press(int button, int cue)
        {
            cues.Clear();
            session.Tick(new FieldInput(button));
            session.Tick();
            Assert.Equal(cue, Assert.Single(cues));
        }
    }

    [Theory]
    [InlineData("US", 2580, 1080)]
    [InlineData("UK", 640, 480)]
    [InlineData("GR", 640, 480)]
    [InlineData("FR", 960, 660)]
    [InlineData("ES", 960, 660)]
    [InlineData("IT", 960, 660)]
    [InlineData("JP", 1280, 720)]
    public void ArrangeAndEquipmentCommandsUseTheInstalledPanels(string language, int width, int height)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX menu resources.");
        using Ff9Resources resources = new(path, language);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.Party.Slots = [0, -1, -1, -1];
        session.Machine.BindParty(session.Progress.Party.Slots);
        session.State.Menu = new PartyMenu();
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(width, height);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Press(Ff9Session.ConfirmButton);
        Draw(PartyPage.Inventory);
        Press(Ff9Session.CancelButton);
        Color[] use = Draw(PartyPage.ItemCommands);
        Press(0x20);
        Assert.False(use.AsSpan().SequenceEqual(Draw(PartyPage.ItemCommands)));
        Press(Ff9Session.ConfirmButton);
        Color[] auto = Draw(PartyPage.Arrange);
        Press(0x40);
        Assert.False(auto.AsSpan().SequenceEqual(Draw(PartyPage.Arrange)));
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Press(0x20);
        Color[] picking = Draw(PartyPage.ArrangeTarget);
        session = Ff9Session.Restore(resources, session.Capture());
        Assert.True(picking.AsSpan().SequenceEqual(Draw(PartyPage.ArrangeTarget)));
        Press(Ff9Session.ConfirmButton);
        Assert.False(picking.AsSpan().SequenceEqual(Draw(PartyPage.ArrangeSource)));
        Press(Ff9Session.CancelButton);
        Press(0x20);
        session.Progress.AddItem(256, 1);
        Draw(PartyPage.ItemCommands);
        Press(Ff9Session.ConfirmButton);
        Color[] unread = Draw(PartyPage.KeyItems);
        Press(Ff9Session.ConfirmButton);
        Draw(PartyPage.KeyItemDetails);
        Press(Ff9Session.CancelButton);
        Assert.False(unread.AsSpan().SequenceEqual(Draw(PartyPage.KeyItems)));
        Press(Ff9Session.CancelButton);
        Press(Ff9Session.CancelButton);
        Press(0x40);
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        session.Progress.AddItem(132, 1);
        Press(0x20);
        Press(Ff9Session.SelectButton);
        Color[] before = Draw(PartyPage.EquipCommands);
        Press(Ff9Session.ConfirmButton);
        Assert.False(before.AsSpan().SequenceEqual(Draw(PartyPage.EquipCommands)));
        Press(0x20);
        Draw(PartyPage.EquipCommands);
        Press(Ff9Session.ConfirmButton);
        Press(0x40);
        Color[] preview = Draw(PartyPage.Gear);
        Assert.Equal(132, session.Progress.Party.Members[0].Equipment[1]);
        Press(Ff9Session.ConfirmButton);
        Assert.Equal(255, session.Progress.Party.Members[0].Equipment[1]);
        Assert.False(preview.AsSpan().SequenceEqual(Draw(PartyPage.Gear)));

        void Press(int button)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
        }

        Color[] Draw(PartyPage page)
        {
            Assert.Equal(page, session.State.Menu!.Page);
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target);
        }
    }

    private static Ff9Resources Installed()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX menu resources.");
        return new Ff9Resources(path, "US");
    }
}
