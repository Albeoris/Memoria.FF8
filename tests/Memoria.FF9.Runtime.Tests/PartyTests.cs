using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static class PartyTests
{
    public static void Run(string? gameRoot)
    {
        TestSlots();
        if (gameRoot is not null)
        {
            using Ff9Resources resources = new(gameRoot);
            TestInstalled(resources.Party);
            PartyStateTests.Run(resources);
            TestMenu(resources);
            TestArrange(resources);
            TestGearCommands(resources);
            TestSavedSelections(resources);
            TestFieldMagic(resources);
            PartyListTests.Run(resources);
            TestSupport(resources);
            TestSupportEquipment(resources);
            TestMessages(resources);
            BattleConfigurationTests.Run(resources);
        }
    }

    private static void TestFieldMagic(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.Progress.Party.Slots = [0, -1, 2, 1];
        game.Machine.BindParty(game.Progress.Party.Slots);
        game.State.UserControl = true;
        game.State.MenuEnabled = true;
        PartyMember caster = game.Progress.Party.Members[2];
        caster.Abilities = [1, 2, 3, 5, 6, 8, 9, 10, 11];
        caster.Mp = caster.MaxMp = 99;
        caster.Magic = 20;
        foreach (PartyMember member in PartyMenu.Members(game.Progress))
        {
            member.Hp = 1;
            member.MaxHp = 9999;
        }
        PartyMember first = game.Progress.Party.Members[0];
        first.Status = 1;
        Press(Ff9Session.MenuButton);
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Menu is { Page: PartyPage.Ability, Action: PartyAction.Magic }, "the ability menu selects use or equip");
        Press(Ff9Session.ConfirmButton);
        PartyMenu menu = game.State.Menu!;
        Require(menu.Page == PartyPage.Magic && menu.Character == 1, "caster selection in a sparse party");
        Require(menu.ChoicesFor(resources.Party, game.Progress, caster).SequenceEqual([1, 2, 3, 5, 6, 8, 9, 10]), "field-enabled abilities");
        int[] cells = menu.Choices(resources.Party, game.Progress);
        Require(cells.Take(8).All(id => id == -1) && menu.Cursor == 8 && cells[8] == 1 && cells[15] == 11 && cells.Contains(6) && cells.Contains(10), "the menu keeps unknown action cells and selects the first castable spell");
        caster.Status = 8;
        Press(Ff9Session.ConfirmButton);
        Require(menu.Page == PartyPage.Magic, "silence prevents casting");
        caster.Status = 0;
        Press(Ff9Session.ConfirmButton);
        ulong random = game.Progress.Random.State;
        Press(Ff9Session.ConfirmButton);
        Require(menu.Page == PartyPage.MagicTarget && first.Hp == 1 && caster.Mp == 99 && game.Progress.Random.State == random, "invalid target consumes neither an MP nor a random roll");
        Press(0x400);
        game = Ff9Session.Restore(resources, game.Capture());
        menu = game.State.Menu!;
        caster = game.Progress.Party.Members[2];
        first = game.Progress.Party.Members[0];
        Require(menu.AllTargets && menu.Target == 0 && menu.Character == 1, "restored party-wide target keeps its caster");
        GameplayRandom expected = new() { State = random };
        int casterHeal = Roll();
        int otherHeal = Roll();
        Press(Ff9Session.ConfirmButton);
        Require(first.Hp == 1 && caster.Hp == 1 + casterHeal && game.Progress.Party.Members[1].Hp == 1 + otherHeal, "per-recipient split healing");
        Require(game.Progress.Random.State == expected.State && caster.Mp == 93, "one MP payment and two rolls");
        Press(Ff9Session.SpecialButton);
        Require(!menu.AllTargets, "alternate target control");
        caster.EquippedSupport |= 1UL << (int)SupportAbility.Concentrate;
        first.Status = 0;
        first.Hp = 0;
        Select(5);
        Press(0x800);
        Require(!menu.AllTargets, "life stays single-target");
        Press(Ff9Session.ConfirmButton);
        Require(first.Hp == first.MaxHp * (first.Spirit + 5) / 50 && caster.Mp == 85, "concentrated life");
        first.Status = 0x1b;
        Select(8);
        Press(Ff9Session.ConfirmButton);
        Require(first.Status == 0x19 && caster.Mp == 81, "panacea removes venom");
        Select(9);
        Press(Ff9Session.ConfirmButton);
        Require(first.Status == 0x18 && caster.Mp == 73, "stona removes petrify");
        Select(10);
        Press(Ff9Session.ConfirmButton);
        Require(first.Status == 0 && caster.Mp == 53, "esuna removes persistent field ailments");
        Select(2);
        caster.Mp = 10;
        Press(Ff9Session.ConfirmButton);
        Require(menu.Page == PartyPage.Magic && caster.Mp == 0, "return to list when a repeat would overspend");
        Press(Ff9Session.ConfirmButton);
        Require(menu.Page == PartyPage.Magic, "insufficient MP cannot enter targeting");

        int Roll()
        {
            int power = caster.Magic + expected.Word() % (1 + ((caster.Level + caster.Magic) >> 3));
            return 16 * (power / 2);
        }

        void Select(int ability)
        {
            Press(Ff9Session.CancelButton);
            int[] options = menu.Choices(resources.Party, game.Progress);
            for (int i = 0; i < options.Length && options[menu.Cursor] != ability; i++)
            {
                Press(0x20);
            }
            Require(options[menu.Cursor] == ability, "known field spell");
            Press(Ff9Session.ConfirmButton);
            Require(menu.Page == PartyPage.MagicTarget, "new spell targets the first member");
        }

        void Press(int button)
        {
            game.Tick(new FieldInput(button));
            game.Tick();
        }
    }

    private static void TestSupportEquipment(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        PartyCatalog catalog = resources.Party;
        game.Progress.Party.Slots = [3, -1, -1, -1];
        game.Machine.BindParty(game.Progress.Party.Slots);
        PartyMember member = game.Progress.Party.Members[3];
        int hp = member.MaxHp;
        game.Progress.AddItem(194, 1);
        Equip(194);
        Require(member.ToggleSupport(catalog, SupportAbility.Hp10) && member.MaxHp == hp + hp / 10, "ability supplied by boots");
        Equip(255);
        Require(!member.HasSupport(SupportAbility.Hp10) && member.Capacity == member.MaxCapacity && member.MaxHp == hp, "removal drops unmastered support");

        Equip(194);
        int index = Array.FindIndex(catalog.Learnable[member.MenuType], row => row.Id == catalog.Abilities.Length + (int)SupportAbility.Hp10);
        member.AbilityPoints[index] = catalog.Learnable[member.MenuType][index].MaxAp;
        Require(member.ToggleSupport(catalog, SupportAbility.Hp10), "mastered support can be enabled");
        Equip(255);
        Require(member.HasSupport(SupportAbility.Hp10) && member.Capacity == member.MaxCapacity - 4, "removal preserves mastered support");

        void Equip(int id)
        {
            PartyMenu menu = new() { Page = id == 255 ? PartyPage.Gear : PartyPage.Equipment, Action = PartyAction.Equipment, Slot = 4, Subcommand = id == 255 ? 2 : 0 };
            menu.Cursor = id == 255 ? 0 : Array.IndexOf(menu.Choices(catalog, game.Progress), id);
            Require(menu.Cursor >= 0, "valid accessory selection");
            game.State.Menu = menu;
            game.Tick(default);
            game.Tick(new FieldInput(Ff9Session.ConfirmButton));
            Require(member.Equipment[4] == id, "accessory change through the party menu");
        }
    }

    private static void TestSupport(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        PartyCatalog catalog = resources.Party;
        game.Progress.Party.Slots = [3, -1, -1, -1];
        game.Machine.BindParty(game.Progress.Party.Slots);
        PartyMember member = game.Progress.Party.Members[3];
        member.Level = 30;
        Learn(SupportAbility.Hp10);
        Learn(SupportAbility.Hp20);
        game.Progress.Party.Join(catalog, 3, true, 255, 255, 255);
        member.Hp = member.MaxHp;
        int hp = member.MaxHp;
        int stones = member.Capacity;
        Require(member.ToggleSupport(catalog, SupportAbility.Hp10), "equip HP support");
        Require(member.ToggleSupport(catalog, SupportAbility.Hp20), "equip second HP support");
        int first = hp + hp / 10;
        Require(member.MaxHp == first + first / 5 && member.Hp == hp && member.Capacity == stones - 12, "stacked limits preserve health and charge both costs");
        Require(!member.ToggleSupport(catalog, SupportAbility.Mp20), "reject unavailable ability");
        game.State.Menu = new PartyMenu { Action = PartyAction.Support, Page = PartyPage.Support };
        int cursor = Array.IndexOf(game.State.Menu.Choices(catalog, game.Progress), (int)SupportAbility.Hp20);
        game.State.Menu.Cursor = cursor;
        game = Ff9Session.Restore(resources, game.Capture());
        member = game.Progress.Party.Members[3];
        Require(member.HasSupport(SupportAbility.Hp20) && game.State.Menu?.Cursor == cursor, "restore equipped support and selection");
        member.Hp = member.MaxHp;
        game.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(member.MaxHp == first && member.Hp == first && member.Capacity == stones - 4, "unequip clamps health and returns stones");

        void Learn(SupportAbility ability)
        {
            PartyAbility[] skills = catalog.Learnable[member.MenuType];
            int i = Array.FindIndex(skills, row => row.Id == catalog.Abilities.Length + (int)ability);
            member.AbilityPoints[i] = skills[i].MaxAp;
        }
    }

    private static void TestMessages(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        Require(resources.Catalog.Portraits.Count == 19 && resources.Catalog.Portraits.Distinct().Count() == 13, "portrait lookup by battle model");
        Require(resources.AbilityNames.Count == 192 && resources.SupportNames.Count == 64 && resources.CommandNames.Count == 48, "battle text bank lengths");
        GameProgress progress = game.Progress;
        progress.Names[0] = "A";
        progress.Names[1] = "B";
        progress.Party.Slots = [-1, 1, -1, -1];
        FieldResources field = new(0, "", [], null, null, null, new Dictionary<int, string> { [7] = "[TBLE=2]One\nTwo[ENDN]" });
        Dictionary<int, int> values = new() { [0] = 236, [1] = 1, [2] = 512, [3] = 256 };
        string line = progress.MessageText(resources, field, "[ZDNE] [PTY2] [ITEM=0] [NUMB=1] [TEXT=0,1] [DBTN=CIRCLE] [CBTN=CROSS]", values, code => code == "CIRCLE" ? "OK" : "Back");
        Require(line == $"A B {progress.ItemName(resources, 236)} 1 Two [OK] [Back]", "message tables, party aliases, items and bindings");
        Require(resources.Catalog.Icons.Count == 293 && resources.Catalog.TutorialIcons.Count == 2, "installed inline sprite banks");
        progress.Names[0] = "[ICON=0]";
        IReadOnlyList<MessagePart> parts = progress.MessageParts(resources, field, "[CENT=16,14,0][68C0D8][ZDNE][ICON=27][XTAB=9][YSUB=2][ICON=159][CHOO][DBTN=CIRCLE]", values, _ => "OK");
        Require(parts is
        [
            { Kind: MessagePartKind.Center, Value: 16 },
            { Kind: MessagePartKind.Color, Value: 0x68C0D8 },
            { Kind: MessagePartKind.Text, Text: "[ICON=0]" },
            { Kind: MessagePartKind.Icon, Value: 27 },
            { Kind: MessagePartKind.Tab, Value: 9 },
            { Kind: MessagePartKind.Vertical, Value: -2 },
            { Kind: MessagePartKind.Icon, Value: 159 },
            { Kind: MessagePartKind.Choice },
            { Kind: MessagePartKind.Button, Text: "OK" }
        ], "dialog format order and literal user names");
        Require(parts[6].Text == resources.InterfaceText["Miss"], "localized tutorial battle caption");
        string card = progress.ItemName(resources, 512);
        string key = progress.ItemName(resources, 256);
        Require(card.Length > 0 && key.Length > 0 && progress.MessageText(resources, field, "[ITEM=2] [ITEM=3]", values) == $"{card} {key}", "card and important item banks");
    }

    private static void TestMenu(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.State.UserControl = true;
        game.State.MenuEnabled = true;
        game.Progress.Party.Slots = [-1, 0, -1, -1];
        game.Machine.BindParty(game.Progress.Party.Slots);
        game.Progress.Inventory.Clear();
        game.Progress.AddItem(2, 1);
        game.Progress.AddItem(17, 1);
        int frame = game.State.Frame;
        Press(Ff9Session.MenuButton);
        Press(0x40);
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Menu is { Page: PartyPage.EquipCommands, Subcommand: 0 }, "equipment opens its command strip");
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Menu is { Page: PartyPage.Equipment } selection && selection.Choices(resources.Party, game.Progress).SequenceEqual([2]), "filter weapon list by character in a sparse party");
        game = Ff9Session.Restore(resources, game.Capture());
        Press(Ff9Session.ConfirmButton);
        PartyMember member = game.Progress.Party.Members[0];
        Require(member.Equipment[0] == 2 && member.Attack == resources.Party.Weapons[2].Power && game.Progress.ItemCount(1) == 1 && game.Progress.ItemCount(2) == 0, "equip and recover previous weapon after restore");
        Require(game.State.Frame == frame && game.Progress.ItemCount(17) == 1, "equipment keeps scripts suspended");
        Press(Ff9Session.CancelButton);
        Press(Ff9Session.CancelButton);
        Require(game.State.Menu is { Page: PartyPage.Main, Action: PartyAction.Equipment }, "equipment returns to its main command");
        Press(0x10);
        Press(0x10);
        game.Progress.AddItem(236, 2);
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Menu is { Page: PartyPage.Inventory, Subcommand: 0 }, "a nonempty inventory opens directly in Use");
        int potion = Array.IndexOf(game.State.Menu!.Choices(resources.Party, game.Progress), 236);
        for (int i = 0; i < potion; i++)
        {
            Press(0x20);
        }
        Press(Ff9Session.ConfirmButton);
        member.Hp = member.MaxHp;
        Press(Ff9Session.ConfirmButton);
        Require(game.Progress.ItemCount(236) == 2, "full health keeps potion");
        member.Hp = 1;
        game = Ff9Session.Restore(resources, game.Capture());
        Press(Ff9Session.ConfirmButton);
        member = game.Progress.Party.Members[0];
        Require(member.Hp == Math.Min(member.MaxHp, 101) && game.Progress.ItemCount(236) == 1 && member.Equipment[0] == 2, "field healing consumes one item and preserves equipment");
        Press(Ff9Session.CancelButton);
        Press(Ff9Session.CancelButton);
        Press(Ff9Session.CancelButton);
        Press(Ff9Session.CancelButton);
        Require(game.State.Menu == null && game.State.Frame > frame, "return to script execution");

        void Press(int mask)
        {
            game.Tick(new FieldInput(mask));
            game.Tick();
        }
    }

    private static void TestArrange(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.Progress.Party.Slots = [0, -1, -1, -1];
        game.Machine.BindParty(game.Progress.Party.Slots);
        game.State.Menu = new PartyMenu();
        game.Progress.Inventory.Clear();
        game.Progress.AddItem(238, 3);
        game.Progress.AddItem(240, 1);
        game.Progress.AddItem(236, 4);
        game.Progress.AddItem(237, 2);
        game.Progress.RemoveItem(240, 1);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.CancelButton);
        Press(0x20);
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Menu.Page == PartyPage.Arrange, "Arrange opens the Auto and Manual dialog");
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Press(0x40);
        Require(game.State.Menu is { Page: PartyPage.ArrangeTarget, Cursor: 0, Target: 2 }, "Manual selects two occupied stacks in the same column");
        game = Ff9Session.Restore(resources, game.Capture());
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Menu is { Page: PartyPage.ArrangeSource, Cursor: 2 } && game.Progress.Inventory.Keys.SequenceEqual([237, 240, 236, 238]), "Manual exchanges whole stacks across a vacancy after restore");
        Require(game.Progress.ItemCount(238) == 3 && game.Progress.ItemCount(237) == 2, "exchanged stacks retain their quantities");
        game.Progress.AddItem(242, 1);
        Require(game.Progress.Inventory.Keys.SequenceEqual([237, 242, 236, 238]), "a new pickup still fills the first vacancy");
        game.Progress.RemoveItem(242, 1);
        Press(Ff9Session.ConfirmButton);
        Press(0x80);
        Press(Ff9Session.CancelButton);
        Require(game.State.Menu!.Cursor == 1 && game.State.Menu.Choices(resources.Party, game.Progress).SequenceEqual([237, 236, 238]), "cancel returns to the destination cell without swapping");
        Press(Ff9Session.CancelButton);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(game.State.Menu.Page == PartyPage.ItemCommands && game.Progress.Inventory.Keys.SequenceEqual([236, 237, 238]), "Auto compacts and sorts the stored stacks");
        Press(0x80);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        game.Progress.Party.Members[0].Hp = 1;
        Press(Ff9Session.ConfirmButton);
        Require(game.Progress.ItemCount(236) == 3 && game.Progress.Party.Members[0].Hp > 1, "Use consumes the first sorted item");

        void Press(int mask)
        {
            game.Tick(new FieldInput(mask));
            game.Tick();
        }
    }

    private static void TestGearCommands(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.Progress.Party.Slots = [0, -1, 1, -1];
        game.Machine.BindParty(game.Progress.Party.Slots);
        game.State.Menu = new PartyMenu { Action = PartyAction.Equipment };
        game.Progress.Inventory.Clear();
        foreach (int id in new[] { 17, 7, 4, 116, 132, 90, 154, 194, 192 })
        {
            game.Progress.AddItem(id, 1);
        }
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.SpecialButton);
        Require(game.State.Menu.Page == PartyPage.Ability, "equipment shortcut opens abilities");
        Press(Ff9Session.SpecialButton);
        Press(0x20);
        Press(Ff9Session.ConfirmButton);
        PartyMember hero = game.Progress.Party.Members[0];
        Require(game.State.Menu is { Page: PartyPage.EquipCommands, Subcommand: 1 } && hero.Equipment.SequenceEqual([4, 132, 90, 154, 194]), "Optimize uses compatible equipment levels and the first stack on ties");
        Require(hero.Attack == resources.Party.Weapons[4].Power && game.Progress.ItemCount(1) == 1 && game.Progress.ItemCount(4) == 0 && game.Progress.ItemCount(192) == 1, "Optimize updates stats and returns worn items once");
        Press(Ff9Session.ConfirmButton);
        Require(hero.Equipment[4] == 194 && game.Progress.ItemCount(194) == 0, "Optimize retains an equally strong item");
        Press(0x20);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(hero.Equipment[0] == 4 && game.Progress.ItemCount(4) == 0, "Off cannot remove a weapon");
        Press(0x40);
        game = Ff9Session.Restore(resources, game.Capture());
        Press(Ff9Session.ConfirmButton);
        hero = game.Progress.Party.Members[0];
        Require(game.State.Menu is { Page: PartyPage.Gear, Subcommand: 2 } && hero.Equipment[1] == 255 && game.Progress.ItemCount(132) == 1, "Off continues on the chosen part after restore");
        Press(Ff9Session.ConfirmButton);
        Require(game.Progress.ItemCount(132) == 1, "an empty slot yields no item");
        game.Progress.AddItem(90, 99);
        Press(0x40);
        Press(Ff9Session.ConfirmButton);
        Require(hero.Equipment[2] == 90 && game.Progress.ItemCount(90) == 99, "Off preserves the equipped item when the stack is full");

        void Press(int mask)
        {
            game.Tick(new FieldInput(mask));
            game.Tick();
        }
    }

    private static void TestSavedSelections(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.Progress.Party.Slots = [0, -1, -1, -1];
        game.Machine.BindParty(game.Progress.Party.Slots);
        game.Progress.Inventory.Clear();
        game.Progress.AddItem(238, 2);
        game.Progress.AddItem(236, 1);
        game.Progress.Party.Members[0].Hp = 1;
        game.State.Menu = new PartyMenu { Page = PartyPage.Target };
        Resume();
        Require(game.Progress.ItemCount(236) == 0 && game.Progress.ItemCount(238) == 2 && game.Progress.Party.Members[0].Hp > 1, "restored sorted cursor still selects the original potion");
        game.Progress.AddItem(4, 1);
        game.Progress.AddItem(7, 1);
        game.State.Menu = new PartyMenu { Page = PartyPage.Equipment, Action = PartyAction.Equipment };
        Resume();
        Require(game.Progress.Party.Members[0].Equipment[0] == 4, "restored equipment selection keeps its item when level order differs");
        game.State.Menu = new PartyMenu { Page = PartyPage.Equipment, Action = PartyAction.Equipment, Slot = 1 };
        Resume();
        Require(game.Progress.Party.Members[0].Equipment[1] == 255 && game.Progress.ItemCount(112) == 1, "a saved Off list entry resumes as the Off command");

        void Resume()
        {
            JsonNode save = JsonNode.Parse(game.Capture())!;
            Require(save["Field"]!["Menu"]!.AsObject().Remove("Subcommand"), "remove the new command selection from the prior save");
            game = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(save));
            game.Tick(new FieldInput(Ff9Session.ConfirmButton));
            game.Tick();
        }
    }

    private static void TestSlots()
    {
        PartyState party = new()
        {
            Members = Enumerable.Range(0, 9).Select(slot => new PartyMember { Slot = slot }).ToArray()
        };
        party.Members[5].SerialId = 14;
        party.Members[6].SerialId = 15;
        party.Members[7].SerialId = 16;
        party.Members[8].SerialId = 18;
        Require(party.Find(8)?.Slot == 8 && party.Find(9)?.Slot == 5 && party.Find(11)?.Slot == 7 && party.Find(255) is null, "event character aliases");
        Require(party.TryAdd(9) && party.Contains(9) && !party.Contains(5) && !party.TryAdd(9), "guest and permanent identities");
        Require(party.TryAdd(10) && party.TryAdd(11) && !party.TryAdd(8), "full party");
        party.Remove(10);
        Require(party.Slots.SequenceEqual(new[] { 0, 5, -1, 7 }) && party.TryAdd(8) && party.Slots[2] == 8, "remove and reuse the empty slot");
        party.SetReserve((1 << 10) | (1 << 2));
        Require(party.Members.Where(member => member.Available).Select(member => member.Slot).SequenceEqual(new[] { 2, 6 }), "reserve guest mask");
        Require(party.Contains(11) && party.Contains(8), "reserve list is separate from the active party");
        party.SetSlot(3, 255);
        Require(party.Slots[3] == -1, "empty party sentinel");
    }

    private static void TestInstalled(PartyCatalog catalog)
    {
        Require(catalog.Items.Length == 256 && catalog.Weapons.Length == 88 && catalog.Armor.Length == 136 && catalog.ItemEffects.Length == 32, "item tables");
        Require(catalog.Abilities.Length == 192 && catalog.Support.Length == 64 && catalog.Commands.Length == 48, "action tables");
        Require(catalog.Commands[1].Ability == 176 && catalog.Commands[2].Ability == 177 && catalog.Commands[25].Abilities[0] == 101, "attack, steal and skill menu");
        Require(catalog.Commands[15] is { Type: 3, Count: 88, Ability: 190, Abilities.Length: 0 }, "throw inventory range");
        Require(catalog.TranceMenus[0][1] == 26 && catalog.TranceMenus[8][2] == 255, "trance command initialization");
        GameProgress progress = new();
        PartyState.Initialize(catalog, progress);
        Require(progress.Gil == 500 && progress.Inventory.Count == 7 && progress.Inventory[236] == 7 && progress.Inventory[253] == 1, "starting wallet and items");
        PartyState party = progress.Party;
        Require(party.Slots.SequenceEqual(new[] { 0, 1, 2, 3 }) && party.Members.Length == 9 && !party.Members[8].Available, "player initialization");
        PartyMember leader = party.Members[0];
        Require(leader is { Hp: 105, Mp: 36, Attack: 12, Defense: 6, Evasion: 5, MagicDefense: 6, MagicEvasion: 3, SerialId: 0 }, "initial level, weapon and armor");
        Require(leader.Equipment[0] == 1 && leader.Commands.SequenceEqual(new[] { 1, 2, 25, 14 }) && leader.Abilities.Contains(101), "weapon-taught ability");
        Require(catalog.Weapons[leader.Equipment[0]].Power == leader.Attack && catalog.Abilities[catalog.Commands[2].Ability].Program > 0, "command and weapon resolution");
        party.Remove(1);
        party.Remove(2);
        party.Remove(3);
        party.Join(catalog, 0, false, 255, 255, 16);
        Require(leader.Commands[1] == catalog.Menus[16][0] && leader.Abilities.Length == 0, "event-only command preset");
        Require(party.TryAdd(9) && party.TryAdd(10) && party.TryAdd(11), "guest recruitment");
        leader.Hp = 17;
        progress.Inventory[236]--;
        GameProgress restored = JsonSerializer.Deserialize<GameProgress>(JsonSerializer.Serialize(progress)) ?? throw new InvalidDataException("Party round trip failed.");
        restored.Party.Join(catalog, 0, false, 255, 255, 0);
        Require(restored.Party.Contains(11) && restored.Party.Members[0] is { Hp: 17, MaxHp: 105 } && restored.Party.Members[0].Abilities.Contains(101) && restored.Inventory[236] == 6, "post-restore command refresh");
        restored.Party.Join(catalog, 11, false, 255, 255, 255, 1500);
        Require(restored.Party.Find(11)?.SerialId == 17, "scenario-specific model");
        restored.Party.SetReserve(1);
        restored.Party.Members[0].Level = 4;
        restored.Party.Join(catalog, 5, true, 5, catalog.Categories[5], 5);
        Require(restored.Party.Contains(5) && !restored.Party.Contains(9) && restored.Party.Members[5] is { Level: 4, SerialId: 9 }, "permanent replacement and average level");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException($"Party check failed for {message}.");
        }
    }
}
