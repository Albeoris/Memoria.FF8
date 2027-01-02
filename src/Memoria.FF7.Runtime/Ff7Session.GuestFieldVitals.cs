using Memoria.FF7.Events;

﻿namespace Memoria.FF7.Runtime;

public sealed record Ff7GuestFieldVitalsView(int StoryCharacter, string Name, int Level, ushort Hp, ushort MaximumHp)
{
    public uint? Experience { get; init; }
    public ushort Mp { get; init; }
    public ushort MaximumMp { get; init; }
    public bool? BackRow { get; init; }
}

public interface IFf7GuestFieldVitals
{
    Ff7GuestEncounterRate EncounterRate => Ff7GuestEncounterRate.Normal;
    Ff7GuestFieldVitalsView Read();
    void Recover(bool clearStatuses);
    void AddHitPoints(short amount);
    void SubtractHitPoints(short amount)
    {
        throw new NotSupportedException("The guest field-vitals adapter has no native hit-point subtraction contract.");
    }

    IReadOnlyList<Ff7GuestFieldVitalsView> ReadAll() => [Read()];
    IReadOnlyList<int> StoryCharacters => [Read().StoryCharacter];

    void RecoverCharacters(IReadOnlyCollection<int> storyCharacters, bool clearStatuses)
    {
        if (storyCharacters.Contains(Read().StoryCharacter))
        {
            Recover(clearStatuses);
        }
    }

    void AddHitPoints(int storyCharacter, short amount)
    {
        if (storyCharacter == Read().StoryCharacter)
        {
            AddHitPoints(amount);
        }
    }

    void SubtractHitPoints(int storyCharacter, short amount)
    {
        if (storyCharacter == Read().StoryCharacter)
        {
            SubtractHitPoints(amount);
        }
    }
}

public interface IFf7GuestFieldRecovery : IFf7GuestFieldVitals
{
    void SetFieldHitPoints(int storyCharacter, ushort hitPoints);

    void SetFieldVitals(int storyCharacter, ushort hitPoints, ushort magicPoints)
    {
        if (magicPoints != 0)
        {
            throw new NotSupportedException("The selected guest does not support MP recovery.");
        }
        SetFieldHitPoints(storyCharacter, hitPoints);
    }
}

public interface IFf7GuestFieldRows
{
    bool TryToggleRow(int storyCharacter);
}

public enum Ff7GuestEncounterRate
{
    Normal,
    Half,
    None
}

public interface IFf7GuestFieldEntry
{
    IFf7GuestFieldVitals? ForParty(IReadOnlyList<int> party);
    void Commit();
}

public sealed partial class Ff7Session
{
    private IFf7GuestFieldVitals? guestFieldVitals;
    public Func<int, int?>? ReadGuestRosterLevel { get; set; }
    public Func<IFf7GuestFieldEntry>? BeginGuestFieldEntry { get; set; }
    public IFf7GuestFieldVitals? GuestFieldVitals
    {
        get => fieldEntryGuests is { } candidate ? candidate.ForParty(Progress.Party) : guestFieldVitals;
        set => guestFieldVitals = value;
    }

    private Ff7Progress PreserveGuestFieldCharacters(Ff7Progress before, Ff7Progress after)
    {
        return PreserveGuestFieldCharacters(before, after, GuestFieldVitals);
    }

    private static Ff7Progress PreserveGuestFieldCharacters(Ff7Progress before, Ff7Progress after, IFf7GuestFieldVitals? guest)
    {
        if (guest is null)
        {
            return after;
        }
        IReadOnlyList<int> storyCharacters = guest.StoryCharacters;
        return after with { Characters = after.Characters.Select(character => storyCharacters.Contains(character.Id) ? before.Characters.Single(dormant => dormant.Id == character.Id) : character).ToArray() };
    }

    internal static Ff7PartyRecoveryResult ApplyFieldHitPointAdjustment(Ff7Progress progress, FieldHitPointCommand command, IReadOnlyList<ReadOnlyMemory<byte>> materia, IReadOnlyList<short> modifiers, IFf7GuestFieldVitals? guest, Action<Action> publish)
    {
        IReadOnlyList<int>? guestStoryCharacters = guest?.StoryCharacters;
        Ff7PartyRecoveryResult adjusted = command.Subtract
            ? Ff7NativePartyRecovery.SubtractHitPoints(progress, command.Character, command.Amount, materia, modifiers, guestStoryCharacters)
            : Ff7NativePartyRecovery.AddHitPoints(progress, command.Character, command.Amount, materia, modifiers, guestStoryCharacters);
        if (guest is not null && guestStoryCharacters?.Contains(command.Character) == true && progress.Party.Take(3).Contains(command.Character))
        {
            publish(() =>
            {
                if (command.Subtract)
                {
                    guest.SubtractHitPoints(command.Character, command.Amount);
                }
                else
                {
                    guest.AddHitPoints(command.Character, command.Amount);
                }
            });
        }
        return adjusted;
    }
}
