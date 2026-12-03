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
            for (int id = 0; id < guardians.Count; id++)
            {
                if (guardians[id] is not JsonObject row || row["LearnedAbilities"] is not JsonValue legacy)
                {
                    continue;
                }
                if (!legacy.TryGetValue(out ulong high) || row.ContainsKey("LearnedBank") || row.ContainsKey("AbilityProgress") || row.ContainsKey("Learning") || row.ContainsKey("ForgottenAbilities"))
                {
                    throw new InvalidDataException("A legacy GF record must retain a single original learned mask.");
                }
                row.Remove("LearnedAbilities");
                // The old record read native offsets 28–35, which are the upper learned bank.
                row["LearnedBank"] = new JsonObject { ["Low"] = 0, ["High"] = high };
                row["AbilityProgress"] = new JsonArray(Enumerable.Range(0, 21).Select(_ => (JsonNode?)JsonValue.Create(0)).ToArray());
                row["Learning"] = byte.MaxValue;
                row["ForgottenAbilities"] = 0;
                rows |= checked((ushort)(1 << id));
            }
            if (rows == 0 && vitals.ContainsKey("MenuDefinitions"))
            {
                continue;
            }

            vitals.TryAdd("MenuDefinitions", null);
            vitals[nameof(NativeCharacterVitals.LegacyGuardianForceRows)] = rows;
            changed = true;
        }
        return changed;
    }
}
