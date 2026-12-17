namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public bool CanStoreNativeBattleFieldReturn => true;

    private static bool SameFieldReturnOwners(NativeBattleRetainedMemory allowed, NativeBattleRetainedMemory actual)
    {
        static IEnumerable<NativeBattleStorageReference?> References(NativeBattleRetainedMemory memory)
        {
            return NativeBattleStorageGraphViews.Enumerate(memory).Select(arena => arena.StorageReference);
        }

        static NativeBattleRetainedMemory UnchangedOwners(NativeBattleRetainedMemory memory)
        {
            return memory with { FileStaging = null, EffectMemory = null, ModelCpuResources = null, FieldTextureAnimations = null, Stage = null, StorageGraph = null };
        }

        // Capture can rebind views even inside a shared input. Compare all links and authority
        // metadata before skipping payloads with identical sources.
        if (!References(allowed).SequenceEqual(References(actual)))
        {
            // Independent copies may visit shared objects in a different order.
            return SameStoredValue(allowed, actual);
        }
        if (!SameStoredValue(allowed.StorageGraph, actual.StorageGraph))
        {
            return false;
        }
        // Stage overlays are detached even when identical. Compare them separately so that
        // a cloned overlay does not force serialization of unrelated retained payloads.
        NativeBattleRetainedMemory first = UnchangedOwners(allowed);
        NativeBattleRetainedMemory second = UnchangedOwners(actual);
        return SameStoredValue(allowed.Stage, actual.Stage) && (first == second || SameStoredValue(first, second));
    }

    private static bool SameStoredValue<T>(T first, T second)
    {
        return ReferenceEquals(first, second) || System.Text.Json.JsonElement.DeepEquals(System.Text.Json.JsonSerializer.SerializeToElement(first, CompactJsonOptions), System.Text.Json.JsonSerializer.SerializeToElement(second, CompactJsonOptions));
    }

    public void SetNativeBattleFieldReturn(NativeBattleFieldReturnOwners owners)
    {
        ArgumentNullException.ThrowIfNull(owners);
        owners.Music.MusicProcess.Validate();
        owners.Music.SoundProcess.Validate();
        owners.Music.Receipt.Validate();
        owners.Controls.Validate();
        owners.SeeD.Validate();
        owners.Timer.Validate();
        owners.Salary.Validate();
        owners.Vibration.Validate();
        owners.Fade.Validate();
        owners.Memory.Validate();
        if ((owners.CrtRandomBefore is null) != (owners.CrtRandomAfter is null) || owners.CrtRandomBefore is not null && State.CrtRandom != owners.CrtRandomBefore)
        {
            throw new InvalidDataException("Native field registration CRT receipt differs from its actual process owner.");
        }
        NativeBattleRetainedMemory memory = State.NativeBattleMemory ?? throw new NotSupportedException("Native field return requires its actual retained battle process memory.");
        NativeBattleRetainedMemory? acceptedFieldMemory = null;
        if (owners.ReloadedMemory is { } reloaded)
        {
            reloaded.Validate();
            NativeBattleRetainedMemory allowed = memory with { FileStaging = reloaded.FileStaging, EffectMemory = reloaded.EffectMemory, ModelCpuResources = reloaded.ModelCpuResources, FieldTextureAnimations = reloaded.FieldTextureAnimations };
            // The four replacement subtrees are the same inputs to both captures. Their bytes
            // cannot differ, but a link to another owner can change their view metadata.
            NativeBattleRetainedMemory detachedAllowed = NativeBattleStorageSnapshots.Capture(allowed);
            NativeBattleRetainedMemory detachedReloaded = NativeBattleStorageSnapshots.Capture(reloaded);
            if (!SameFieldReturnOwners(detachedAllowed, detachedReloaded))
            {
                throw new InvalidDataException("Native field resource reload changed an unrelated retained battle owner.");
            }
            acceptedFieldMemory = NativeFieldEyeProcess.EnsureOwnedMemory(reloaded);
            memory = detachedReloaded;
        }
        memory = memory with { MusicProcess = owners.Music.MusicProcess, VibrationProcess = owners.Vibration };
        memory.Validate();
        GameState candidate = State with { Battle = null, NativeBattleMemory = memory, CrtRandom = owners.CrtRandomAfter ?? State.CrtRandom, WorldControls = owners.Controls, SeeD = owners.SeeD, ExamTimer = owners.Timer, GlobalSoundProcess = owners.Music.SoundProcess, SalaryPresentation = owners.Salary, VibrationProcess = owners.Vibration, FieldFade = owners.Fade, EventMemory = owners.Memory };
        candidate = AdvanceNativePlaytime(candidate);
        ValidateLiveEventMemoryOwners(candidate, owners.Memory);
        ValidateBattleFactsCheckpoint(candidate);
        State = candidate;
        liveFieldMemory = acceptedFieldMemory is null ? null : acceptedFieldMemory with { MusicProcess = owners.Music.MusicProcess, VibrationProcess = owners.Vibration };
    }
}
