namespace Memoria.FF7.Runtime;

public static class WorldRoster
{
    public static int Count(SessionGame game) => game switch
    {
        SessionGame.Ff7 or SessionGame.Ff9 => 9,
        SessionGame.Ff8 => 11,
        _ => throw new NotSupportedException($"Unknown game {game}.")
    };

    public static void Validate(IEnumerable<CharacterAppearanceMapping> mappings, bool allowLegacyDuplicates = false)
    {
        HashSet<(SessionGame, int)> roles = [];
        HashSet<(SessionGame, SessionGame, int)> guests = [];
        foreach (CharacterAppearanceMapping mapping in mappings)
        {
            if (mapping is null || mapping.StoryGame == mapping.AppearanceGame ||
                (uint)mapping.StoryCharacter >= Count(mapping.StoryGame) || (uint)mapping.AppearanceCharacter >= Count(mapping.AppearanceGame) ||
                string.IsNullOrWhiteSpace(mapping.RigProfile) || !roles.Add((mapping.StoryGame, mapping.StoryCharacter)))
            {
                throw new NotSupportedException("A substitution requires a unique story role, a foreign character and a rig profile.");
            }
            if (!guests.Add((mapping.StoryGame, mapping.AppearanceGame, mapping.AppearanceCharacter)) &&
                !(allowLegacyDuplicates && mapping.StoryGame == SessionGame.Ff7 && mapping.AppearanceGame == SessionGame.Ff8))
            {
                throw new InvalidDataException("A guest cannot occupy two roles in the same world.");
            }
        }
    }
}
