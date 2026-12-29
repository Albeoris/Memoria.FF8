using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Memoria.FF9.Runtime.Tests;

internal static class PartyListTests
{
    private const int Confirm = Ff9Session.ConfirmButton;
    private const int Cancel = Ff9Session.CancelButton;

    internal static void Run(Ff9Resources resources)
    {
        TestItems(resources);
        TestKeys(resources);
        TestAbilities(resources);
        TestGreens(resources);
    }

    private static void TestItems(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.Progress.Inventory.Clear();
        game.Progress.AddItem(236, 1);
        game.Progress.AddItem(238, 1);
        game.Progress.AddItem(251, 1);
        game.State.Menu = new() { Page = PartyPage.Inventory };
        game.Progress.Party.Members[1].Hp = 1;
        Press(game, Confirm, 0x40, Confirm);
        Require(game.Progress.ItemCount(236) == 0 && game.Progress.Party.Members[1].Hp > 1, "the last potion went to the second member");
        game = Ff9Session.Restore(resources, game.Capture());
        PartyMenu menu = game.State.Menu!;
        Press(game, Confirm);
        Require(menu.Page == PartyPage.Inventory && menu.Choices(resources.Party, game.Progress).SequenceEqual([236, 238, 251]), "a spent item keeps its disabled cell after a restore");
        Press(game, 0x20, Confirm);
        Require(menu.Page == PartyPage.Target && menu.Character == 0, "the next item starts on the first target");
        Press(game, Cancel, 0x20, Confirm);
        Require(menu.Page == PartyPage.Inventory && game.Progress.ItemCount(251) == 1, "greens bypass the target selector and remain unused on a field");
        Press(game, Cancel, 0x80, 0x20, Confirm);
        Require(menu.Choices(resources.Party, game.Progress).SequenceEqual([238, 251]), "switching back from Key removes spent cells");
        for (int id = 0; id < 34; id++)
        {
            game.Progress.AddItem(id, 1);
        }
        menu.Cursor = 0;
        Press(game, 0x800);
        Require(menu.Cursor == 31, "inventory page down");
        Press(game, 0x400);
        Require(menu.Cursor == 15, "inventory page up");
        Press(game, Cancel, 0x20, Confirm, 0x40, Confirm, Confirm, 0x800);
        Require(menu is { Page: PartyPage.ArrangeTarget, Cursor: 15, Target: 31 }, "manual arrange preserves the source during a page jump");
    }

    private static void TestKeys(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.State.Menu = new() { Page = PartyPage.ItemCommands, Subcommand = 2 };
        game.Progress.ImportantItems.Clear();
        game.Progress.AddItem(256 + 80, 1);
        Press(game, Confirm, Confirm);
        Require(game.State.Menu.Page == PartyPage.KeyItems && game.State.Menu.Choices(resources.Party, game.Progress).SequenceEqual([-1]), "an empty visible key list cannot open a description");
        for (int id = 19; id >= 0; id--)
        {
            game.Progress.AddItem(256 + id, 1);
        }
        Press(game, 0x800, Confirm);
        Require(game.State.Menu is { Page: PartyPage.KeyItemDetails, Cursor: 19 } && game.Progress.ViewedImportantItems.Count == 0, "a key item remains new while its description is open");
        game = Ff9Session.Restore(resources, game.Capture());
        Press(game, Cancel, 0x80, Confirm, Confirm);
        Require(game.Progress.ViewedImportantItems.SetEquals([18, 19]), "both confirm and cancel acknowledge the selected description");
        game = Ff9NativeSave.Restore(resources, Ff9NativeSave.Capture(game), false);
        Require(game.Progress.ViewedImportantItems.SetEquals([18, 19]) && game.Progress.ImportantItems.Count == 21, "native key item ownership and read flags round trip independently");
        JsonNode snapshot = JsonNode.Parse(game.Capture())!;
        Require(snapshot["Progress"]!.AsObject().Remove("ViewedImportantItems"), "old save without a separate read list");
        game = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(snapshot));
        Require(game.Progress.ViewedImportantItems.SetEquals([18, 19]), "old imported snapshots recover read flags from native data");
        game.Progress.AddItem(256 + 18, 1);
        game.Progress.RemoveItem(256 + 19, 1);
        Require(game.Progress.ViewedImportantItems.Count == 0, "reissuing or removing an important item clears its read flag");
    }

    private static void TestAbilities(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.Progress.Party.Slots = [-1, 2, -1, -1];
        game.Machine.BindParty(game.Progress.Party.Slots);
        PartyMenu menu = game.State.Menu = new() { Page = PartyPage.Ability, Action = PartyAction.Magic };
        PartyMember caster = game.Progress.Party.Members[2];
        caster.Abilities = [1, 2, 192];
        caster.Mp = caster.MaxMp = 99;
        caster.Hp = 0;
        Press(game, Confirm);
        Require(menu.Page == PartyPage.Ability, "knockout disables Use");
        caster.Hp = 1;
        caster.Status = 8;
        Press(game, Confirm);
        Require(menu.Page == PartyPage.Ability, "silence disables Use");
        caster.Status = 0;
        game.Machine.Globals[227] = 1;
        Press(game, Confirm);
        Require(menu.Page == PartyPage.Ability, "a location can seal magic");
        game.Machine.Globals[227] = 0;
        Press(game, Confirm, 0x80, Confirm);
        Require(menu.Page == PartyPage.Magic && menu.Cursor == 7, "an unknown ability occupies a blank cell");
        Press(game, 0x800);
        Require(menu.Cursor == 23, "active ability page down");
        Press(game, 0x400, 0x80, 0x80, Confirm, 0x400);
        Require(menu.Page == PartyPage.MagicTarget && menu.Cursor == 9 && !menu.AllTargets, "one member cannot split a spell");
        JsonNode old = JsonNode.Parse(game.Capture())!;
        JsonObject savedMenu = old["Field"]!["Menu"]!.AsObject();
        savedMenu.Remove("CurrentListOrder");
        savedMenu.Remove("Lists");
        savedMenu["Cursor"] = 1;
        game = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(old));
        menu = game.State.Menu!;
        Press(game, Confirm);
        Require(menu.Cursor == 9 && game.Progress.Party.Members[2].Mp == 89, "an older compact cursor still casts the selected spell");
        Press(game, Cancel, Cancel, 0x20, Confirm, 0x800);
        Require(menu.Page == PartyPage.Support && menu.Cursor == 23, "support page down");
        Press(game, Cancel, 0x80, Confirm);
        Require(menu.Page == PartyPage.Magic && menu.Cursor == 9, "each ability list remembers its own cursor");
    }

    private static void TestGreens(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        byte[] globals = game.Machine.Globals;
        WriteUInt16LittleEndian(globals, 2540);
        globals[92] = 4;
        globals[100] = 1;
        WriteInt32LittleEndian(globals.AsSpan(64), 311341);
        WriteInt16LittleEndian(globals.AsSpan(67), -864);
        WriteInt32LittleEndian(globals.AsSpan(69), -191812);
        globals[72] = 28;
        game.ChangeField(9002);
        for (int i = 0; i < 20 && !game.State.UserControl; i++)
        {
            game.Tick();
        }
        Require(game.World!.TryProject(228, -818, out WorldLocation tracks) && tracks.Terrain.Topography == 3, "world tracks");
        game.State.Actors[game.Machine.ControlId].Position = (tracks.Position with { Y = -tracks.Position.Y }) * WorldGrid.FixedPointScale;
        Require(game.WorldPosition?.Terrain.Topography == 3, "the controlled actor stands on the tracks");
        game.Progress.Inventory.Clear();
        game.Progress.AddItem(251, 2);
        game.State.Menu = new() { Page = PartyPage.Inventory };
        game.Machine.Globals[191] = 1;
        game.Machine.Globals[181] = 0;
        game.Tick(new FieldInput(Confirm));
        Require(game.Machine.Globals[181] == 1 && game.Progress.ItemCount(251) == 1 && game.State.Menu?.ChocoboCallTicks == 45, "greens trigger the world event once");
        game = Ff9Session.Restore(resources, game.Capture());
        for (int i = 0; i < 45; i++)
        {
            game.Tick(new FieldInput(i % 2 == 0 ? Cancel : Confirm));
        }
        Require(game.State.Menu == null && game.Progress.ItemCount(251) == 1, "the restored call closes to the world without a second charge");
    }

    private static void Press(Ff9Session game, params int[] buttons)
    {
        foreach (int button in buttons)
        {
            game.Tick(new FieldInput(button));
            game.Tick();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException($"Party list check failed for {message}.");
        }
    }
}
