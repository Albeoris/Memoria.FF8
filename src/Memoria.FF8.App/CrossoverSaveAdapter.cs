using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class CrossoverSaveAdapter
{
    internal const string Ff8Codec = "memoria-ff8-gameplay-components-v1";

    internal static CombinedSessionSave? ReadEnvelope(string path)
    {
        using FileStream source = File.OpenRead(path);
        return ReadEnvelope(source);
    }

    internal static CombinedSessionSave? ReadEnvelope(Stream source)
    {
        return CombinedSessionCodec.HasSignature(source) ? NormalizeMappings(CombinedSessionCodec.Read(source)) : null;
    }

    internal static (GameState State, CombinedSessionSave? Crossover) ReadFf8PlayerSelection(Stream source, Func<CombinedSessionSave, GameState> restoreCrossover, Func<GameState> restoreStandalone)
    {
        CombinedSessionSave? saved = ReadEnvelope(source);
        if (saved is null)
        {
            return (restoreStandalone(), null);
        }
        if (!saved.HasWorld(SessionGame.Ff8))
        {
            throw new InvalidOperationException("This save has no FFVIII continuation.");
        }
        saved = SelectWorld(saved, SessionGame.Ff8);
        return (restoreCrossover(saved), saved);
    }

    internal static CombinedSessionSave SelectWorld(CombinedSessionSave save, SessionGame game)
    {
        if (!save.HasWorld(game))
        {
            throw new InvalidDataException($"No {CrossWorldSession.Name(game)} continuation in this save.");
        }
        return save.ActiveGame == game ? save : save with { ActiveGame = game };
    }

    internal static GameplaySaveComponentDocument ReadFf8(CombinedSessionSave save)
    {
        if (save.Ff8PayloadFormat != Ff8Codec || save.Ff8Payload is not { Length: > 0 } payload)
        {
            throw new NotSupportedException("This crossover save does not contain a supported FFVIII continuation.");
        }
        using MemoryStream source = new(payload, false);
        return GameplaySaveCodec.Read(source);
    }

    internal static GameplaySaveComponentDocument? TryReadFf8(CombinedSessionSave save)
    {
        return save.Ff8PayloadFormat == Ff8Codec && save.Ff8Payload is { Length: > 0 } ? ReadFf8(save) : null;
    }

    internal static CombinedSessionSave PrepareFf8WorldSwitch(CombinedSessionSave outgoing, bool canSave)
    {
        WorldSwitch transaction = new(outgoing);
        if (!canSave || outgoing.ActiveGame != SessionGame.Ff7)
        {
            throw new InvalidOperationException("Switch worlds from a place where saving is allowed in FFVII.");
        }
        if (outgoing.Ff8Payload is not { Length: > 0 })
        {
            return outgoing;
        }
        transaction.ToFf8(new(true), outgoing.Ff7!, (payload, codec) => ReadFf8(outgoing with { Ff8Payload = payload, Ff8PayloadFormat = codec }));
        return transaction.State;
    }

    internal static CombinedSessionSave WithFf8(CombinedSessionSave save, GameplaySaveComponentDocument document)
    {
        using MemoryStream destination = new();
        GameplaySaveCodec.Write(destination, document);
        return save with { Ff8Payload = destination.ToArray(), Ff8PayloadFormat = Ff8Codec };
    }

    internal static CombinedSessionSave WithNewFf7Campaign(CombinedSessionSave save, Ff7SessionSave fresh)
    {
        return save with
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = fresh,
            MixedCombat = null,
            MixedCombatBindings = null,
            MixedBattlePayload = null,
            GuestBattleSettlements = null
        };
    }

    internal static bool HasSettledFf7GameOver(CombinedSessionSave save)
    {
        if (save.Ff7 is not { Battle: { Outcome: Ff7BattleOutcome.Defeat, RequestMode: 0 } battle } host || save.GuestBattleSettlements is not { Length: > 0 } receipts || battle.GetGuestSlotStates().FirstOrDefault().Binding is not { } guest)
        {
            return false;
        }
        return receipts.Any(receipt => receipt.Outcome == Ff7BattleOutcome.Defeat && receipt.EncounterId == guest.EncounterId && receipt.FieldGeneration == host.FieldGeneration && receipt.RequestId == battle.RequestId && receipt.FormationId == battle.FormationId && receipt.SourceFf8Hash == guest.SourcePayloadSha256);
    }

    internal static CombinedSessionSave WithPresentationName(CombinedSessionSave save, SessionGame host, int story, string name, string? defaultName = null)
    {
        string value = GameNames.Normalize(name);
        if ((save.CharacterNameOverride(host, story) ?? defaultName) == value)
        {
            return save;
        }
        Dictionary<int, string>? Update(Dictionary<int, string>? previous)
        {
            Dictionary<int, string> aliases = previous?.ToDictionary() ?? [];
            if (value == defaultName)
            {
                aliases.Remove(story);
            }
            else
            {
                aliases[story] = value;
            }
            return aliases.Count == 0 ? null : aliases;
        }
        CombinedSessionSave next = host switch
        {
            SessionGame.Ff7 => save with { CharacterNameOverrides = Update(save.CharacterNameOverrides) },
            SessionGame.Ff8 => save with { Ff8CharacterNameOverrides = Update(save.Ff8CharacterNameOverrides) },
            SessionGame.Ff9 => save with { Ff9CharacterNameOverrides = Update(save.Ff9CharacterNameOverrides) },
            _ => throw new ArgumentOutOfRangeException(nameof(host))
        };
        next.ValidateCharacterNameOverrides();
        return next;
    }

    internal static CombinedSessionSave WithMappings(CombinedSessionSave save, CharacterAppearanceMapping[] mappings)
    {
        Dictionary<int, string>? KeepNames(SessionGame host, Dictionary<int, string>? names)
        {
            bool KeepName(int story)
            {
                CharacterAppearanceMapping? previous = save.Mappings.SingleOrDefault(mapping => mapping.StoryGame == host && mapping.StoryCharacter == story);
                return previous != null && mappings.Any(mapping => mapping.StoryGame == host && mapping.StoryCharacter == story && mapping.AppearanceGame == previous.AppearanceGame && mapping.AppearanceCharacter == previous.AppearanceCharacter);
            }
            if (names == null || names.Keys.All(KeepName))
            {
                return names;
            }
            Dictionary<int, string> retained = names.Where(pair => KeepName(pair.Key)).ToDictionary();
            return retained.Count == 0 ? null : retained;
        }
        Dictionary<int, string>? seven = KeepNames(SessionGame.Ff7, save.CharacterNameOverrides);
        Dictionary<int, string>? eight = KeepNames(SessionGame.Ff8, save.Ff8CharacterNameOverrides);
        Dictionary<int, string>? nine = KeepNames(SessionGame.Ff9, save.Ff9CharacterNameOverrides);
        if (save.Mappings.SequenceEqual(mappings) && ReferenceEquals(save.CharacterNameOverrides, seven) && ReferenceEquals(save.Ff8CharacterNameOverrides, eight) && ReferenceEquals(save.Ff9CharacterNameOverrides, nine))
        {
            return save;
        }
        return save with { Mappings = mappings, CharacterNameOverrides = seven, Ff8CharacterNameOverrides = eight, Ff9CharacterNameOverrides = nine };
    }

    internal static CombinedSessionSave NormalizeMappings(CombinedSessionSave save)
    {
        CharacterAppearanceMapping[] mappings = save.Mappings;
        if (mappings.Select(mapping => (mapping.StoryGame, mapping.AppearanceGame, mapping.AppearanceCharacter)).Distinct().Count() != mappings.Length)
        {
            mappings = CharacterMappingAssociations.Normalize(mappings);
        }
        return WithMappings(save, mappings);
    }

    internal static CombinedSessionSave ConsumeActiveFf8AtbOverride(CombinedSessionSave save)
    {
        return save is { ActiveGame: SessionGame.Ff8, TurnBasedBattle: not null } ? save with { TurnBasedBattle = null } : save;
    }

    internal static GameplaySaveComponentDocument ReadFf8ForResume(CombinedSessionSave save)
    {
        GameplaySaveComponentDocument document = ReadFf8(save);
        if (Ff7Scene.ReadBattleAtbMode(save.TurnBasedBattle) is { } mode && document.Progression is { Rules: var rules } progression)
        {
            GameplayPreferences? pending = rules.PendingPreferences is { } preferences ? preferences with { AtbMode = mode } : null;
            document = document with { Progression = progression with { Rules = rules with { Preferences = rules.Preferences with { AtbMode = mode }, PendingPreferences = pending } } };
        }
        return document;
    }

    internal static CombinedSessionSave RemoveDisabledExtendedRosterBindings(CombinedSessionSave save, bool? extendedRosterEnabled = null)
    {
        bool hasExtendedMappings = save.Mappings.Any(mapping => mapping.AppearanceGame == SessionGame.Ff8 && NativeCharacterVitals.IsExtendedRosterCharacter(mapping.AppearanceCharacter));
        IReadOnlyList<Ff7MixedCombatBinding> bindings = save.GetMixedCombatBindings();
        bool hasExtendedCombatBindings = bindings.Any(binding => NativeCharacterVitals.IsExtendedRosterCharacter(binding.OriginCharacter));
        if (extendedRosterEnabled == true || !hasExtendedMappings && !hasExtendedCombatBindings)
        {
            return save;
        }
        extendedRosterEnabled ??= save.Ff8Payload is { Length: > 0 } ? ReadFf8(save).Characters.ExtendedRosterEnabled : null;
        if (extendedRosterEnabled != false)
        {
            return save;
        }
        if (hasExtendedMappings)
        {
            save = WithMappings(save, WithoutExtendedRosterMappings(save.Mappings));
        }
        if (hasExtendedCombatBindings)
        {
            // Native guest slots retain their explicit bindings for battle restoration and settlement.
            IReadOnlyList<Ff7BattleGuestSlotState> battleOwners = save.Ff7?.Battle?.GetGuestSlotStates() ?? [];
            Ff7MixedCombatBinding[] retained = bindings.Where(binding => !NativeCharacterVitals.IsExtendedRosterCharacter(binding.OriginCharacter)
                || battleOwners.Any(owner => owner.Binding.StoryCharacter == binding.StoryCharacter && owner.Binding.OriginCharacter == binding.OriginCharacter)).ToArray();
            if (retained.Length != bindings.Count)
            {
                save = save with { MixedCombat = retained.Length == 1 ? retained[0] : null, MixedCombatBindings = retained.Length > 1 ? retained : null };
            }
        }
        return save;
    }

    internal static CharacterAppearanceMapping[] WithoutExtendedRosterMappings(CharacterAppearanceMapping[] mappings)
    {
        return mappings.Where(mapping => mapping.AppearanceGame != SessionGame.Ff8 || !NativeCharacterVitals.IsExtendedRosterCharacter(mapping.AppearanceCharacter)).ToArray();
    }

    internal static void EnsureOriginalExportAllowed(string path)
    {
        if (ReadEnvelope(path) is not null)
        {
            throw new NotSupportedException("Combined world saves require Memoria format. Original FFVIII saves cannot preserve FFVII progress and appearance mappings.");
        }
    }

    internal static bool HasCompletedFf8(CombinedSessionSave? save)
    {
        return ReadCompletedFf8(save) is not null;
    }

    internal static GameplaySaveComponentDocument? ReadCompletedFf8(CombinedSessionSave? save)
    {
        if (save?.Ff8Payload is not { Length: > 0 })
        {
            return null;
        }
        try
        {
            GameplaySaveComponentDocument document = ReadFf8(save);
            return document.CompletedGame is not null ? document : null;
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    internal static SaveSummary? ReadSummary(string path)
    {
        CombinedSessionSave? save = ReadEnvelope(path);
        if (save is null)
        {
            return GameSession.ReadSummary(path);
        }
        GameplaySaveComponentDocument document = ReadFf8(save);
        return GameplaySaveCodec.CreateSummary(document);
    }
}
