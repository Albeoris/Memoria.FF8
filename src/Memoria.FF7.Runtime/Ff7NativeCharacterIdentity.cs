namespace Memoria.FF7.Runtime;

/// <summary>Maps main-party identities to the nine physical native character records.</summary>
public static class Ff7NativeCharacterIdentity
{
    public static bool IsFlashbackAlias(int identity) => identity is 9 or 10;

    public static int RecordId(int identity)
    {
        return identity switch
        {
            >= 0 and <= 8 => identity,
            9 => 6,
            10 => 7,
            _ => throw new InvalidDataException("FFVII party identity has no supported native character record.")
        };
    }

    public static bool IsPartyMember(IReadOnlyList<int> party, int recordId)
    {
        for (int slot = 0; slot < party.Count; slot++)
        {
            int identity = party[slot];
            if (identity != 255 && RecordId(identity) == recordId)
            {
                return true;
            }
        }
        return false;
    }

    public static Ff7CharacterState? ActiveRecord(Ff7Progress progress, int identity)
    {
        if (identity == 255 || Array.IndexOf(progress.Party, identity) < 0)
        {
            return null;
        }

        int recordId = RecordId(identity);
        Ff7CharacterState? match = null;
        foreach (Ff7CharacterState character in progress.Characters)
        {
            if (character.Id == recordId)
            {
                if (match is not null)
                {
                    throw new InvalidOperationException("FFVII party identity resolves to more than one character record.");
                }
                match = character;
            }
        }
        return match ?? throw new InvalidOperationException("FFVII party identity has no active character record.");
    }
}
