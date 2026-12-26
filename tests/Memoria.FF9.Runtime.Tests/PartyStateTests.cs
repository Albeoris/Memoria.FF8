using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class PartyStateTests
{
    public static void Run(Ff9Resources resources)
    {
        PartyCatalog catalog = resources.Party;
        Ff9Session game = Ff9Session.NewGame(resources);
        GameProgress progress = game.Progress;
        PartyState party = progress.Party;
        party.Join(catalog, 5, false, 255, catalog.Categories[5], 5);
        party.Members[0].Hp = 17;
        party.Members[0].Mp = 8;
        party.Members[0].Status = 2;
        party.Members[0].Experience = 7;
        progress.Inventory[236]--;
        progress.Gil = 81;
        byte[] current = game.Capture();
        JsonNode legacy = JsonNode.Parse(current)!;
        foreach (JsonNode? member in legacy["Progress"]!["Party"]!["Members"]!.AsArray())
        {
            member!.AsObject().Remove(nameof(PartyMember.AbilityPoints));
            member.AsObject().Remove(nameof(PartyMember.BaseCharacterId));
        }

        GameProgress restored = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(legacy)).Progress;
        Require(restored.Party.Members[5] is { CharacterId: 5, BaseCharacterId: 8 }, "initial profile after menu replacement");
        Require(restored.Party.Members.All(member => member.AbilityPoints.Length == 48 && member.AbilityPoints.All(ap => ap == 0)), "absent AP initialization");
        Require(JsonSerializer.Serialize(progress) == JsonSerializer.Serialize(restored), "legacy progress preservation");
        restored.Party.Join(catalog, 0, false, 255, 255, 0);
        Require(restored.Party.Members[0].Abilities.Contains(101) && restored.Party.Members[0].Hp == 17, "first party change after restoration");

        party.Members[0].AbilityPoints[1] = catalog.Learnable[0][1].MaxAp;
        party.Join(catalog, 5, true, 255, 255, 5);
        GameProgress roundTrip = Ff9Session.Restore(resources, game.Capture()).Progress;
        Require(JsonSerializer.Serialize(progress) == JsonSerializer.Serialize(roundTrip), "recorded AP and base character preservation");
        roundTrip.Party.Join(catalog, 0, false, 255, 255, 0);
        Require(roundTrip.Party.Members[0].Abilities.Contains(catalog.Learnable[0][1].Id), "mastered ability after restoration");

        Reject(state => state.Slots = [0]);
        Reject(state => state.Slots[0] = state.Members.Length);
        Reject(state => state.Slots[1] = state.Slots[0]);
        Reject(state => state.Members[1].Slot = 0);
        Reject(state => state.Members[0].Equipment = []);
        Reject(state => state.Members[0].Equipment[0] = state.Members[0].Equipment[1]);
        Reject(state => state.Members[0].Equipment[1] = catalog.Items.Length);
        Reject(state => state.Members[0].Level = 0);
        Reject(state => state.Members[0].Hp = state.Members[0].MaxHp + 1);
        Reject(state => state.Members[0].Experience = -1);
        Reject(state => state.Members[0].AbilityPoints = [1]);
        Reject(state => state.Members[0].AbilityPoints[0] = 256);
        Reject(state => state.Members[0].BaseCharacterId = catalog.BaseStats.Length);

        void Reject(Action<PartyState> corrupt)
        {
            GameProgress copy = new();
            PartyState.Initialize(catalog, copy);
            PartyState invalid = copy.Party;
            corrupt(invalid);
            try
            {
                invalid.ValidateAndRestore(catalog);
            }
            catch (InvalidDataException)
            {
                return;
            }
            throw new InvalidDataException("A corrupt party save was accepted.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException($"Party restore check failed for {message}.");
        }
    }
}
