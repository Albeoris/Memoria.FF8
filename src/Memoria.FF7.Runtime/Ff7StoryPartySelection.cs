namespace Memoria.FF7.Runtime;

public readonly record struct Ff7StoryPartySelection(int PartyNumber, int PartyCount, int RequiredMembers)
{
    public static Ff7StoryPartySelection Read(int parameter) => parameter switch
    {
        0 => new(1, 1, 3),
        >= 1 and <= 3 => new(1, 1, parameter),
        4 or 5 => new(parameter - 3, 2, 3),
        6 or 7 => new(parameter - 5, 3, 3),
        8 => new(3, 3, 2),
        _ => throw new NotSupportedException($"FFVII party selector parameter {parameter} requires its native roster contract.")
    };

    public bool Accepts(Ff7Progress progress, IReadOnlyList<int> members)
    {
        if (members.Count != 3 || members.Count(member => member != 255) != RequiredMembers)
        {
            return false;
        }
        int selected = 0;
        for (int slot = 0; slot < members.Count; slot++)
        {
            int original = progress.Party[slot];
            int member = members[slot];
            if (original != 255 && (progress.LockedCharacters & 1 << original) != 0 && member != original)
            {
                return false;
            }
            if (member == 255)
            {
                continue;
            }
            if ((uint)member > 8 || (progress.AvailableCharacters & 1 << member) == 0 || (selected & 1 << member) != 0 || (progress.LockedCharacters & 1 << member) != 0 && member != original)
            {
                return false;
            }
            selected |= 1 << member;
        }
        return true;
    }
}
