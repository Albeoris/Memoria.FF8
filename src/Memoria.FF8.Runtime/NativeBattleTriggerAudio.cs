using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public static class NativeBattleTriggerAudio
{
    public static NativeBattleModuleSound Resolve501640(byte modelId, NativeBattleVector position, byte pan, ImmutableArray<uint>? actorSounds1120)
    {
        return new(ReadEffect(modelId, actorSounds1120), 0, new(position.X, position.Y, position.Z, 0)) { Pan = pan };
    }

    internal static uint ReadEffect(byte modelId, ImmutableArray<uint>? actorSounds1120)
    {
        ImmutableArray<uint> sounds = actorSounds1120 ?? throw new NotSupportedException("Native501640 requires its installed actor sound table.");
        if (!NativeBattleActorSounds.IsValid(sounds) || modelId >= sounds.Length / NativeBattleActorSounds.SlotsPerModel)
        {
            throw new InvalidDataException("Native501640 requires a valid actor identity in the selected sound table.");
        }
        int soundIndex = modelId * 7 + (modelId == 0 ? 1 : 0);
        return sounds[soundIndex];
    }
}
