namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    /// <summary>Reads possible ordinary Attack sounds from the installed equipped sequence bindings without stepping battle state.</summary>
    public IReadOnlyCollection<uint> ReadInitialAttackSoundEffects()
    {
        HashSet<uint> effects = [];
        if (Frame != 0 || NativeHostCallbacks != 0 || Presentation is not { } presentation || definition.NativeCommandSequences.Length != 39)
        {
            return effects;
        }
        foreach (BattleCombatant actor in allies)
        {
            if (actor.IsActive && actor.NativeAttack is not null && actor.Abilities.Contains(BattleAbility.Attack))
            {
                byte command = PhysicalCommand(actor) == 12 ? (byte)12 : (byte)1;
                presentation.ReadInitialAttackSounds(actor.Id, NativeBattleActionGraphics.ResolvePlayerSequence(command, 0, 0, definition.NativeCommandSequences), IsGunbladeAttack(actor, BattleAbility.Attack), effects);
            }
        }
        return effects;
    }
}

public sealed partial class BattlePresentationProcess
{
    public NativeGlobalSoundProcess? NativeGlobalSoundProcess { get; private set; }

    internal void ReadInitialAttackSounds(string actorId, byte sequence, bool includeGunblade, HashSet<uint> effects)
    {
        if (resources.NativeGraphics?.Rules.ActorSounds1120 is not { } actorSounds || FindNativeGraphicsBinding(actorId) is not { } binding)
        {
            return;
        }
        NativeBattleGraphicsResource resource = binding.Resource;
        byte soundModel = binding.ModelId < 16 ? resource.SequenceSoundModelId ?? resource.CombatStyleModelId ?? binding.ModelId : binding.ModelId;
        byte triggerModel = binding.ModelId < 16 ? resource.CombatStyleModelId ?? binding.ModelId : binding.ModelId;
        if (includeGunblade && triggerModel < actorSounds.Length / NativeBattleActorSounds.SlotsPerModel)
        {
            effects.Add(NativeBattleTriggerAudio.ReadEffect(triggerModel, actorSounds));
        }
        try
        {
            NativeBattleSequenceDependencies.ReadSounds(resource, sequence, soundModel, actorSounds, effects);
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidDataException)
        {
            // Sequence services without a static operand contract still resolve sounds during playback.
        }
    }

    private void PublishNativeModuleSound(NativeBattleModuleSound sound, string? actorId = null, NativeBattleSequenceSound? sequence = null)
    {
        NativeBattleModelLifecycleServices? services = HasBattleEntry ? RequireHostedAudioFrameServices() : null;
        sound = sound.ResolvePan(NativeCamera?.Projection);
        if (services is null)
        {
            presentationSounds.Add(sound);
            return;
        }
        //46B2A0 writes the global original-ID slot before4699A0 can reject output.
        //The declared bufferless process owns allocation; host device availability is not simulation state.
        (NativeGlobalSoundProcess process, NativeBattleModuleSound committed) = sound.Commit46B2A0(NativeGlobalSoundProcess);
        NativeGlobalSoundProcess = process;
        services.EmitSound(committed, actorId, sequence);
        presentationSounds.Add(committed);
    }

    private void PublishNativeStopAllSounds(string message)
    {
        hostedFrameServices?.EmitStopAllSounds(message);
    }

    private NativeBattleModelLifecycleServices RequireHostedAudioFrameServices()
    {
        return hostedFrameServices ?? throw new InvalidOperationException("Hosted native audio requires an active presentation frame.");
    }

    private byte ReadNativeActionSoundModelId(NativeBattleGraphicsState graphics, BattleModelOwner owner)
    {
        byte identity = graphics.ActorModels.Get(owner).ModelId4 ?? throw new NotSupportedException("Native actor audio requires the actual loaded model BYTE4 identity.");
        NativeBattleGraphicsResource? resource = identity < 16 ? ReadStandingPresentationModelResource(graphics, owner) : null;
        return resource?.SequenceSoundModelId ?? resource?.CombatStyleModelId ?? identity;
    }

    private void PublishNativeSequenceSound(NativeBattleGraphicsState graphics, BattleModelOwner owner, NativeBattleGraphicsModel model, string actorId, NativeBattleSequenceCue cue)
    {
        graphics = graphics with { ActorModels = graphics.ActorModels.Set(owner, model) };
        NativeBattleSequenceSound source = new(checked((byte)cue.First), cue.Kind == NativeBattleSequenceCueKind.ActorSound, checked((byte)cue.Second), checked((ushort)cue.Third)) { OverrideOnContact4 = cue.OverrideSoundOnContact4 };
        NativeBattleModuleSound? sound = NativeBattleSequenceAudio.Resolve505AB0(source, owner, () => ReadNativeSequenceSoundTarget(graphics),
            index => ReadNativeActionSoundModelId(graphics, index),
            index => ReadNativeGraphicsBone(graphics, index, 241, 0),
            point => (NativeCamera?.Projection ?? throw new NotSupportedException("Native505AB0 requires its actual5011B0 projection.")).ReadPan(point),
            this.resources.NativeGraphics?.Rules.ActorSounds1120, source.OverrideOnContact4 ? nativeActionPackets.ReadActiveContact().Primary.HitFlags : null);
        if (sound is not null)
        {
            PublishNativeModuleSound(sound, actorId, source);
        }
    }

    internal BattleModelOwner? ReadNativeSequenceSoundTarget(NativeBattleGraphicsState graphics)
    {
        // Native505AB0 reads the retained target BYTE, including when its last action header has retired.
        return NativeEffectMemory?.CameraAliases?.ResolveTarget(graphics.ActorModels, graphics.NativeBindings);
    }
}
