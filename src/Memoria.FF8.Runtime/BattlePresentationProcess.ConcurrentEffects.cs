using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    internal sealed record ConcurrentEffectSnapshot(BattleActionHeaderReference Header, BattlePresentationSnapshot Process, NativeBattleConcurrentEffectVisual? Visual, bool Complete);

    private sealed record ConcurrentEffect(BattleActionHeaderReference Header, BattlePresentationProcess Process)
    {
        internal NativeBattleConcurrentEffectVisual? Visual { get; set; }
        internal bool Complete { get; set; }
    }

    private ImmutableArray<ConcurrentEffect> concurrentEffects = [];
    private bool HasRunningConcurrentEffects => !concurrentEffects.IsEmpty && concurrentEffects.Any(effect => !effect.Complete);

    private static ImmutableArray<BattleActionHeaderReference> PrepareConcurrentEffectHeaders(NativeBattleActionPacketsState packets, BattleActionHeaderReference primary, int count)
    {
        NativeBattleActionHeaderSlot first = packets.ReadHeader(primary);
        if (count is < 1 or > 5 || first is not { Command: 2, Effect: > 0, RepeatModeMinusOne: 0 })
        {
            throw new InvalidDataException("Concurrent magic requires a primary single-cast spell effect.");
        }

        var results = ImmutableArray.CreateBuilder<BattleActionHeaderReference>(count);
        for (int offset = 1; offset <= count; offset++)
        {
            BattleActionHeaderReference reference = primary.Advance(offset);
            NativeBattleActionHeaderSlot header = packets.ReadHeader(reference);
            if (header is not { Command: 2, Effect: > 0, RepeatModeMinusOne: 0 } || header.Source != first.Source || header.ReadContactCount() == 0)
            {
                throw new InvalidDataException("Each concurrent spell requires an independent effect header and contact owner from its caster.");
            }
            results.Add(reference);
        }
        return results.MoveToImmutable();
    }

    private NativeBattleGraphicsState AdvanceConcurrentEffects(NativeBattleGraphicsState graphics)
    {
        if (hostedPresentationInvocation is not { ConcurrentHeaders.IsEmpty: false } invocation)
        {
            return graphics;
        }
        if (concurrentEffects.IsEmpty)
        {
            if (graphics.OriginalEffect is not { ReturnedDescriptor: not null, Parameters: { } parameters } || parameters.Header != invocation.Header)
            {
                return graphics;
            }
            concurrentEffects = invocation.ConcurrentHeaders.Select(reference => new ConcurrentEffect(reference, CreateConcurrentEffect(graphics, reference))).ToImmutableArray();
        }

        var contacts = graphics.PendingContacts.ToBuilder();
        foreach (ConcurrentEffect effect in concurrentEffects)
        {
            if (effect.Complete)
            {
                effect.Visual = null;
                continue;
            }

            BattlePresentationProcess child = effect.Process;
            NativeBattleEffectTextureState textures = child.NativeEffectMemory!.Textures!;
            child.NativeVibrationProcess = NativeVibrationProcess;
            NativeBattleEffectPresentationStep step = child.AdvanceEffectPresentation(child.ReadEffectPresentationSource(), child.ReadEffectPresentationRandom(), RequireConcurrentEffectProjection(), [], textures, graphics.PrimitiveFrame);
            NativeVibrationProcess = child.NativeVibrationProcess;
            contacts.AddRange(step.Contacts);
            foreach (NativeBattleModuleSound sound in step.Sounds)
            {
                PublishNativeModuleSound(sound);
            }
            if (!step.Activations.IsEmpty)
            {
                throw new InvalidDataException("Concurrent magic cannot activate a battle participant.");
            }

            NativeBattlePreparedPrimitiveFrame frame = child.PrepareEffectOverlay(materialAware: true);
            effect.Visual = frame.LastCommands.Count == 0 ? null : new NativeBattleConcurrentEffectVisual(nativeActionPackets.ReadHeader(effect.Header).Effect, frame, child.NativeEffectMemory!.Textures!)
            {
                TextureWindows = child.NativeEffectMemory.PrimitiveProcess?.TextureWindowCache
            };
            effect.Complete = child.EffectPresentationExecutionComplete && child.NativeEffectMemory.ReadReturnedTask5044B0() == 0 &&
                child.NativeGraphics is { ModuleEffects.Head: null, Auxiliary.Head: null };
            if (effect.Complete)
            {
                nativeActionPackets = nativeActionPackets.CompleteHeader(effect.Header);
            }
        }
        return graphics with { PendingContacts = contacts.ToImmutable() };
    }

    private BattlePresentationProcess CreateConcurrentEffect(NativeBattleGraphicsState graphics, BattleActionHeaderReference reference)
    {
        NativeBattleActionHeaderSlot header = nativeActionPackets.ReadHeader(reference);
        NativeBattleActionGraphicsState context = NativeBattleActionGraphics.Normalize(nativeActionPackets, reference);
        NativeBattleEffectParameters parameters = CreateNativeOriginalEffectParameters(graphics, context);
        NativeBattleGraphicsResource source = NativeGraphicsPoseResource(graphics, header.Source);
        var bindings = nativeActionPackets.Roster.Owners.Where(owner => owner != header.Source).Select(owner =>
            new NativeBattleEffectModelBinding(owner, graphics.ActorModels.Get(owner), NativeGraphicsPoseResource(graphics, owner))).ToImmutableArray();
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new InvalidOperationException("Concurrent magic requires the entered battle resource owner.");
        NativeBattleEffectTextureState published = memory.Textures ?? throw new InvalidDataException("Concurrent magic requires the entered battle textures.");
        // The parent may already have queued an upload that points into its own mutable effect memory.
        NativeBattleEffectTextureState textures = NativeBattleStorageSnapshots.Fork(published with
        {
            Count = 0,
            Slots = NativeBattleEffectTextureState.FromColdProcess().Slots,
            Animation = null,
            TextureFileContext = null
        });
        NativeBattleEffectPresentationInputs inputs = new(resources, graphics.ActorModels.Get(header.Source), source,
            new NativeBattleEffectInvocation.Combat(nativeActionPackets, parameters), header.Effect, textures, ReadEffectPresentationRandom(), RequireConcurrentEffectProjection(), [])
        {
            NativeTargets = bindings,
            PartyActorCount = nativeActionPackets.Roster.Party.Count()
        };
        BattlePresentationProcess child = new(inputs, nativeEffectResourceResolver, NativeVibrationProcess);
        NativeVibrationProcess = child.NativeVibrationProcess;
        return child;
    }

    private NativeBattleCameraProjection RequireConcurrentEffectProjection()
    {
        return NativeCamera?.Projection ?? throw new InvalidDataException("Concurrent magic requires the host's current camera projection.");
    }

    private ImmutableArray<NativeBattleConcurrentEffectVisual> ReadConcurrentEffectVisuals()
    {
        return concurrentEffects.IsEmpty ? [] : concurrentEffects.Select(effect => effect.Visual).OfType<NativeBattleConcurrentEffectVisual>().ToImmutableArray();
    }

    private void RetireConcurrentEffects(HostedPresentationInvocation invocation)
    {
        if (concurrentEffects.Length != invocation.ConcurrentHeaders.Length || HasRunningConcurrentEffects)
        {
            throw new InvalidDataException("Concurrent spell presentation retired before its native effect children.");
        }
        concurrentEffects = [];
    }

    private ImmutableArray<ConcurrentEffectSnapshot> CaptureConcurrentEffects()
    {
        return concurrentEffects.IsEmpty ? [] : concurrentEffects.Select(effect => new ConcurrentEffectSnapshot(effect.Header, effect.Process.CaptureSnapshot(concurrentChild: true), effect.Visual, effect.Complete)).ToImmutableArray();
    }

    private void RestoreConcurrentEffects(ImmutableArray<ConcurrentEffectSnapshot> captured)
    {
        if (captured.IsDefaultOrEmpty)
        {
            return;
        }
        if (hostedPresentationInvocation is not { } invocation || !captured.Select(effect => effect.Header).SequenceEqual(invocation.ConcurrentHeaders))
        {
            throw new InvalidDataException("Concurrent spell continuation does not match its admitted primary invocation.");
        }

        BattleExternalEffectHostBindings childHost = new(ImmutableDictionary<BattleModelOwner, BattleExternalEffectActorReaders>.Empty, null);
        concurrentEffects = captured.Select(effect => new ConcurrentEffect(effect.Header, RestoreConcurrentEffect(effect.Process, childHost))
        {
            Visual = effect.Visual,
            Complete = effect.Complete
        }).ToImmutableArray();
    }

    private BattlePresentationProcess RestoreConcurrentEffect(BattlePresentationSnapshot owned, BattleExternalEffectHostBindings childHost)
    {
        // The parent continuation has already restored the complete storage graph, including its children.
        BattlePresentationSnapshot rebound = owned with { Native = NativeBattleRetainedSourceAliases.Rebind(owned.Native) };
        return new(resources, rebound, null, nativeEffectResourceResolver, childHost);
    }
}
