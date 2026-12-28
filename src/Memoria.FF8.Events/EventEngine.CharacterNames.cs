using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed record CharacterNamePresentation(string Name, string DefaultName, Action<string> Accept);

public sealed partial class EventEngine
{
    public Func<int, string>? ResolveNameDefault { get; set; }
    public Func<int, CharacterNamePresentation?>? ResolveNamePresentation { get; set; }
    public string? PendingNameReset => PendingNameSubject is int subject ? ResolveNamePresentation?.Invoke(subject)?.DefaultName ?? NameDefault(subject) : null;

    private static int NativeNamingSubject(int argument) => argument switch
    {
        0 or 1 or 2 => argument,
        19 => GameNames.BokoSubject,
        20 => GameNames.GrieverSubject,
        _ when TryNativeGuardianForceName(argument, out _, out int id) => GameNames.GuardianForceSubject(id),
        _ => throw new NotSupportedException("Native naming argument has no supported persistent name subject.")
    };

    public void SetNativeEntityName(int subject, string name)
    {
        // MENUNAME already asks for the companion's name. Reuse it even if Rinoa joins later.
        if (subject is 2 or GameNames.BokoSubject && services.CharacterVitals is { } vitals)
        {
            NativeCharacterVitals named = vitals.WithCompanionName(subject, name);
            if (!ReferenceEquals(vitals, named))
            {
                services.SetCharacterVitals(named);
            }
        }
        Scene.Names[subject] = name;
    }

    private string NativeCharacterName(int entity)
    {
        return ResolveNamePresentation?.Invoke(entity)?.Name ?? Scene.Names.GetValueOrDefault(entity) ?? NameDefault(entity);
    }

    private string NameDefault(int entity) => ResolveNameDefault?.Invoke(entity) ?? GameNames.DefaultName(entity);
}
