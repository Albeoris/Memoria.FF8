using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private readonly Dictionary<ushort, NativeBattleGilgameshEffectResources> nativeGilgameshEffectResourcesByEffect = [];

    public NativeBattleGilgameshEffectResources ReadNativeGilgameshEffectResources(ushort effect = 330)
    {
        NativeBattleGilgameshProfile profile = NativeBattleGilgameshProfile.ForEffect(effect);
        if (!nativeGilgameshEffectResourcesByEffect.TryGetValue(effect, out NativeBattleGilgameshEffectResources? selected))
        {
            int initialStreamNumber = BinaryPrimitives.ReadInt32LittleEndian(ReadNativeMemory().Read(profile.InitialStreamAddress, 4));
            selected = new(ReadNativeGilgameshResources(effect), ReadNativeGilgameshModelResources(), ReadNativeGilgameshDirectorResources(effect), ReadNativeGilgameshFlareResources(), ReadNativeGilgameshOpeningResources(), ReadNativeGilgameshParticleResources(), ReadNativeGilgameshMeshAuxiliaryResources(), ReadNativeGilgameshCommonParticleResources(), ReadNativeGilgameshPointResources(), ReadNativeGilgameshFinalRingResource(), ReadNativeGilgameshOpeningFlareResources(), initialStreamNumber, ReadNativeGilgameshSwordParticleResources(), ReadNativeGilgameshSwordTrailResources())
            {
                Masamune = effect == 328 ? ReadNativeMasamuneResources() : null,
                Zantetsuken = effect == 327 ? ReadNativeZantetsukenResources() : null
            };
            nativeGilgameshEffectResourcesByEffect.Add(effect, selected);
        }
        return selected;
    }
}
