namespace Memoria.FF8.Assets;

internal sealed record NativeAbilityLayout(int JunctionCount, int CommandCount, int StatCount, int CharacterCount, int PartyCount, int GuardianCount, int MenuCount)
{
    public const int MaximumCount = byte.MaxValue;
    public static NativeAbilityLayout Original { get; } = new(20, 19, 19, 20, 5, 9, 24);

    public int FirstCommand => JunctionCount;
    public int FirstStat => FirstCommand + CommandCount;
    public int FirstCharacter => FirstStat + StatCount;
    public int FirstParty => FirstCharacter + CharacterCount;
    public int FirstGuardian => FirstParty + PartyCount;
    public int FirstMenu => FirstGuardian + GuardianCount;
    public int Count => FirstMenu + MenuCount;

    public void Validate()
    {
        if (JunctionCount is < 1 or > 127 || CommandCount is < 0 or > 126 || StatCount is < 0 or > 126 || CharacterCount is < 0 or > 126 || PartyCount is < 0 or > 126 || GuardianCount is < 0 or > 254 || MenuCount is < 0 or > 32 || FirstGuardian > 127 || Count > MaximumCount)
        {
            throw new InvalidDataException("Native ability groups exceed the supported command, passive, GF or menu ID ranges.");
        }
    }
}
