using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private NativeWorldSalaryState PrepareFootstepSounds(WorldState world, NativeWorldSalaryState salary, List<GlobalSoundRequest> sounds)
    {
        salary = salary.SampleFootstepSounds(world, out byte contacts);
        for (int slot = 0; slot < 2; slot++)
        {
            if ((contacts & (1 << slot)) == 0)
            {
                continue;
            }

            var (id, mask, pan, volume) = assets.ReadWorldFootstepSound(slot);
            NativeGlobalSoundProcess process = salary.SoundProcess ?? throw new NotSupportedException("World footsteps require the current global sound allocator.");
            if (PrepareGlobalSound is { } prepare)
            {
                PreparedGlobalSoundEmission prepared = prepare(id, mask, pan, volume, process);
                sounds.Add(prepared.Request);
                process = prepared.Process;
            }
            else
            {
                // Standalone scene simulation still advances the shared voice owner.
                process = process.RecordEffect(id, mask, out _);
            }
            salary = salary.WithSoundProcess(process);
        }
        return salary;
    }

    private void PublishFootstepSounds(List<GlobalSoundRequest> sounds)
    {
        foreach (GlobalSoundRequest sound in sounds)
        {
            PublishFootstepSound?.Invoke(sound);
        }
    }
}
