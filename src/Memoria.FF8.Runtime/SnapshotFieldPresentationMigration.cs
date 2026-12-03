using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime;

/// <summary>Completes presentation and callback fields that predate the current native field snapshot.</summary>
internal static class SnapshotFieldPresentationMigration
{
    internal static void PrepareRoot(JsonObject saved, JsonSerializerOptions options)
    {
        JsonObject? vm = (saved[nameof(GameState.EventState)] ?? saved[nameof(GameState.DepartingFieldState)]) as JsonObject;
        if (vm?["Scene"] is not JsonObject scene || ReadProfile(scene) is null)
        {
            return;
        }
        if (!saved.ContainsKey(nameof(GameState.FieldFade)) && ReadInteger(scene["FadeOpacity"]) == 0 && IsZeroColor(scene["AdditiveColor"]) && IsZeroColor(scene["SubtractiveColor"]) && scene["MapFadeEnabled"] is JsonValue enabled && enabled.TryGetValue(out bool mapFadeEnabled) && !ContainsFadeWords(saved) && !ContainsFadeWords(vm))
        {
            // The old save retained the settled display, but had no process or saved WORD banks.
            NativeFieldFadeState fade = (NativeFieldFadeState.FromColdProcess() with { SyncMode = 2 }).SetMapFadeDisabled(!mapFadeEnabled);
            saved[nameof(GameState.FieldFade)] = JsonSerializer.SerializeToNode(fade, options);
        }
        if (!saved.ContainsKey(nameof(GameState.VibrationProcess)) && IsLegacyMissingVibration(scene["VibrationRequest"], out _))
        {
            // A missing pattern has no stream to reconstruct. Resume with idle motors and
            // the missing-pattern result of the reconstructed empty queue.
            NativeVibrationProcessState vibration = NativeVibrationProcessState.FromColdProcess() with { LastSetReturn = -1 };
            saved[nameof(GameState.VibrationProcess)] = JsonSerializer.SerializeToNode(vibration, options);
        }
    }

    internal static void Apply(JsonObject vm, JsonObject scene)
    {
        JsonObject? initialization = scene["NativeFieldInitialization"] as JsonObject;
        NativeFieldRuntimeProfile? profile = ReadProfile(scene);
        bool nativeField = profile is not null;
        bool moviePending = ReadInteger(vm["PreparedMovie"]) is >= 0 || vm["MovieProgressExpected"]?.GetValue<bool>() == true || vm["CurrentMoviePlayback"]?["IsPlaying"]?.GetValue<bool>() == true || scene["MovieActors"] is not null;
        scene.TryAdd("NativeMovieMask", nativeField && !moviePending ? new JsonObject { ["Version"] = 1, ["Value"] = 1, ["Playback"] = null } : null);
        scene.TryAdd("NativeLayerZeroScrollCurrent", nativeField ? ReadLayerZero(scene) : null);
        scene.TryAdd("NativeLadderSpeed490E", nativeField ? JsonValue.Create(profile!.AllocatedLadderSpeed) : null);
        scene.TryAdd("NativeDrawPointDisplayMask", ReadInteger(scene["DrawPointEnabled"]) == 1 ? scene["DrawPointReset"]?["SampledDisplayMask"]?.DeepClone() : null);
        scene.TryAdd("DrawPointInteraction", null);
        CompleteClock(vm, scene, initialization, nativeField);
        if (nativeField && scene["VibrationRequest"] is JsonObject vibration && IsLegacyMissingVibration(vibration, out string? bankHash))
        {
            vibration["Version"] = 2;
            vibration["BankSourceHash"] = bankHash;
            long? retainedReturn = ReadInteger(vm["VibrationProcess"]?["LastSetReturn"]);
            vibration["NativeReturn"] = retainedReturn is -1 or 0 ? (int)retainedReturn.Value : -1;
            vibration.Remove("TableHash");
            vibration.Remove("ReturnDomain");
            vibration.Remove("BackendStatus");
        }
    }

    private static NativeFieldRuntimeProfile? ReadProfile(JsonObject scene)
    {
        JsonObject? initialization = scene["NativeFieldInitialization"] as JsonObject;
        NativeFieldRuntimeProfile? profile = NativeFieldRuntimeProfile.ForImage(initialization?["ExecutableHash"]?.GetValue<string>());
        return profile is { IsVerified: true } && ReadInteger(initialization?["Version"]) == 1 && ReadInteger(initialization?["FieldClock"]) == profile.FieldClock ? profile : null;
    }

    private static bool IsZeroColor(JsonNode? color)
    {
        return ReadInteger(color?["X"]) == 0 && ReadInteger(color?["Y"]) == 0 && ReadInteger(color?["Z"]) == 0;
    }

    private static bool ContainsFadeWords(JsonObject owner)
    {
        static bool OverlapsBank(JsonNode? values)
        {
            return values is JsonObject entries && entries.Any(pair => int.TryParse(pair.Key, out int address) && address is >= 213 and < 240);
        }
        return OverlapsBank(owner["Variables"]) || OverlapsBank(owner["NativeVariableValues"]);
    }

    private static bool IsLegacyMissingVibration(JsonNode? value, out string? bankHash)
    {
        bankHash = null;
        if (value is not JsonObject receipt || ReadInteger(receipt["Version"]) != 1 || ReadInteger(receipt["PatternOffset"]) != 0 || receipt["ReturnDomain"]?.GetValue<string>() != "MissingPatternOrNoQueue" || receipt["BackendStatus"]?.GetValue<string>() != "Muted" || receipt.ContainsKey("BankSourceHash") || receipt.ContainsKey("NativeReturn"))
        {
            return false;
        }
        bankHash = receipt["TableHash"]?.GetValue<string>();
        return bankHash is { Length: 64 } && bankHash.All(Uri.IsHexDigit);
    }

    private static JsonObject? ReadLayerZero(JsonObject scene)
    {
        // Use the same owner priority as the post-callback publisher. A camera 1
        // normal callback clears the non-selected layer 0 physical current.
        JsonNode? actor = scene["ActorBackgroundScroll"];
        if (ReadInteger(actor?["Layer"]) == 0)
        {
            return Pair(ReadInteger(actor?["X"]), ReadInteger(actor?["Y"]));
        }
        JsonNode? row = scene["BackgroundScrollPositions"]?["0"];
        if (row is not null)
        {
            return Pair(ReadInteger(row["X"]), ReadInteger(row["Y"]));
        }
        JsonNode? normal = scene["NormalBackgroundScrollCenter"];
        if (ReadInteger(normal?["Version"]) != 1 || ReadInteger(normal?["CameraIndex"]) != ReadInteger(scene["CameraIndex"]))
        {
            return null;
        }
        return ReadInteger(normal?["CameraIndex"]) switch
        {
            0 => Pair(ReadInteger(normal?["X"]), ReadInteger(normal?["Y"])),
            1 => Pair(0, 0),
            _ => null
        };
    }

    private static JsonObject? Pair(long? x, long? y)
    {
        return x is >= short.MinValue and <= short.MaxValue && y is >= short.MinValue and <= short.MaxValue
            ? new JsonObject { ["Version"] = 1, ["X"] = x.Value, ["Y"] = y.Value }
            : null;
    }

    private static void CompleteClock(JsonObject vm, JsonObject scene, JsonObject? initialization, bool nativeField)
    {
        if (scene["FieldCallbackClock"] is not JsonObject clock)
        {
            return;
        }
        clock.TryAdd("MenuCallbacks", 0);
        clock.TryAdd("FieldLoaderCallbacks", 0);
        if (clock.ContainsKey("InitializationTransactions"))
        {
            return;
        }
        bool complete = vm["DefaultsStarted"]?.GetValue<bool>() == true;
        clock["InitializationTransactions"] = complete ? 1 : 0;
        long? ordinary = ReadInteger(clock["OrdinaryCallbacks"]);
        long? movie = ReadInteger(clock["MovieCallbacks"]);
        long? frame = ReadInteger(vm["Frame"]);
        if (nativeField && complete && ReadInteger(clock["Version"]) == 1 && ordinary is > 0 && movie is >= 0 && frame is > 0 && ordinary == frame - movie)
        {
            // Historical synchronous initialization was counted as the first ordinary
            // callback. Keep those two admitted timer ticks in the allocation baseline
            // so that the saved global clock and subsequent callback deltas stay exact.
            clock["OrdinaryCallbacks"] = ordinary.Value - 1;
            if (ReadInteger(clock["TimerCalls"]) is long historicalCalls && historicalCalls >= 2)
            {
                clock["TimerCalls"] = historicalCalls - 2;
            }
            if (initialization is not null && ReadInteger(initialization["TimerClockCallsAtAllocation"]) is long allocation && allocation >= 0 && allocation <= long.MaxValue - 2)
            {
                initialization["TimerClockCallsAtAllocation"] = allocation + 2;
            }
        }
    }

    private static long? ReadInteger(JsonNode? value)
    {
        if (value is not JsonValue number)
        {
            return null;
        }
        return number.TryGetValue(out long wide) ? wide : number.TryGetValue(out int narrow) ? narrow : null;
    }
}
