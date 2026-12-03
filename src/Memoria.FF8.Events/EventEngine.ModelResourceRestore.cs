using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    /// <summary>Reconstructs inactive physical model caches from the currently selected resources without executing a game callback.</summary>
    public bool RehydrateNativeModelResources()
    {
        if (Scene.NativeFieldRegistration is not { } registration)
        {
            return false;
        }
        NativeFieldRegistrationResources source = ReadNativeFieldRegistrationResources?.Invoke() ?? throw new NotSupportedException("Model restoration requires the selected field registration resources.");
        registration.RequireRuntimeProfile(source.ExecutableHash);
        bool changed = registration.OneHash != source.One.Sha256 || registration.Resources.Any(resource => (ReadNativeModelRegistrationParts ?? ReadNativeModelParts)?.Invoke(resource.ModelId) is not { } definition || definition.SourceHash != resource.SourceHash || definition.SourceOffset != resource.SourceOffset);
        if (!changed && (source.ExecutableHash != NativeFieldRuntimeProfile.RemasteredEnImageHash || Scene.NativeEyeProcess is null))
        {
            return false;
        }
        NativeFieldEyeProcess process = ReadCurrentNativeEyeProcess(Scene.NativeEyeProcess ?? throw new NotSupportedException("Model resource restoration requires the retained physical presentation owner."));
        if (!changed)
        {
            var restored = NativeFieldRegistrationMachine.RestoreTexturePresentation(source, registration, process.Memory);
            if (ReferenceEquals(restored.Memory, process.Memory))
            {
                return false;
            }
            PublishRestoredModelResources(restored.State, process with { Memory = restored.Memory });
            return true;
        }
        if (services is not GameSession session || session.HasActiveBattle || Scene.NativeBattleFieldReloadState is not null)
        {
            throw new NotSupportedException("Model resource replacement cannot reconstruct caches during a pending battle resource transaction.");
        }
        NativeFieldRetainedActor[] retained = registration.Instances.Select(instance =>
        {
            EventObject script = program!.Objects[instance.ObjectId];
            return new NativeFieldRetainedActor(instance.ObjectId, instance.ModelId, script.Label, checked(script.Label + script.Scripts.Count));
        }).ToArray();
        NativeFieldRetainedPresentation[] presentation = RetainedModelPresentation(registration);
        NativeFieldRegistrationStep rebuilt = NativeFieldRegistrationMachine.RehydrateInactiveResources(source, registration, process.Memory, retained, presentation);
        NativeFieldEyeProcess next = new(process.Version, rebuilt.Memory, process.CrtRandom);
        PublishRestoredModelResources(rebuilt.State, next);
        return true;
    }

    private void PublishRestoredModelResources(NativeFieldRegistrationState registration, NativeFieldEyeProcess next)
    {
        next.Validate(registration);
        Scene.NativeFieldRegistration = registration;
        if (services is GameSession session && session.OwnsNativeFieldMemory(FieldId))
        {
            PublishNativeFieldEyeProcess(next);
        }
        else
        {
            Scene.NativeEyeProcess = next;
        }
    }

    private NativeFieldRetainedPresentation[] RetainedModelPresentation(NativeFieldRegistrationState registration)
    {
        return registration.Instances.Select(instance =>
        {
            ActorState actor = actors[instance.ObjectId];
            NativeActorAnimationHeader header = RequireNativeAnimationHeader(actor);
            NativeActorPartyFlags flags = actor.NativePartyFlags ?? throw new NotSupportedException("Model resource restoration requires retained animation flags.");
            byte renderer = actor.NativeRendererMode599 ?? throw new NotSupportedException("Model resource restoration requires retained renderer mode.");
            System.Numerics.Vector3 color = actor.PolygonColor ?? throw new NotSupportedException("Model resource restoration requires retained polygon color.");
            if (!ValidNativePolygonColor(color))
            {
                throw new InvalidDataException("Retained model polygon color is outside its byte domain.");
            }
            NativeActorEyes eyes = actor.NativeEyes ?? throw new NotSupportedException("Model resource restoration requires retained logical eye state.");
            return new NativeFieldRetainedPresentation(actor.ObjectId, header.AnimationId, header.Frame, flags.AutoAnimation4, checked((byte)actor.BaseAnimationId), actor.Visible, renderer, actor.RootTranslationZ, (byte)color.X, (byte)color.Y, (byte)color.Z, actor.ResolvedModelAdditionalControlDisabled, actor.PrimitiveTransparencyEnabled, eyes.Mode) { EyeBlinkParameter611 = actor.NativeEyeBlinkParameter611 };
        }).ToArray();
    }

    private void RestoreLegacyModelResources(GameSession session)
    {
        if (Scene.NativeFieldInitialization?.Stage != NativeFieldInitializationStage.Completed || !defaultsStarted)
        {
            return;
        }
        InitializeNativeFieldEyeProcess(applyEyeModes: false);
        if (Scene.NativeFieldRegistration is not { } registration || Scene.NativeEyeProcess is not { } process)
        {
            return;
        }
        NativeFieldRetainedPresentation[] sampled = RetainedModelPresentation(registration);
        for (int index = 0; index < sampled.Length; index++)
        {
            sampled[index] = sampled[index] with { AutoAnimation = false };
        }
        NativeBattleFieldResourceReloadResult result = NativeFieldRegistrationMachine.RestoreRetainedPresentation(registration, process.Memory, sampled, session.State.CrtRandom);
        foreach (var instance in registration.Instances)
        {
            ActorState actor = actors[instance.ObjectId];
            if (actor.NativeEyes is { Mode: not 0 } eyes)
            {
                byte? backend = instance.ModelId >= 0 && ReadNativeEyes?.Invoke(instance.ModelId) is { Bank.Length: > 0 } ? (byte)(result.Memory.FileStaging!.Read(instance.Address + 114, 1)[0] & 0xF0) : null;
                actor.NativeEyes = eyes with { BoundModelId = instance.ModelId, BackendHighNibble114 = backend };
            }
        }
        // Rehydrating an old visual sample must not consume the live game's next random number.
        PublishNativeFieldEyeProcess(new(process.Version, result.Memory, process.CrtRandom));
    }
}
