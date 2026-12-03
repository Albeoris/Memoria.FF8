using System.Globalization;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime;

/// <summary>Converts historical copied model rows to logical translation state before deserialization.</summary>
internal static class SnapshotModelPartMigration
{
    private static readonly string[] ModelActorFields = ["NativeAnimationHeader", "NativeAnimationBackup", "NativeEyes", "NativeFootstepSpecial", "NativeFootstepModelOrigin"];

    internal static void Apply(JsonObject saved)
    {
        List<(JsonObject Owner, string Key, JsonObject? Replacement)> replacements = [];
        List<JsonObject> historicalActors = [];
        foreach (string owner in new[] { nameof(GameState.EventState), nameof(GameState.DepartingFieldState) })
        {
            if (saved[owner] is not JsonObject events || events["Scene"] is not JsonObject scene)
            {
                continue;
            }
            int priorReplacements = replacements.Count;
            if (scene["ModelParts"] is JsonObject bank)
            {
                Collect(bank, owner + ".Scene.ModelParts", replacements);
            }
            if (events["Actors"] is JsonArray actors)
            {
                int priorActors = historicalActors.Count;
                historicalActors.AddRange(actors.OfType<JsonObject>().Where(actor => ModelActorFields.Any(field => !actor.ContainsKey(field))));
                if (priorActors != historicalActors.Count || priorReplacements != replacements.Count || !scene.ContainsKey("ModelParts"))
                {
                    if (events.ContainsKey("LegacyModelPresentation"))
                    {
                        throw new InvalidDataException(owner + ": legacy model migration provenance was already present.");
                    }
                    replacements.Add((events, "LegacyModelPresentation", new JsonObject { ["Version"] = 1 }));
                    if (!scene.ContainsKey("ModelParts"))
                    {
                        replacements.Add((scene, "ModelParts", null));
                    }
                }
            }
        }
        foreach ((JsonObject owner, string key, JsonObject? replacement) in replacements)
        {
            owner[key] = replacement;
        }
        foreach (JsonObject actor in historicalActors)
        {
            // Resource-aware restore completes the allocated actors after selecting the original field.
            foreach (string field in ModelActorFields)
            {
                actor.TryAdd(field, null);
            }
        }
    }

    private static void Collect(JsonObject bank, string path, List<(JsonObject Owner, string Key, JsonObject? Replacement)> replacements)
    {
        if (bank["Resources"] is JsonObject resources)
        {
            foreach ((string model, JsonNode? node) in resources)
            {
                if (node is not JsonObject resource || !new[] { "SourceHash", "SourceOffset", "Parts", "SkinFlags" }.Any(resource.ContainsKey))
                {
                    continue;
                }
                string address = path + ".Resources[" + model + "]";
                bool hasSkinFlags = resource.ContainsKey("SkinFlags");
                if (hasSkinFlags)
                {
                    RequireKeys(resource, address, "SourceHash", "SourceOffset", "Parts", "SkinFlags");
                }
                else
                {
                    RequireKeys(resource, address, "SourceHash", "SourceOffset", "Parts");
                }
                if (resource["SourceHash"] is not JsonValue hashValue || !hashValue.TryGetValue(out string? hash) || hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit))
                {
                    throw new InvalidDataException(address + ": invalid legacy resource provenance.");
                }
                ReadInteger(resource["SourceOffset"], address + ".SourceOffset", 0, int.MaxValue);
                JsonArray? flags = resource["SkinFlags"] as JsonArray;
                if (resource["Parts"] is not JsonArray rows || rows.Count > 1000 || hasSkinFlags && (flags is null || flags.Count > 1000))
                {
                    throw new InvalidDataException(address + ": legacy model tables must be bounded arrays.");
                }
                foreach (JsonNode? flag in flags ?? [])
                {
                    ReadInteger(flag, address + ".SkinFlags", ushort.MinValue, ushort.MaxValue);
                }
                JsonObject translations = new();
                for (int part = 0; part < rows.Count; part++)
                {
                    string rowAddress = address + ".Parts[" + part + "]";
                    if (rows[part] is not JsonArray { Count: 16 } row)
                    {
                        throw new InvalidDataException(rowAddress + ": expected sixteen signed native WORDs.");
                    }
                    int[] words = row.Select(word => ReadInteger(word, rowAddress, short.MinValue, short.MaxValue)).ToArray();
                    if (words[0] < 0 || words[1] < 0 || flags is not null && words[0] + words[1] > flags.Count || words[7] is not (0 or 1 or 4))
                    {
                        throw new InvalidDataException(rowAddress + ": invalid skin span or unsupported translation mode.");
                    }
                    // Earlier saves omit the registration cache. Current rendering takes skin bindings from the selected model definition.
                    for (int skin = words[0]; flags is not null && skin < words[0] + words[1]; skin++)
                    {
                        if (ReadInteger(flags[skin], address + ".SkinFlags", ushort.MinValue, ushort.MaxValue) != 0)
                        {
                            throw new InvalidDataException(rowAddress + ": selected legacy skin flags must retain their registration clears.");
                        }
                    }
                    if (words[7] == 0)
                    {
                        continue;
                    }
                    if (words[15] == 0)
                    {
                        throw new InvalidDataException(rowAddress + ": translated logical state requires a nonzero duration.");
                    }
                    translations[part.ToString(CultureInfo.InvariantCulture)] = new JsonObject
                    {
                        ["Counter"] = words[2],
                        ["StartX"] = words[4],
                        ["StartY"] = words[5],
                        ["StartZ"] = words[6],
                        ["TargetX"] = words[12],
                        ["TargetY"] = words[13],
                        ["TargetZ"] = words[14],
                        ["Duration"] = words[15],
                        ["Mode"] = words[7]
                    };
                }
                replacements.Add((resources, model, new JsonObject { ["Translations"] = translations }));
            }
        }
        if (bank["Draws"] is JsonObject draws)
        {
            foreach ((string actor, JsonNode? node) in draws)
            {
                if (node is not JsonObject draw || !draw.ContainsKey("SkinTranslations"))
                {
                    continue;
                }
                string address = path + ".Draws[" + actor + "]";
                RequireKeys(draw, address, "Frame", "ModelId", "SkinTranslations");
                if (draw["Frame"] is not JsonValue frameValue || !frameValue.TryGetValue(out long frame) || frame < 0)
                {
                    throw new InvalidDataException(address + ": invalid legacy draw frame.");
                }
                ReadInteger(draw["ModelId"], address + ".ModelId", 0, int.MaxValue);
                if (draw["SkinTranslations"] is not JsonObject skins || skins.Count > 1000)
                {
                    throw new InvalidDataException(address + ": legacy skin translations must be a bounded object.");
                }
                foreach ((string skin, JsonNode? offset) in skins)
                {
                    if (!int.TryParse(skin, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index is < 0 or >= 1000 || skin != index.ToString(CultureInfo.InvariantCulture) || offset is not JsonObject vector)
                    {
                        throw new InvalidDataException(address + ": invalid skin index or translation.");
                    }
                    RequireKeys(vector, address, "X", "Y", "Z");
                    foreach (string axis in new[] { "X", "Y", "Z" })
                    {
                        // Active displacement added two signed WORDs after interpolation.
                        ReadInteger(vector[axis], address + ".SkinTranslations." + axis, 2 * short.MinValue, 2 * short.MaxValue);
                    }
                }
                JsonObject migrated = new()
                {
                    ["Frame"] = frame,
                    ["ModelId"] = draw["ModelId"]!.DeepClone(),
                    ["SampleState"] = new JsonObject { ["Translations"] = new JsonObject() }
                };
                if (skins.Count != 0)
                {
                    migrated["LegacySkinTranslations"] = skins.DeepClone();
                }
                replacements.Add((draws, actor, migrated));
            }
        }
    }

    private static int ReadInteger(JsonNode? node, string path, int minimum, int maximum)
    {
        if (node is not JsonValue value || !value.TryGetValue(out int number) || number < minimum || number > maximum)
        {
            throw new InvalidDataException(path + ": expected an integer in the supported native range.");
        }
        return number;
    }

    private static void RequireKeys(JsonObject value, string path, params string[] keys)
    {
        if (value.Count != keys.Length || keys.Any(key => !value.ContainsKey(key)))
        {
            throw new InvalidDataException(path + ": expected the exact legacy model-part schema.");
        }
    }
}
