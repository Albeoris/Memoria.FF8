using System.Text.Json;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    private sealed record RosterSave(int Version, string Language, GameProgress Progress) : SaveHeader(Version, Language);

    public static string[] ReadRosterNames(Ff9Resources resources, ReadOnlySpan<byte> payload)
    {
        return ReadRoster(resources, payload).Select(entry => entry.Name).ToArray();
    }

    public static (string Name, int SerialId)[] ReadRoster(Ff9Resources resources, ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            GameProgress initial = new();
            PartyState.Initialize(resources.Party, initial);
            return initial.Party.Members.Select(member => (initial.CharacterName(resources, member), (int)member.SerialId)).ToArray();
        }
        RosterSave save = JsonSerializer.Deserialize<RosterSave>(payload, SaveOptions) ?? throw new InvalidDataException("Empty FFIX save.");
        if (save.Version is not (1 or 2) || save.Language != resources.Language || save.Progress?.Party is not { } party)
        {
            throw new InvalidDataException("Unsupported FFIX party or event language.");
        }
        party.ValidateAndRestore(resources.Party);
        return party.Members.Select(member => (save.Progress.CharacterName(resources, member), (int)member.SerialId)).ToArray();
    }
}
