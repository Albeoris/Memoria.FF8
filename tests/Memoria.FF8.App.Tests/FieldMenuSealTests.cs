using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class FieldMenuSealTests
{
    [Theory]
    [InlineData(NativeCommandSeal.None, true, true, true, true)]
    [InlineData(NativeCommandSeal.Item, false, true, true, true)]
    [InlineData(NativeCommandSeal.Magic, true, false, true, true)]
    [InlineData(NativeCommandSeal.GuardianForce, true, true, false, true)]
    [InlineData(NativeCommandSeal.Save, true, true, true, false)]
    [InlineData(NativeCommandSeal.CommandAbility | NativeCommandSeal.Resurrection, true, true, true, true)]
    [InlineData((NativeCommandSeal)0xFF, false, false, false, false)]
    public void Each_seal_disables_its_original_menu_command(NativeCommandSeal seals, bool item, bool cast, bool ability, bool save)
    {
        NativeInputConfiguration input = new(NativeInputConfiguration.OriginalInitHash, 0x00020001 | ((uint)seals << 24), [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
        MenuData data = LiveMenuData.Build(new GameState { Scene = SceneKind.Field, InputConfiguration = input });
        data.SaveAvailable = true;
        MenuController menu = new(() => data, _ => Assert.Fail("Navigation should not execute a gameplay action."));
        menu.Open("main");

        Assert.Equal(item, Command("item").Enabled);
        Assert.Equal(ability, Command("ability").Enabled);
        Assert.Equal(save, Command("save").Enabled);
        Assert.True(Command("gf").Enabled);
        Assert.True(Command("junction").Enabled);
        Assert.True(Command("magic").Enabled);

        menu.Open("magic");
        Assert.Equal(cast, Command("magic-use").Enabled);
        Assert.True(Command("magic-stock").Enabled);
        Assert.True(Command("magic-exchange").Enabled);
        if (!cast)
        {
            menu.SelectEntry("magic", "magic-use", allowDisabled: true);
            menu.Navigate(MenuInput.Confirm);
            Assert.Equal("magic", menu.ScreenId);
        }
        Assert.Equal(!cast, NativeFieldMenuSeals.Blocks(PlayerActionKind.UseFieldMagic, input));
        Assert.Equal(!item, NativeFieldMenuSeals.Blocks(PlayerActionKind.UseFieldItem, input));
        Assert.Equal(!ability, NativeFieldMenuSeals.Blocks(PlayerActionKind.RefineItems, input));
        Assert.Equal(!ability, NativeFieldMenuSeals.Blocks(PlayerActionKind.OpenCallShop, input));
        Assert.False(NativeFieldMenuSeals.Blocks(PlayerActionKind.TransferMagic, input));

        MenuEntry Command(string id) => Assert.Single(menu.Entries, entry => entry.Id == id);
    }

    [Fact]
    public void Sealed_standalone_restores_and_rejects_actions_without_advancing_the_field()
    {
        string directory = TestResources.GameDirectory;
        string path = TestResources.FixturePath("App.Tests.FieldMenuSealTests.1");
        byte[] original = File.ReadAllBytes(path);
        GameSession session = new(PlayerStateLoader.Load(path, directory));
        using GameWorld world = new(session, directory);
        world.EnsureField();
        long frame = world.Events.Frame;
        Assert.Equal((byte)0xFF, session.InputConfiguration!.CommandRestrictions);
        Assert.Equal(0xFF, session.EventMemory.Read(243, 1).RequireExact());
        Assert.True(world.Events.CanOpenFieldMenu);

        using GameAssets assets = new(directory);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        MenuData data = LiveMenuData.Build(session.State, catalog: catalog);
        Assert.DoesNotContain(data.SupportedActions, kind => kind.StartsWith("magic-use:", StringComparison.Ordinal));
        Assert.Contains(data.Magic, spell => spell.SpellId is int id && catalog.IsFieldMagic(id));
        Assert.DoesNotContain(data.Items, item => item.NativeFieldUseSupported);
        GameState magicReleased = session.State with { InputConfiguration = session.InputConfiguration with { Options = session.InputConfiguration.Options & ~0x02000000u } };
        MenuData available = LiveMenuData.Build(magicReleased, catalog: catalog);
        Assert.Contains(available.SupportedActions, kind => kind.StartsWith("magic-use:", StringComparison.Ordinal));
        Assert.DoesNotContain(available.Items, item => item.NativeFieldUseSupported);
        Assert.True(catalog.IsFieldMagic(21, NativeCommandSeal.Resurrection));
        Assert.False(catalog.IsFieldMagic(24, NativeCommandSeal.Resurrection));

        NativeCharacterVitals vitals = session.CharacterVitals!;
        NativeEconomy inventory = session.Economy!;
        Assert.False(world.Apply(new PlayerAction(PlayerActionKind.UseFieldMagic, 1, "0:21:0")).Accepted);
        Assert.False(world.Apply(new PlayerAction(PlayerActionKind.UseFieldItem, 1, Quantity: 0)).Accepted);
        Assert.False(world.Apply(new PlayerAction(PlayerActionKind.RefineItems, 97, "0:0", Quantity: 1)).Accepted);
        Assert.Same(vitals, session.CharacterVitals);
        Assert.Same(inventory, session.Economy);
        Assert.Equal(frame, world.Events.Frame);
        Assert.Equal(original, File.ReadAllBytes(path));
    }
}
