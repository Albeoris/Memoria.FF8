using Memoria.FF7.Runtime;

namespace Memoria.FF8;

/// <summary>Directed character associations retain both games' original story slots.</summary>
internal static class CharacterMappingAssociations
{
    internal const string GuestProfile = "memoria-world-guest-v1";

    internal static void Validate(IEnumerable<CharacterAppearanceMapping> mappings)
    {
        WorldRoster.Validate(mappings, allowLegacyDuplicates: true);
        foreach (CharacterAppearanceMapping mapping in mappings)
        {
            if (mapping.StoryGame != SessionGame.Ff7 || mapping.AppearanceGame != SessionGame.Ff8)
            {
                if (mapping.RigProfile != GuestProfile)
                {
                    throw new NotSupportedException("Unsupported guest profile.");
                }
                continue;
            }
            bool legacy = mapping.RigProfile is Ff7ModelAppearance.StandardFieldSquallProfileVersion or Ff7ModelAppearance.LegacyStandardFieldSquallProfileVersion;
            if ((!legacy && mapping.RigProfile != Ff7ModelAppearance.GeneralFieldProfileVersion) || (legacy && (mapping.StoryCharacter != 0 || mapping.AppearanceCharacter != 0)))
            {
                throw new NotSupportedException("This association requires an unsupported character or appearance profile.");
            }
        }
    }

    internal static CharacterAppearanceMapping[] Assign(IEnumerable<CharacterAppearanceMapping> mappings, int story, int appearance)
    {
        return Assign(mappings, SessionGame.Ff7, story, SessionGame.Ff8, appearance);
    }

    internal static CharacterAppearanceMapping[] Assign(IEnumerable<CharacterAppearanceMapping> mappings, SessionGame host, int story, SessionGame origin, int appearance)
    {
        string profile = host == SessionGame.Ff7 && origin == SessionGame.Ff8 ? Ff7ModelAppearance.GeneralFieldProfileVersion : GuestProfile;
        return Normalize(mappings.Where(mapping => mapping.StoryGame != host || mapping.StoryCharacter != story && (mapping.AppearanceGame != origin || mapping.AppearanceCharacter != appearance))
            .Append(new(host, story, origin, appearance, profile)));
    }

    internal static CharacterAppearanceMapping[] Normalize(IEnumerable<CharacterAppearanceMapping> mappings)
    {
        CharacterAppearanceMapping[] source = mappings.ToArray();
        Validate(source);
        return source.Reverse().DistinctBy(mapping => (mapping.StoryGame, mapping.AppearanceGame, mapping.AppearanceCharacter)).OrderBy(mapping => mapping.StoryGame).ThenBy(mapping => mapping.StoryCharacter).ToArray();
    }
}
