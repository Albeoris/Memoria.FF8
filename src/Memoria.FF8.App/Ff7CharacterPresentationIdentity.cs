using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record Ff7CharacterDisplayIdentity(string Name, string DefaultName, SessionGame PortraitGame, int PortraitCharacter, bool PresentationOwned);

/// <summary>Projects an association into presentation without modifying either game's native character records.</summary>
internal sealed class Ff7CharacterPresentationIdentity
{
    private static readonly string[] NativeDefaultNames = ["Cloud", "Barret", "Tifa", "Aeris", "Red XIII", "Yuffie", "Cait Sith", "Vincent", "Cid"];
    private readonly IReadOnlyDictionary<int, CharacterAppearanceMapping> mappings;
    private readonly IReadOnlyDictionary<int, string> overrides;
    private readonly IReadOnlyDictionary<int, string> ff8Names;
    private readonly IReadOnlyDictionary<int, string> ff9Names;
    private readonly string[] ff7DefaultNames;

    internal Ff7CharacterPresentationIdentity(IEnumerable<CharacterAppearanceMapping> mappings, IReadOnlyDictionary<int, string>? overrides = null, IReadOnlyDictionary<int, string>? ff8Names = null, Func<int, string>? ff7DefaultName = null, IReadOnlyDictionary<int, string>? ff9Names = null)
    {
        CharacterAppearanceMapping[] associations = mappings.ToArray();
        CharacterMappingAssociations.Validate(associations);
        this.mappings = associations.ToDictionary(mapping => mapping.StoryCharacter);
        this.overrides = overrides?.ToDictionary() ?? [];
        this.ff8Names = ff8Names?.ToDictionary() ?? [];
        this.ff9Names = ff9Names?.ToDictionary() ?? [];
        ff7DefaultNames = ff7DefaultName is null ? NativeDefaultNames : Enumerable.Range(0, NativeDefaultNames.Length).Select(ff7DefaultName).ToArray();
    }

    internal static Ff7CharacterPresentationIdentity FromSave(CombinedSessionSave save)
    {
        GameplaySaveComponentDocument? document = save.Ff8Payload is { Length: > 0 } ? CrossoverSaveAdapter.ReadFf8(save) : null;
        return FromSave(save, document);
    }

    internal static Ff7CharacterPresentationIdentity FromSave(CombinedSessionSave save, GameplaySaveComponentDocument? document, Func<int, string>? ff7DefaultName = null, CrossoverAppearance? guests = null)
    {
        CharacterAppearanceMapping[] ninth = guests is null ? [] : save.MappingsFor(SessionGame.Ff7, SessionGame.Ff9);
        Dictionary<int, string> names = ninth.ToDictionary(mapping => mapping.StoryCharacter, mapping => guests!.GuestName(mapping.StoryCharacter) ?? throw new InvalidDataException("A visiting character has no name."));
        var eighth = CrossoverGuestRecord.PresentationMappings(save.Ff8GuestsInFf7, document?.Characters);
        return new(eighth.Concat(ninth), save.CharacterNameOverrides, ReadFf8Names(document?.Progression), ff7DefaultName, names);
    }

    internal static IReadOnlyDictionary<int, string> ReadFf8Names(GameplaySaveProgression? progression)
    {
        Dictionary<int, string> names = [];
        foreach ((int subject, string name) in progression?.OriginalResidue?.Names ?? [])
        {
            names[subject] = name;
        }
        foreach ((int subject, string name) in progression?.SceneFacts?.Names ?? [])
        {
            names[subject] = name;
        }
        return names;
    }

    internal Ff7CharacterDisplayIdentity Resolve(int storyCharacter, string nativeName)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(storyCharacter);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(storyCharacter, 10);
        if (Ff7NativeCharacterIdentity.IsFlashbackAlias(storyCharacter))
        {
            return new(nativeName, nativeName, SessionGame.Ff7, storyCharacter, false);
        }
        CharacterAppearanceMapping? mapping = mappings.GetValueOrDefault(storyCharacter);
        string defaultName = ff7DefaultNames[storyCharacter];
        if (mapping is null)
        {
            return new(nativeName, defaultName, SessionGame.Ff7, storyCharacter, false);
        }
        bool nativeDefault = nativeName == defaultName;
        if (mapping.AppearanceGame == SessionGame.Ff9)
        {
            defaultName = ff9Names[storyCharacter];
        }
        else
        {
            int subject = GameNames.CharacterSubject(mapping.AppearanceCharacter);
            defaultName = ff8Names.TryGetValue(subject, out string? selected) && !string.IsNullOrWhiteSpace(selected) ? selected : GameNames.DefaultName(subject);
        }
        string name = overrides.GetValueOrDefault(storyCharacter) ?? (nativeDefault ? defaultName : nativeName);
        return new(name, defaultName, mapping.AppearanceGame, mapping.AppearanceCharacter, true);
    }

    internal static CombinedSessionSave AcceptPresentationName(CombinedSessionSave save, int storyCharacter, string name, bool edited)
    {
        if (!edited)
        {
            return save;
        }
        string normalized = GameNames.Normalize(name);
        Dictionary<int, string> overrides = save.CharacterNameOverrides?.ToDictionary() ?? [];
        overrides[storyCharacter] = normalized;
        CombinedSessionSave result = save with { CharacterNameOverrides = overrides };
        result.ValidateCharacterNameOverrides();
        return result;
    }
}
