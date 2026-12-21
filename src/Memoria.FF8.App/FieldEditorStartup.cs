using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record FieldEditorStartup(string Directory, string PipeName, FieldEditorTestState? TestState, bool FreshEntry, int? FieldId, bool IsAuthoringPreview, string? ContentLanguage = null)
{
    internal static FieldEditorStartup? Parse(ref string[] arguments)
    {
        string? launchSwitch = arguments.FirstOrDefault();
        if (launchSwitch is not (FieldEditorWire.PlaySwitch or FieldEditorWire.PreviewSwitch))
        {
            return null;
        }
        if (arguments.Length < 4 || arguments[2] != "--field-editor-pipe" || !arguments[3].StartsWith("memoria-field-editor-", StringComparison.Ordinal) || !Guid.TryParseExact(arguments[3]["memoria-field-editor-".Length..], "N", out _))
        {
            throw new ArgumentException("The field editor did not supply a valid viewport connection.");
        }
        string directory = Path.GetFullPath(arguments[1]);
        if (!File.Exists(Path.Combine(directory, "frames.bin")))
        {
            throw new FileNotFoundException("The field editor viewport mapping is missing.");
        }
        string pipe = arguments[3];
        arguments = arguments[4..];
        bool freshEntry = arguments.FirstOrDefault() == "--field-editor-fresh-entry";
        if (freshEntry)
        {
            arguments = arguments[1..];
        }
        string? contentLanguage = null;
        const string contentOption = "--field-editor-content-language";
        int contentIndex = Array.IndexOf(arguments, contentOption);
        if (contentIndex >= 0)
        {
            if (contentIndex == arguments.Length - 1 || contentIndex != Array.LastIndexOf(arguments, contentOption)
                || !ValidContentLanguage(arguments[contentIndex + 1]))
            {
                throw new ArgumentException("Supply one field-editor content language, such as en or ru.");
            }
            contentLanguage = arguments[contentIndex + 1].ToLowerInvariant();
            arguments = [.. arguments[..contentIndex], .. arguments[(contentIndex + 2)..]];
        }
        int fieldOption = Array.IndexOf(arguments, "--field");
        int? field = fieldOption >= 0 && fieldOption < arguments.Length - 1 && int.TryParse(arguments[fieldOption + 1], out int id) ? id : null;
        RequireOwnedOption(arguments, "--settings-dir", Path.Combine(directory, "settings"));
        RequireOwnedOption(arguments, "--save-state", Path.Combine(directory, "checkpoint.ff8save"));
        int stateOption = Array.IndexOf(arguments, "--state");
        if (stateOption >= 0)
        {
            if (stateOption == arguments.Length - 1)
            {
                throw new ArgumentException("--state requires a baseline file inside the editor's session directory.");
            }
            string name = Path.GetFileName(arguments[stateOption + 1]);
            if (string.IsNullOrEmpty(name) || name is "." or "..")
            {
                throw new ArgumentException("--state requires a baseline file inside the editor's session directory.");
            }
            RequireOwnedOption(arguments, "--state", Path.Combine(directory, FieldEditorWire.BaselineDirectoryName, name));
        }
        if (arguments.Any(argument => argument is "--control-dir" or "--control-exclusive" or "--control-step" or "--battle-test" or "--effect-preview" or "--ff7-debug" or "--ff7-new-game" or "--crossover-state" or "--update-control-dir"))
        {
            throw new ArgumentException("This launch requires an ordinary FF8 gameplay viewport with isolated editor state.");
        }
        string configuration = Path.Combine(directory, FieldEditorWire.StartStateName);
        FieldEditorTestState? state = File.Exists(configuration) ? JsonSerializer.Deserialize<FieldEditorTestState>(File.ReadAllText(configuration), FieldEditorWire.Json) : null;
        return new(directory, pipe, state, freshEntry, field, launchSwitch == FieldEditorWire.PreviewSwitch, contentLanguage);
    }

    private static bool ValidContentLanguage(string language)
    {
        return language is { Length: >= 2 and <= 15 } && language.Split('-').All(part => part.Length > 0 && part.All(char.IsAsciiLetterOrDigit));
    }

    private static void RequireOwnedOption(string[] args, string name, string expected)
    {
        int index = Array.IndexOf(args, name);
        if (index < 0 || index == args.Length - 1 || Array.LastIndexOf(args, name) != index || !string.Equals(Path.GetFullPath(args[index + 1]), expected, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new ArgumentException($"{name} must point inside the editor's session directory.");
        }
    }

    internal static void ValidateExactContinuation(GameState baseline, int? targetField, FieldEditorTestState? test)
    {
        if (baseline.Scene == SceneKind.WorldMap)
        {
            throw new FieldEditorContinuationException("The selected save now resumes on the world map.");
        }
        if (targetField is int field && baseline.FieldId != field)
        {
            throw new FieldEditorContinuationException($"The selected save resumes on field {baseline.FieldId}, but the profile targets field {field}.");
        }
        if (test is { Party: not null } or { Spawn: not null } or { Story: not null } || test?.Bytes?.Count > 0 || test?.Words?.Count > 0 || test?.Dwords?.Count > 0 || test?.NamedVariables?.Length > 0)
        {
            throw new FieldEditorContinuationException("Use a fresh field entry from the selected save to change the party, entrance or variables.");
        }
    }

    private static GameState LoadBaseline(string path, LaunchOptions options, GameResourceHost? resources)
    {
        GameState baseline;
        try
        {
            baseline = PlayerStateLoader.LoadEditorBaseline(path, options, resources);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException or NotSupportedException or JsonException)
        {
            throw new FieldEditorSaveException($"Could not load the selected save. {exception.Message}", exception);
        }
        if (baseline.Scene is not (SceneKind.Field or SceneKind.WorldMap) || baseline.Battle is not null)
        {
            throw new FieldEditorSaveException("Choose a standalone field or world save as the seed for this new entry.");
        }
        return baseline;
    }

    internal static GameSession CreateSession(LaunchOptions options, FieldEditorTestState? test, out SceneEventState? startupScene, GameResourceHost? resources = null, bool isAuthoringPreview = false)
    {
        startupScene = null;
        GameSession session;
        if (options.StatePath is { } path)
        {
            GameState baseline = LoadBaseline(path, options, resources);
            if (!options.FieldEditorFreshEntry)
            {
                ValidateExactContinuation(baseline, options.FieldEditorTargetField, test);
                return new GameSession(baseline);
            }
            session = new GameSession(baseline);
            if ((baseline.WorldEventState ?? baseline.EventState ?? baseline.DepartingFieldState) is { } savedField)
            {
                startupScene = EventEngine.ReadEditorEntryScene(savedField);
            }
            else if (baseline.GameplaySceneFacts is not null)
            {
                using var boot = new GameWorld(session, options.GameDirectory, resources: resources?.Resources, modelOverrides: resources, gameplaySaveFacts: baseline.GameplaySceneFacts);
                startupScene = boot.Events.Scene;
            }
        }
        else
        {
            session = resources?.CreateColdSession() ?? GameWorld.CreateColdProcess(options);
            session.StartNewGame();
            // Allocate the ordinary native New Game process before requesting the chosen field. No field callbacks run here.
            using var boot = new GameWorld(session, options.GameDirectory, resources: resources?.Resources, modelOverrides: resources);
            boot.EnsureField();
            if ((options.FieldEditorTargetField ?? options.InitialState.FieldId) != session.State.FieldId)
            {
                startupScene = boot.Events.Scene;
            }
        }
        GameState configured = ApplyMemory(session.State, test);
        if (test?.Party is { } party)
        {
            if (party.Length is < 1 or > 3 || party.Distinct().Count() != party.Length || party.Any(id => id is < 0 or > 7))
            {
                throw new ArgumentException("Choose one to three distinct original party characters (0 to 7).");
            }
            NativeCharacterVitals vitals = configured.CharacterVitals ?? throw new InvalidDataException("The installation did not initialize native character records.");
            foreach (int id in party)
            {
                vitals = vitals.WithPartyMemberFlags(id);
            }
            byte[] slots = [255, 255, 255];
            for (int index = 0; index < party.Length; index++)
            {
                slots[index] = vitals.FindPhysicalRow((byte)party[index]);
                if (slots[index] == byte.MaxValue)
                {
                    throw new ArgumentException($"Character {party[index]} is unavailable in this saved roster.");
                }
            }
            // Field leader order and native battle status slots use different orders.
            configured = configured with { CharacterVitals = (vitals with { CombatParty = [slots[1], slots[0], slots[2]], AdditionalCombatParty = null, AdditionalCombatPartyMinimumCapacities = null }).RebuildParty() };
        }
        session.Restore(configured);
        int field = options.FieldEditorTargetField ?? (options.StatePath is null ? options.InitialState.FieldId : session.State.FieldId);
        if (test?.Spawn is { } spawn)
        {
            using GameAssets assets = new(options.GameDirectory, resources: resources?.Resources, modelOverrides: resources);
            FieldAssets selected = assets.LoadField(field);
            var point = spawn.Position;
            if ((uint)spawn.Triangle >= selected.Walkmesh.Triangles.Count || spawn.Direction is < 0 or > 255 || !float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z) || point.X != MathF.Truncate(point.X) || point.Y != MathF.Truncate(point.Y) || point.Z != MathF.Truncate(point.Z) || point.X is < short.MinValue or > short.MaxValue || point.Y is < short.MinValue or > short.MaxValue || point.Z is < short.MinValue or > short.MaxValue || FieldPartyTraceGeometry.ResolveTriangleHeight(selected.Walkmesh, spawn.Triangle, (int)point.X, (int)point.Y) != (int)point.Z)
            {
                throw new ArgumentException("Starting placement must use the matching native walkmesh triangle, signed-WORD coordinates and a direction from 0 to 255.");
            }
            session.RequestField(new FieldTransition(field, point.X, point.Y, spawn.Triangle, spawn.Direction, (short)point.Z));
        }
        else if (options.FieldEditorFreshEntry || options.StatePath is not null || field != session.State.FieldId)
        {
            FieldTransition? arrival = isAuthoringPreview && test is null && options.StatePath is null && !options.FieldEditorFreshEntry ? ReadBlankAuthoringArrival(options, field, resources) : null;
            if (arrival is null)
            {
                session.RequestField(field, 0);
            }
            else
            {
                session.RequestField(arrival);
            }
        }
        return session;
    }

    private static FieldTransition? ReadBlankAuthoringArrival(LaunchOptions options, int field, GameResourceHost? resources)
    {
        using GameAssets assets = new(options.GameDirectory, resources: resources?.Resources);
        if (assets.NativeRuntimeProfile is not { IsVerified: true })
        {
            return null;
        }
        FieldInformation information = assets.ReadFieldInformation(field);
        if (information.BackgroundWrapMask != 0 || !NormalCameraCertificate.HasStandardScreen(information) || FieldNativeCameraProbe.TryResolveFixedCenter(information, 0, out _))
        {
            return null;
        }
        // A movable camera needs the bound leader produced by a coordinate arrival. MAPJUMPO
        // requests the original triangle centroid and leaves the initialized locomotion intact.
        const int firstTriangle = 0;
        return FieldPartyTraceGeometry.ResolveTriangleCentroid(assets.ReadFieldWalkmesh(field), firstTriangle) is not null ? FieldTransition.FromMapJumpOrigin(field, firstTriangle) : null;
    }

    internal static IReadOnlyList<int>? FieldParty(LaunchOptions options, FieldEditorTestState? test)
    {
        if (test?.Party is { } party)
        {
            return party;
        }
        return options.StatePath is null ? [0] : null;
    }

    private static GameState ApplyMemory(GameState state, FieldEditorTestState? test)
    {
        if (test is null)
        {
            return state;
        }
        NativeEventMemory memory = state.EventMemory;
        NativeWorldEntryMemory? worldEntry = state.WorldEntryMemory;
        IReadOnlyList<NativeEventMemoryRegion> regions = NativeEventMemoryOwnership.RootRegions(state);
        foreach (var (address, width, value) in EnumerateMemory(test))
        {
            if (address < 1024)
            {
                Write(address, width, value);
            }
        }
        if (test.Story is int story)
        {
            Write(256, 2, story);
        }
        return state with { EventMemory = memory, WorldEntryMemory = worldEntry };

        void Write(int address, int width, int value)
        {
            if (address + width > 1024)
            {
                throw new ArgumentException($"The variable at {address} crosses the global and field-local boundary.");
            }
            if (worldEntry is not null && NativeWorldEntryMemory.Overlaps(address, width))
            {
                worldEntry = worldEntry.WriteBytes(address, width, value);
                return;
            }
            if (NativeEventMemoryOwnership.Resolve(address, width, regions) != NativeEventMemoryOwner.Generic)
            {
                throw new ArgumentException($"Global event address {address} is owned by a different native process.");
            }
            memory = memory.Write(address, width, NativeScalarValue.Exact(value));
        }
    }

    internal static IEnumerable<(int Address, int Width, int Value)> EnumerateMemory(FieldEditorTestState? state)
    {
        if (state?.Story is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentException("The story value must fit an unsigned word.");
        }
        foreach (var (values, width) in new[] { (state?.Bytes, 1), (state?.Words, 2), (state?.Dwords, 4) })
        {
            if (values is null)
            {
                continue;
            }
            foreach (var (address, value) in values)
            {
                if (address is < 0 or > NativeEventMemory.MaximumAddress || width == 1 && value is < 0 or > byte.MaxValue || width == 2 && value is < 0 or > ushort.MaxValue)
                {
                    throw new ArgumentException($"The test variable at {address} is outside its {width}-byte range.");
                }
                yield return (address, width, value);
            }
        }
    }
}
