using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    public NativeBattleShatterProgram? ReadNativeShatterProgram(ushort effect)
    {
        if (NativeEffectPresentationPolicies.EntityShatter(resources, effect) is not { } settings)
        {
            return null;
        }
        _ = GameDataResources.RequireNativeRuntimeProfile(resources);
        IGameNativeMemorySource memory = ReadNativeMemory();
        NativeBattleStaticMeshResource whole = NativeBattleEffectStaticResourcesReader.ReadMesh(memory, settings.Model);
        NativeBattleStaticMeshResource? burst = settings.BurstTicks == 0 ? null : NativeBattleEffectStaticResourcesReader.ReadMesh(memory, settings.BurstModel);
        return NativeBattleShatterProgram.Prepare(settings, whole, burst);
    }
}
