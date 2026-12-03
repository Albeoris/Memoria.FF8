namespace Memoria.FF8.Runtime;

public static partial class NativeFieldRegistrationMachine
{
    public static (NativeFieldRegistrationState State, NativeBattleRetainedMemory Memory) RestoreTexturePresentation(NativeFieldRegistrationResources source, NativeFieldRegistrationState state, NativeBattleRetainedMemory memory)
    {
        if (source.ExecutableHash != NativeFieldRuntimeProfile.RemasteredEnImageHash)
        {
            return (state, memory);
        }
        NativeFieldTextureAnimations? history = memory.FieldTextureAnimations;
        bool missingIdentity = state.Resources.Any(resource => resource.Textures.Any(texture => texture.PlaneIdentity is null));
        if (!missingIdentity && history?.Planes is not null && history.Textures.All(row => row.Texture.PlaneIdentity.HasValue))
        {
            return (state, memory.FieldTexturePlaneCacheFresh is null ? memory with { FieldTexturePlaneCacheFresh = false } : memory);
        }
        state.RequireRuntimeProfile(source.ExecutableHash);
        if (state.FieldId != source.FieldId || state.OneHash != source.One.Sha256 || state.ProgramHash != source.ProgramHash)
        {
            throw new InvalidDataException("Field texture restoration requires its selected model and script resources.");
        }
        memory.Validate();
        if (missingIdentity)
        {
            var resources = state.Resources.ToBuilder();
            for (int i = 0; i < resources.Count; i++)
            {
                NativeFieldRegisteredResource resource = resources[i];
                NativeFieldOneModelEntry entry = source.Directory[resource.ModelId];
                var textures = resource.Textures.ToBuilder();
                for (int ordinal = 0; ordinal < textures.Count; ordinal++)
                {
                    uint identity;
                    if ((entry.Flag >> 28) == 0xA)
                    {
                        int alias = (byte)(entry.Flag >> 20);
                        NativeFieldRegisteredResource prior = resources.Take(i).Single(model => model.ModelId == alias);
                        identity = prior.Textures[ordinal].PlaneIdentity!.Value;
                    }
                    else
                    {
                        identity = NativeFieldTexturePlanes.SourceIdentity(entry.RawName.AsSpan(), ordinal + 1);
                    }
                    if (textures[ordinal].PlaneIdentity is uint recorded && recorded != identity)
                    {
                        throw new InvalidDataException("Retained texture identity disagrees with the selected model.");
                    }
                    textures[ordinal] = textures[ordinal] with { PlaneIdentity = identity };
                }
                resources[i] = resource with { Textures = textures.ToImmutable() };
            }
            state = state with { Resources = resources.ToImmutable() };
        }
        NativeFieldTextureAnimations restored = NativeFieldTextureAnimations.Register(state.OneHash, state.Resources.SelectMany(resource => resource.Textures), source.ExecutableHash);
        if (history is not null)
        {
            if (history.OneHash != state.OneHash || history.Textures.Length != restored.Textures.Length)
            {
                throw new InvalidDataException("Field copy history does not belong to the selected model registration.");
            }
            var rows = history.Textures.ToBuilder();
            for (int i = 0; i < rows.Count; i++)
            {
                NativeFieldRegisteredTexture original = rows[i].Texture;
                NativeFieldRegisteredTexture selected = restored.Textures[i].Texture;
                if ((original with { PlaneIdentity = original.PlaneIdentity ?? selected.PlaneIdentity }) != selected)
                {
                    throw new InvalidDataException("Field copy history disagrees with the original texture placement.");
                }
                rows[i] = rows[i] with { Texture = selected };
            }
            restored = history with { Textures = rows.ToImmutable(), Planes = history.Planes ?? restored.Planes };
        }
        memory = memory with { FieldTextureAnimations = restored, FieldTexturePlaneCacheFresh = false };
        state.Validate(memory);
        return (state, memory);
    }

    /// <summary>Reconstructs selected static model caches without replaying a callback or initializing a new eye sequence.</summary>
    public static NativeFieldRegistrationStep RehydrateInactiveResources(NativeFieldRegistrationResources source, NativeFieldRegistrationState previous, NativeBattleRetainedMemory retained, IReadOnlyList<NativeFieldRetainedActor> actors, IReadOnlyList<NativeFieldRetainedPresentation> presentation)
    {
        source.Validate();
        previous.Validate(retained);
        previous.RequireRuntimeProfile(source.ExecutableHash);
        if (previous.FieldId != source.FieldId || previous.ProgramHash != source.ProgramHash || !previous.Instances.Select(instance => (instance.ObjectId, instance.ModelId)).SequenceEqual(actors.Select(actor => (actor.ObjectId, actor.ModelId))) || !actors.Select(actor => actor.ObjectId).SequenceEqual(presentation.Select(actor => actor.ObjectId)))
        {
            throw new InvalidDataException("Model cache rehydration requires the same field program and retained actor/model bindings.");
        }
        if (presentation.Any(actor => actor.EyeMode != 0))
        {
            throw new NotSupportedException("Changed model resources with active eye commands require semantic eye-progress rehydration; static cache reconstruction cannot reset them.");
        }
        NativeBattleFileStaging storage = retained.FileStaging!;
        if (previous.Instances.Where(instance => instance.ModelId >= 0).Any(instance => (storage.Read(instance.Address + 114, 1)[0] & 0xF0) != 0))
        {
            throw new NotSupportedException("Changed model resources with active native eye progression cannot be reconstructed as static caches.");
        }
        if (retained.FieldTextureAnimations is { } animations)
        {
            animations.Validate();
            if (animations.Textures.Any(animation => animation.Frames.Length != 0 || animation.CurrentFrame != -1) || animations.Planes is { } planes && planes.Slots.Any(plane => plane.Closed || plane.Pending != 0 || plane.Retain))
            {
                throw new NotSupportedException("Changed model resources with retained texture-copy or eye-plane progress require semantic copy-history rehydration; static cache reconstruction cannot discard it.");
            }
        }
        if (retained.EffectMemory?.Textures is { Count: not 0 })
        {
            throw new NotSupportedException("Model cache reconstruction cannot replace resources while native VRAM operations are pending.");
        }
        NativeFieldRegistrationStep rebuilt = Register(previous.MemoryLayout.Entry, source, actors, retained);
        // Snapshot rehydration retains the sampled phase even when the actor owns automatic animation.
        NativeFieldRetainedPresentation[] sampled = presentation.Select(actor => actor with { Animation = actor.AutoAnimation ? actor.BaseAnimation : actor.Animation, AutoAnimation = false }).ToArray();
        NativeBattleFieldResourceReloadResult restored = RestoreRetainedPresentation(rebuilt.State, rebuilt.Memory, sampled);
        return rebuilt with { Memory = restored.Memory };
    }
}
