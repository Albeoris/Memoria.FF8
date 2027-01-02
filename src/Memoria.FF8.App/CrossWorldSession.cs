using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

/// <summary>One native continuation per world. A substitution always reads the owner's original slot, never another substitution.</summary>
internal static class CrossWorldSession
{
    internal const int MaximumStandaloneBytes = 64 * 1024 * 1024;
    internal static readonly SessionGame[] Worlds = [SessionGame.Ff7, SessionGame.Ff8, SessionGame.Ff9];

    internal static string Name(SessionGame game) => game switch
    {
        SessionGame.Ff7 => "FFVII",
        SessionGame.Ff8 => "FFVIII",
        SessionGame.Ff9 => "FFIX",
        _ => throw new ArgumentOutOfRangeException(nameof(game))
    };

    internal static bool Installed(LaunchOptions options, SessionGame game) => game switch
    {
        SessionGame.Ff7 => Directory.Exists(options.Ff7GameDirectory),
        SessionGame.Ff8 => Directory.Exists(options.GameDirectory),
        SessionGame.Ff9 => Directory.Exists(options.Ff9GameDirectory),
        _ => false
    };

    internal static bool CanImport(CombinedSessionSave save) => !save.ImportedSource && Worlds.All(game => game == save.ActiveGame || !save.HasWorld(game));

    internal static Ff9Resources OpenFf9(LaunchOptions options, string language)
    {
        return Ff9ModMount.Open(options.Ff9GameDirectory ?? throw new InvalidOperationException("Select FFIX in the launcher."), language, options.ModsDirectory, options.IsolatedMods ? options.ModLocations : null);
    }

    internal static CombinedSessionSave AttachSource(CombinedSessionSave current, CombinedSessionSave source)
    {
        source.Validate();
        if (!CanImport(current) || source.HasWorld(current.ActiveGame) || source.Ff7?.Battle is not null)
        {
            throw new InvalidOperationException("Choose one save without the current world, before starting another world. Existing progress cannot be merged or replaced.");
        }
        CombinedSessionSave result = current.ActiveGame switch
        {
            SessionGame.Ff7 => source with { Ff7 = current.Ff7, EnemyIntegration = current.EnemyIntegration, TurnBasedBattle = current.TurnBasedBattle },
            SessionGame.Ff8 => source with { Ff8Payload = current.Ff8Payload, Ff8PayloadFormat = current.Ff8PayloadFormat },
            SessionGame.Ff9 => source with { Ff9Payload = current.Ff9Payload },
            _ => throw new ArgumentOutOfRangeException(nameof(current))
        };
        return result with { ActiveGame = current.ActiveGame, ImportedSource = true };
    }

    internal static CombinedSessionSave Prepare(CombinedSessionSave current, SessionGame destination, CharacterAppearanceMapping[] mappings, LaunchOptions options, bool fullCombat = true, GameplayPreferences? preferences = null, Func<byte[]>? startFf9 = null, bool starting = false)
    {
        CharacterMappingAssociations.Validate(mappings);
        WorldRoster.Validate(mappings);
        CombinedSessionSave next = CrossoverSaveAdapter.WithMappings(current, mappings);
        IEnumerable<SessionGame> required = mappings.Where(m => m.StoryGame == destination || !current.HasWorld(m.AppearanceGame)).Select(m => m.AppearanceGame).Append(destination);
        next = PrepareWorlds(next, required, options, fullCombat, preferences, startFf9);
        GameplaySaveCharacters? characters = null;
        foreach (CharacterAppearanceMapping mapping in mappings.Where(m => m.StoryGame == destination && m.AppearanceGame == SessionGame.Ff8))
        {
            characters ??= CrossoverSaveAdapter.ReadFf8(next).Characters;
            if (CrossoverGuestRecord.FindOriginalRow(characters.Records, characters.ExtendedRosterEnabled, mapping.AppearanceCharacter) < 0)
            {
                throw new InvalidOperationException("The selected guest requires an available FFVIII roster record. Check the extended roster setting.");
            }
        }
        if (destination == SessionGame.Ff7)
        {
            // A title-screen import or a newly prepared roster has no outgoing live world.
            SessionGame origin = starting || !current.HasWorld(current.ActiveGame) ? destination : current.ActiveGame;
            next = next with { ActiveGame = origin, MixedCombat = null, MixedCombatBindings = null, MixedBattlePayload = null };
        }
        return WorldSwitch.Prepare(next, destination, candidate =>
        {
            if (destination == SessionGame.Ff7)
            {
                CrossoverFf8BattleKit.ValidateWorldSwitchMappings(candidate, options.GameDirectory);
            }
        });
    }

    internal static CombinedSessionSave PrepareWorlds(CombinedSessionSave current, IEnumerable<SessionGame> required, LaunchOptions options, bool fullCombat, GameplayPreferences? preferences, Func<byte[]>? startFf9 = null)
    {
        foreach (SessionGame game in required.Distinct())
        {
            if (!Installed(options, game))
            {
                throw new InvalidOperationException($"Select {Name(game)} in the launcher first.");
            }
            if (!current.HasWorld(game))
            {
                current = game == SessionGame.Ff9 && startFf9 != null
                    ? current with { Ff9Payload = startFf9() }
                    : CreateWorld(current, options, game, fullCombat, preferences);
            }
        }
        return current;
    }

    private static CombinedSessionSave CreateWorld(CombinedSessionSave current, LaunchOptions options, SessionGame game, bool fullCombat, GameplayPreferences? preferences)
    {
        switch (game)
        {
            case SessionGame.Ff7:
                using (SeventhHeavenMount mount = new())
                using (Ff7Session session = Ff7Session.NewGame(mount.Open(options)))
                {
                    session.SetFullCombatEnabled(fullCombat);
                    return current with { Ff7 = session.Capture() };
                }
            case SessionGame.Ff8:
                using (GameResourceHost host = GameResourceHost.OpenForPlayerLoad(options, preferences?.Difficulty))
                {
                    GameSession session = host.CreateColdSession();
                    session.StartNewGame(session.State.NativeBattleMemory);
                    if (preferences != null)
                    {
                        session.SetGameplayPreferences(preferences);
                    }
                    using GameWorld world = new(session, options.GameDirectory, resources: host.Resources, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy);
                    // A first visit starts the native entry script. No script is advanced to obtain a roster.
                    GameplaySaveResumeDescriptor start = new(1, GameplaySaveResumeKind.NewGame, session.State.FieldId, null, null, null);
                    return CrossoverSaveAdapter.WithFf8(current, GameplaySaveComponentDocument.CaptureProgression(session.State, start));
                }
            case SessionGame.Ff9:
                using (Ff9Resources resources = OpenFf9(options, options.Ff9Language ?? "US"))
                {
                    return current with { Ff9Payload = Ff9Session.NewGame(resources).Capture() };
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(game));
        }
    }

    internal static void WriteFf9(string path, Ff9Session session, CrossoverFf9Host? guests)
    {
        if (guests == null)
        {
            session.Save(path);
            return;
        }
        CombinedSessionCodec.Save(path, guests.Current with { ActiveGame = SessionGame.Ff9, Ff9Payload = session.Capture() });
    }

    internal static CombinedSessionSave ReadSource(string path, LaunchOptions options, int? bankSlot = null)
    {
        using FileStream stream = File.OpenRead(path);
        if (CrossoverSaveAdapter.ReadEnvelope(stream) is { } combined)
        {
            CharacterMappingAssociations.Validate(combined.Mappings);
            if (combined.Ff9Payload is { } ninth)
            {
                using MemoryStream data = new(ninth, writable: false);
                Ff9Session.ReadSaveLanguage(data, allowBattle: false);
            }
            if (combined.Ff7 is { Battle: not null } or { Process.GlobalCommand: Ff7GlobalCommand.Battle })
            {
                throw new InvalidOperationException("Choose a save outside battle.");
            }
            return combined;
        }
        if (GameplaySaveCodec.HasSignature(stream))
        {
            return CrossoverSaveAdapter.WithFf8(new(), GameplaySaveCodec.Read(stream));
        }
        if (stream.Length > MaximumStandaloneBytes)
        {
            throw new InvalidDataException("This is not a supported player save.");
        }
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        if (bankSlot is int slot)
        {
            using SeventhHeavenMount mount = new();
            Ff7NativeSaveSlot native = Ff7NativeSaveBank.Decode(bytes).GetSlot(slot);
            return new() { ActiveGame = SessionGame.Ff7, Ff7 = Ff7NativeSaveCodec.Import(native, mount.Open(options)) };
        }
        if (bytes.AsSpan().TrimStart((byte)' ') is [(byte)'{', ..])
        {
            using MemoryStream data = new(bytes, writable: false);
            string language = Ff9Session.ReadSaveLanguage(data, allowBattle: false);
            using Ff9Resources resources = OpenFf9(options, language);
            Ff9Session session = Ff9Session.Restore(resources, bytes);
            if (session.Battle is not null)
            {
                throw new InvalidOperationException("Choose a save outside battle.");
            }
            return new() { ActiveGame = SessionGame.Ff9, Ff9Payload = bytes };
        }
        using GameResourceHost host = GameResourceHost.OpenForPlayerLoad(options);
        using GameAssets assets = new(options.GameDirectory, resources: host.Resources, modelOverrides: host);
        GameSession original = OriginalPlayerSaveLoader.Import(bytes, assets);
        using MovieClock clock = new(original, options.GameDirectory, options.MediaToolsDirectory, host.ResolveGameFile);
        using GameWorld world = new(original, options.GameDirectory, clock, resources: host.Resources, resolveGameFile: host.ResolveGameFile, sharedAssets: assets, readSceneMods: () => host.SceneMods, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy);
        world.EnsureField();
        return CrossoverSaveAdapter.WithFf8(new(), world.CaptureGameplaySave());
    }
}
