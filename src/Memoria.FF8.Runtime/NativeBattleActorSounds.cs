using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public static class NativeBattleActorSounds
{
    public const int SlotsPerModel = 7;
    public const int OriginalModels = 160;
    public const int ExtendedModels = 216;
    public const int ExtendedByteLength = ExtendedModels * SlotsPerModel * sizeof(uint);

    public static bool IsValid(ImmutableArray<uint> sounds)
    {
        return !sounds.IsDefault && sounds.Length is OriginalModels * SlotsPerModel or ExtendedModels * SlotsPerModel;
    }
}
