using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    public Func<int, string>? ResolveNameDefault { get; set; }

    private static int NativeNamingSubject(int argument) => argument switch
    {
        0 or 1 or 2 => argument,
        19 => GameNames.BokoSubject,
        20 => GameNames.GrieverSubject,
        _ when TryNativeGuardianForceName(argument, out _, out int id) => GameNames.GuardianForceSubject(id),
        _ => throw new NotSupportedException("Native naming argument has no supported persistent name subject.")
    };

    private string NativeCharacterName(int entity)
    {
        return Scene.Names.GetValueOrDefault(entity) ?? NameDefault(entity);
    }

    private string NameDefault(int entity) => ResolveNameDefault?.Invoke(entity) ?? GameNames.DefaultName(entity);
}
