using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime;

/// <summary>Completes absent saved properties from the same initial state used by New Game.</summary>
internal static class SnapshotDefaults
{
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonObject> ColdDefaults = new();

    internal static GameState Deserialize(Stream stream, JsonSerializerOptions options, Func<NativeLimitProgress>? initializeLegacyAngelo = null)
    {
        JsonDocumentOptions documentOptions = new()
        {
            AllowDuplicateProperties = options.AllowDuplicateProperties,
            AllowTrailingCommas = options.AllowTrailingCommas,
            CommentHandling = options.ReadCommentHandling,
            MaxDepth = options.MaxDepth
        };
        using JsonDocument document = JsonDocument.Parse(stream, documentOptions);
        JsonElement payload = document.RootElement;
        if (payload.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected a saved game object.");
        }
        JsonObject saved = JsonObject.Create(payload, new JsonNodeOptions { PropertyNameCaseInsensitive = options.PropertyNameCaseInsensitive })!;
        int originalVersion = SnapshotMigrations.ReadVersion(saved);
        bool historical = originalVersion < GameState.CurrentSnapshotSchemaVersion;
        bool savedFieldBars = saved.ContainsKey(nameof(GameState.FieldBars));
        bool legacyVariables = historical && SnapshotFieldVariableMigration.Matches(saved);
        if (legacyVariables)
        {
            SnapshotFieldVariableMigration.Prepare(saved, options);
        }
        if (originalVersion < GameState.CurrentSnapshotSchemaVersion)
        {
            CompleteHistoricalPlaytime(saved, options);
            CompleteLegacyCardInventories(saved, options);
            CompleteHistoricalPendingFieldCrtRandom(saved, options);
            foreach (JsonObject field in new[] { saved["EventState"] as JsonObject, saved["DepartingFieldState"] as JsonObject }.OfType<JsonObject>())
            {
                if (field["Dialogues"] is JsonArray dialogues && dialogues.OfType<JsonObject>().Any(dialogue => !dialogue.ContainsKey("NativeWindow") && dialogue["CanConfirm"]?.GetValue<bool>() != false))
                {
                    field.TryAdd("LegacyOpenDialogueWindows", true);
                }
                if (!field.ContainsKey("NativeDialogueMaskVersion") && field["Fibers"] is JsonArray fibers && fibers.OfType<JsonObject>().Any(fiber => fiber["WaitReason"] is JsonValue reason && reason.TryGetValue(out string? wait) && wait is "Frames" or "Dialogue"))
                {
                    field.TryAdd("LegacyFieldConsumers", true);
                }
            }
        }
        // The versioned migrations, including initial owner completion, only mutate older saves.
        bool modified = originalVersion < GameState.CurrentSnapshotSchemaVersion || saved[nameof(GameState.RequiresLegacyLimitInitialization)]?.GetValue<bool>() == true;
        bool requiresLegacyLimitInitialization = SnapshotLimitProgressMigration.Apply(saved, options, originalVersion, initializeLegacyAngelo);
        SnapshotMigrations.Apply(saved, options);
        modified |= SnapshotLegacyGuardianForceMigration.Apply(saved, originalVersion);
        modified |= CompleteStatBonusPolicy(saved);
        if (saved["GameplayPreferences"] is JsonObject preferences && new[] { "SharedMagicStock", "InfiniteMagic" }.Any(flag => preferences[flag] is JsonValue value && value.TryGetValue(out bool enabled) && enabled) && saved["CharacterVitals"] is JsonObject vitals && !vitals.ContainsKey("MagicSystem"))
        {
            throw new InvalidDataException("Enabled magic rules require their saved magic-system owner.");
        }
        modified |= CompleteSelphieCardSlots(saved);
        modified |= CompleteBattleRule(saved, nameof(GameplayPreferences.InvincibilityOncePerBattle));
        modified |= CompleteTripleTriadSettings(saved, options);
        modified |= PreserveHistoricalWorldGlobals(saved);
        PendingScriptedWorldEndpoint? endpoint = PendingScriptedWorldEndpoint.Detach(saved, options);
        modified |= endpoint is not null;
        // Execution snapshots require their saved counters and matching retained-memory copies verbatim.
        if (saved["Battle"] is JsonObject existingBattle && !IsIdleBattle(existingBattle))
        {
            return ReadState(payload, saved, options, modified) with { PendingScriptedWorldEndpoint = endpoint };
        }
        JsonObject defaults = ColdDefaults.GetValue(options, CreateColdDefaults);
        modified |= Complete(saved, defaults);

        // A live battle is a continuation, not a new process. Its missing execution state must remain invalid.
        if (saved["Battle"] is JsonObject battle)
        {
            JsonObject retained = defaults["NativeBattleMemory"]!.AsObject();
            modified |= CompleteProperty(battle, "NativeEffectMemory", retained["EffectMemory"]);
            if (battle["Definition"] is JsonObject definition)
            {
                modified |= CompleteProperty(definition, "NativeRetainedMemory", retained);
            }
        }

        SnapshotMigrations.CompleteInitialOwners(saved, options, originalVersion);
        GameState state = ReadState(payload, saved, options, modified);
        if (historical)
        {
            state = SnapshotFieldBarsMigration.Complete(state, savedFieldBars, options);
        }
        if (legacyVariables)
        {
            state = SnapshotFieldVariableMigration.Complete(state, saved, options);
        }
        if (historical)
        {
            state = SnapshotNativeInputMigration.Complete(state, saved, options);
        }
        return state with { RequiresLegacyLimitInitialization = requiresLegacyLimitInitialization, LegacyLimitSource = requiresLegacyLimitInitialization && saved[nameof(GameState.LimitProgress)] is JsonObject limits ? JsonSerializer.SerializeToElement(limits, options) : null, PendingScriptedWorldEndpoint = endpoint };
    }

    private static GameState ReadState(JsonElement payload, JsonObject completed, JsonSerializerOptions options, bool modified)
    {
        // Current, complete saves can deserialize directly from the original UTF-8 payload.
        GameState? state = modified ? completed.Deserialize<GameState>(options) : payload.Deserialize<GameState>(options);
        return state ?? throw new JsonException("Empty checkpoint.");
    }

    private static void CompleteHistoricalPlaytime(JsonObject saved, JsonSerializerOptions options)
    {
        if (!saved.ContainsKey("Playtime") && saved["ExamTimer"]?["ClockCalls"] is JsonValue calls && calls.TryGetValue(out long clockCalls))
        {
            saved["Playtime"] = JsonSerializer.SerializeToNode(NativePlaytimeState.FromColdProcess().AdvanceTo(clockCalls), options);
        }
    }

    private static void CompleteLegacyCardInventories(JsonObject saved, JsonSerializerOptions options)
    {
        NativeCardInventory? initial = null;
        foreach (JsonObject owner in new[] { saved, saved["EventState"] as JsonObject, saved["DepartingFieldState"] as JsonObject }.OfType<JsonObject>())
        {
            if (owner["CardInventory"] is JsonObject cards && cards["Rule"] is JsonValue rule &&
                rule.TryGetValue(out string? marker) && marker == NativeCardInventoryMigration.LegacyInitializationRule)
            {
                initial ??= NativeCardInventory.CreateNewGame();
                cards["Rule"] = NativeCardInventory.InitializationRule;
                cards.TryAdd("TripleTriadRandomState", initial.TripleTriadRandomState);
                cards.TryAdd("TripleTriadStatistics", JsonSerializer.SerializeToNode(initial.TripleTriadStatistics, options));
                cards.TryAdd("CollectionFlags", initial.CollectionFlags);
            }
        }
    }

    private static void CompleteHistoricalPendingFieldCrtRandom(JsonObject saved, JsonSerializerOptions options)
    {
        if (saved["CrtRandom"] is not null || saved["EventState"] is not null || saved["Battle"] is not null ||
            saved["Scene"] is not JsonValue scene || !(scene.TryGetValue(out string? sceneName) && sceneName == nameof(SceneKind.Field) || scene.TryGetValue(out int sceneId) && sceneId == (int)SceneKind.Field) ||
            saved["DepartingFieldState"] is not JsonObject departing || departing["TransitionRequested"] is not JsonValue request || !request.TryGetValue(out bool requested) || !requested ||
            departing["Scene"] is not JsonObject departingScene || departingScene["WorldTransitionRequest"] is not null || departingScene["NativeEyeProcess"] is not null)
        {
            return;
        }

        // A historical pending arrival has no retained destination blink phase or recorded CRT stream.
        // Its first native registration starts the previously unrecorded process at the cold seed.
        saved["CrtRandom"] = JsonSerializer.SerializeToNode(NativeCrtRandomState.FromColdProcess(), options);
    }

    private static bool CompleteStatBonusPolicy(JsonObject saved)
    {
        bool enabled = saved["GameplayPreferences"]?["Tuning"]?["LevelBasedStatBonuses"]?.GetValue<bool>() == true;
        bool modified = false;
        foreach (JsonObject? owner in new[] { saved["CharacterVitals"] as JsonObject, saved["EventState"]?["CharacterVitals"] as JsonObject, saved["DepartingFieldState"]?["CharacterVitals"] as JsonObject })
        {
            if (enabled && owner is not null && !owner.ContainsKey("LevelBasedStatBonuses"))
            {
                owner["LevelBasedStatBonuses"] = true;
                modified = true;
            }
        }
        if (saved["Battle"]?["Definition"] is JsonObject battle && battle["Tuning"]?["LevelBasedStatBonuses"]?.GetValue<bool>() == true && battle["Combatants"] is JsonArray combatants)
        {
            foreach (JsonNode? actor in combatants)
            {
                if (actor?["NativePlayerStatRules"] is JsonObject rules && !rules.ContainsKey("LevelBasedStatBonuses"))
                {
                    rules["LevelBasedStatBonuses"] = true;
                    modified = true;
                }
            }
        }
        return modified;
    }

    private static JsonObject CreateColdDefaults(JsonSerializerOptions options)
    {
        GameSession initial = GameSession.CreateColdProcess();
        JsonObject defaults = JsonSerializer.SerializeToNode(initial.State, options)!.AsObject();
        JsonObject effects = defaults[nameof(GameState.NativeBattleMemory)]![nameof(NativeBattleRetainedMemory.EffectMemory)]!.AsObject();
        effects.Remove(nameof(NativeBattleEffectMemory.Sigh46));
        SnapshotRetainedEffectMigration.ExcludeFromDefaults(effects);
        return defaults;
    }

    private static bool PreserveHistoricalWorldGlobals(JsonObject saved)
    {
        bool modified = false;
        if (saved["WorldProcess"] is JsonObject worldProcess && worldProcess["MainLoopCallbacks"] is JsonValue callbacks && callbacks.TryGetValue(out long count) && count > 0)
        {
            // A historical process has no cold-start proof for newly retained presentation globals.
            foreach (string owner in new[] { "PreviousContactC76784", "WaterStepEdges2045C7C", nameof(NativeWorldProcess.FootstepSoundEdges) })
            {
                if (!worldProcess.ContainsKey(owner))
                {
                    worldProcess[owner] = null;
                    modified = true;
                }
            }
        }
        return modified;
    }

    internal static bool CompleteSelphieCardSlots(JsonObject saved) => CompleteBattleRule(saved, nameof(GameplayPreferences.SelphieCardSlots));

    private static bool CompleteBattleRule(JsonObject saved, string key)
    {
        bool modified = false;
        foreach (string owner in new[] { "GameplayPreferences", "PendingGameplayPreferences" })
        {
            if (saved[owner] is JsonObject preferences && !preferences.ContainsKey(key))
            {
                JsonNode? difficulty = preferences["Difficulty"];
                bool hardcore = difficulty is JsonValue value && (value.TryGetValue(out int number) && number == (int)BattleDifficulty.Hardcore || value.TryGetValue(out string? name) && name == nameof(BattleDifficulty.Hardcore));
                preferences[key] = hardcore;
                modified = true;
            }
        }
        if (saved["Battle"] is JsonObject battle && battle["Definition"] is JsonObject definition && !definition.ContainsKey(key))
        {
            definition[key] = saved["GameplayPreferences"]?[key]?.DeepClone() ?? JsonValue.Create(false);
            modified = true;
        }
        return modified;
    }

    private static bool CompleteTripleTriadSettings(JsonObject saved, JsonSerializerOptions options)
    {
        bool modified = false;
        foreach (string owner in new[] { nameof(GameState.GameplayPreferences), nameof(GameState.PendingGameplayPreferences) })
        {
            if (saved[owner] is not JsonObject preferences)
            {
                continue;
            }
            JsonNode? difficulty = preferences[nameof(GameplayPreferences.Difficulty)];
            bool hardcore = difficulty is JsonValue value && (value.TryGetValue(out int number) && number == (int)BattleDifficulty.Hardcore || value.TryGetValue(out string? name) && name == nameof(BattleDifficulty.Hardcore));
            if (!preferences.ContainsKey(nameof(GameplayPreferences.TripleTriad)))
            {
                TripleTriadSettings defaults = new TripleTriadSettings().NormalizeForDifficulty(hardcore ? BattleDifficulty.Hardcore : BattleDifficulty.Normal);
                preferences[nameof(GameplayPreferences.TripleTriad)] = JsonSerializer.SerializeToNode(defaults, options);
                modified = true;
            }
            else if (hardcore && preferences[nameof(GameplayPreferences.TripleTriad)] is JsonObject triad && !triad.ContainsKey(nameof(TripleTriadSettings.BlockedCellCount)))
            {
                triad[nameof(TripleTriadSettings.BlockedCellCount)] = 2;
                modified = true;
            }
        }
        return modified;
    }

    private static bool IsIdleBattle(JsonObject battle)
    {
        if (!IsKnownNull(battle, "ActiveAction") || !IsKnownNull(battle, "NativeTimedAction") || battle["QueuedActions"] is not JsonArray { Count: 0 } || battle["GuardianForceCasts"] is not JsonArray { Count: 0 })
        {
            return false;
        }
        // Match the pending native work checked by BattleSession.HasPendingTurn, including deferred completions.
        return battle["NativeActionScratch"] is JsonObject scratch && IsKnownNull(scratch, "ComponentCompletion")
            && battle["NativeScriptState"] is JsonObject script && script["WaitCounters"] is JsonArray { Count: 0 } && script["AllocationControl"] is JsonObject allocation && allocation["ActionGate"] is JsonValue gate && gate.TryGetValue(out bool pending) && !pending
            && battle["NativeGraphics"] is JsonObject graphics && IsKnownNull(graphics, "OriginalEffect") && graphics["Requests"] is JsonArray { Count: 0 } && graphics["Descriptors"] is JsonObject descriptors && descriptors["Queue"] is JsonArray { Count: 0 };
    }

    private static bool IsKnownNull(JsonObject value, string name) => value.TryGetPropertyValue(name, out JsonNode? property) && property is null;

    internal static bool Complete(JsonObject saved, JsonObject defaults, bool effectMemory = false)
    {
        bool modified = false;
        foreach ((string name, JsonNode? value) in defaults)
        {
            // Retained effect processes with an executed entry need their own saved counters.
            if (effectMemory && value is JsonObject process && process.ContainsKey("Entry") && process["Entry"] is null && saved[name] is JsonObject currentProcess && currentProcess["Entry"] is JsonObject)
            {
                continue;
            }
            modified |= CompleteProperty(saved, name, value);
        }
        return modified;
    }

    internal static bool CompleteProperty(JsonObject saved, string name, JsonNode? value)
    {
        // Versioned migration owns this complete state; filling individual fields can erase unknown history.
        if (name == nameof(NativeBattleEffectMemory.Sigh46) || name == nameof(NativeWorldProcess.TextureAnimation) || name == nameof(NativeGlobalSoundProcess.MusicPlayback) || name == nameof(NativeMusicPlaybackState.BattleFirstLoadB8B7D4) || SnapshotRetainedEffectMigration.Owns(name))
        {
            return false;
        }
        // A saved mirror can predate the retained width word; its omitted value remains unknown.
        if (name == nameof(NativeFieldBarMirror.WidthWord5A))
        {
            return false;
        }
        if (!saved.TryGetPropertyValue(name, out JsonNode? current))
        {
            // An absent enemy map selects the historical Guest domain; cold-process ownership is not a missing default.
            saved.Add(name, name == nameof(NativeBattleModelCpuResources.EnemyResources) ? null : value?.DeepClone());
            return true;
        }
        // A retained timer's display intensity is optional. The cold process cannot supply it to only one saved copy.
        if (name is not ("MagicSystem" or nameof(GameState.ExamTimer)) && current is JsonObject savedObject && value is JsonObject defaultObject)
        {
            return Complete(savedObject, defaultObject, name is "EffectMemory" or "NativeEffectMemory");
        }
        return false;
    }
}
