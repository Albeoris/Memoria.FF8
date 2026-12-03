using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime;

internal static class SnapshotLegacyGuardianForceMigration
{
    internal static bool Apply(JsonObject saved, int originalVersion)
    {
        if (originalVersion != 0)
        {
            return false;
        }
        bool changed = false;
        foreach (JsonObject? vitals in new[] { saved["CharacterVitals"] as JsonObject, saved["EventState"]?["CharacterVitals"] as JsonObject, saved["DepartingFieldState"]?["CharacterVitals"] as JsonObject })
        {
            if (vitals?["GuardianForces"] is not JsonArray { Count: 16 } guardians)
            {
                continue;
            }

            ushort rows = 0;
            ushort fullLearnedBanks = 0;
            for (int id = 0; id < guardians.Count; id++)
            {
                if (guardians[id] is not JsonObject row)
                {
                    continue;
                }

                bool hasAbilityState = row.ContainsKey("AbilityProgress") || row.ContainsKey("Learning") || row.ContainsKey("ForgottenAbilities");
                ushort rowBit = checked((ushort)(1 << id));
                if (row["LearnedAbilities"] is JsonValue legacy)
                {
                    if (!legacy.TryGetValue(out ulong high) || row.ContainsKey("LearnedBank") || hasAbilityState)
                    {
                        throw new InvalidDataException("A legacy GF record must retain a single original learned mask.");
                    }
                    row.Remove("LearnedAbilities");
                    // The old record read native offsets 28–35, which are the upper learned bank.
                    row["LearnedBank"] = new JsonObject { ["Low"] = 0, ["High"] = high };
                }
                else if (row["LearnedBank"] is JsonObject && !hasAbilityState)
                {
                    fullLearnedBanks |= rowBit;
                }
                else
                {
                    continue;
                }

                row["AbilityProgress"] = new JsonArray(Enumerable.Range(0, 21).Select(_ => (JsonNode?)JsonValue.Create(0)).ToArray());
                row["Learning"] = byte.MaxValue;
                row["ForgottenAbilities"] = 0;
                rows |= rowBit;
            }
            if (rows == 0 && vitals.ContainsKey("MenuDefinitions"))
            {
                continue;
            }

            vitals.TryAdd("MenuDefinitions", null);
            vitals[nameof(NativeCharacterVitals.LegacyGuardianForceRows)] = rows;
            if (fullLearnedBanks != 0)
            {
                vitals[nameof(NativeCharacterVitals.LegacyGuardianForceFullLearnedBanks)] = fullLearnedBanks;
            }
            changed = true;
        }
        return changed;
    }
}
