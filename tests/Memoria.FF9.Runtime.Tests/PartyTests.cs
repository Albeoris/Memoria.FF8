using System.Text.Json;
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
