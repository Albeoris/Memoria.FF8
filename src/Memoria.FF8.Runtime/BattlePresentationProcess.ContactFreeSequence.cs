namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    internal sealed record HostedContactFreeRetirement(long Token, BattleActionHeaderReference HeaderReference, NativeBattleActionHeaderSlot Header, NativeBattleContactFreeRing? Ring)
    {
        internal HostedContactFreeSourceRemoval? SourceRemoval { get; init; }
        internal HostedContactFreeStandingRestore? StandingRestore { get; init; }
    }

    internal enum ContactFreeRemovalPhase
    {
        Selected,
        Faded,
        Released,
        Unloaded
    }

    internal sealed record HostedContactFreeSourceRemoval(BattleModelOwner Owner, NativeBattleContactFreeSequence Sequence, byte ModelId, int? TextureResourceIndex, ContactFreeRemovalPhase Phase)
    {
        internal bool MatchesModel(NativeBattleGraphicsModel model)
        {
            return model.ModelId4 == ModelId && model.TextureResourceIndex == TextureResourceIndex && model.ReadLinkedModel() is null &&
                model.Sequence == Sequence.Sequence && model.SequenceState is { Pending3: 0, Alternate43: 0 } state && Sequence.RetiredOffsets.Contains(state.Offset46);
        }
    }

    internal sealed record HostedContactFreeStandingRestore(BattleModelOwner Owner, NativeBattleContactFreeSequence Sequence, bool Observed = false);

    private HostedContactFreeRetirement? hostedContactFreeRetirement;
    private void ObserveHostedContactFreeSelection(NativeBattleGraphicsState graphics, NativeBattleActionGraphicsState context)
    {
        if (hostedPresentationInvocation is not { } invocation || invocation.Header != context.Header || context.Callback != 0x50BB00)
        {
            return;
        }
        NativeBattleActionHeaderSlot header = nativeActionPackets.ReadHeader(context.Header);
        NativeBattleGraphicsModel model = graphics.ActorModels.Get(context.ResolveActor(graphics));
        if (header.Sequence == 0 || header.Source != context.ResolveActor(graphics) || (model.Flags0 & 2) == 0 || model.ReadLinkedModel() is not null ||
            model.ModelId4 is null or 0x8F || model.Flags8 is not uint selectorFlags || (selectorFlags & 0x18) != 0 ||
            model.Sequence != header.Sequence || model.ResourceFlags44 != 1 || model.SequenceState is not { Offset46: 0, Pending3: 0, Alternate43: 0 })
        {
            return;
        }
        NativeBattleGraphicsResource resource = NativeActionResource(graphics, header.Source);
        NativeBattleContactFreeSequence? proof = NativeBattleContactFreeSequence.Read(resource, header.Sequence);
        HostedContactFreeSourceRemoval? removal = model is { Kind5: 0, ModelId4: byte modelId, Flags2: ushort flags } && (flags & 0x10) == 0 &&
            NativeBattleContactFreeSequence.ReadSourceRemoval(resource, header.Sequence) is { } sequence
            ? new(header.Source, sequence, modelId, model.TextureResourceIndex, ContactFreeRemovalPhase.Selected)
            : null;
        NativeBattleContactFreeSequence? restoreSequence = NativeBattleContactFreeSequence.ReadStandingRestore(resource, header.Sequence);
        HostedContactFreeStandingRestore? standing = restoreSequence is null ? null : new(header.Source, restoreSequence);
        hostedPresentationInvocation = invocation with { ContactFreeSequence = proof, ContactFreeSourceRemoval = removal, ContactFreeStandingRestore = standing };
    }

    private void ObserveHostedContactFreeStandingRestore(NativeBattleGraphicsState graphics, BattleModelOwner owner, NativeBattleGraphicsResource resource, byte sequence, int offset)
    {
        if (hostedPresentationInvocation is not { ContactFreeStandingRestore: { Observed: false } proof } invocation ||
            proof.Owner != owner || proof.Sequence.Sequence != sequence || !proof.Sequence.RetiredOffsets.Contains(offset) ||
            !proof.Sequence.Program.AsSpan().SequenceEqual(resource.SequenceSection.AsSpan()) ||
            graphics.ActionGraphics is not { Callback: 0x50BB00 } context || context.Header != invocation.Header ||
            context.ResolveActor(graphics) != owner || nativeActionPackets.ActiveHeader != invocation.Header)
        {
            return;
        }

        NativeBattleDescriptorPacket packet = graphics.Descriptors.Packets[invocation.DescriptorSlot];
        if (packet.Serial == invocation.DescriptorSerial && packet.Command == 104 && packet.Header == invocation.Header)
        {
            hostedPresentationInvocation = invocation with { ContactFreeStandingRestore = proof with { Observed = true } };
        }
    }

    private void ObserveHostedContactFreeRemoval(NativeBattleGraphicsState graphics, BattleModelOwner owner, NativeBattleGraphicsModel before, NativeBattleGraphicsRemoval removal)
    {
        if (hostedPresentationInvocation is not { ContactFreeSourceRemoval: { } proof } invocation || proof.Owner != owner ||
            !proof.MatchesModel(before) || !proof.Sequence.Program.AsSpan().SequenceEqual(NativeActionResource(graphics, owner).SequenceSection.AsSpan()))
        {
            return;
        }

        ContactFreeRemovalPhase phase = (proof.Phase, before.Kind5, before.Phase6, removal.Model, removal.ReleaseParticipant) switch
        {
            (ContactFreeRemovalPhase.Selected, 6, >= 15, { Kind5: 5, Phase6: 0 }, false) => ContactFreeRemovalPhase.Faded,
            (ContactFreeRemovalPhase.Faded, 5, 0, { Kind5: 5, Phase6: > 0 }, true) => ContactFreeRemovalPhase.Released,
            (ContactFreeRemovalPhase.Released, 5, > 0, { Kind5: 0, Flags0: 0 }, false) => ContactFreeRemovalPhase.Unloaded,
            _ => proof.Phase
        };
        if (phase != proof.Phase)
        {
            hostedPresentationInvocation = invocation with { ContactFreeSourceRemoval = proof with { Phase = phase } };
        }
    }

    private HostedContactFreeRetirement? ReadHostedContactFreeRetirement(NativeBattleGraphicsState graphics, HostedPresentationInvocation invocation)
    {
        return ReadHostedContactFreeRetirement(graphics, invocation.Token, invocation.Header, invocation.ContactFreeSequence, invocation.ContactFreeSourceRemoval, invocation.ContactFreeStandingRestore);
    }

    private HostedContactFreeRetirement? ReadHostedContactFreeRetirement(NativeBattleGraphicsState graphics, long token, BattleActionHeaderReference reference, NativeBattleContactFreeSequence? selected, HostedContactFreeSourceRemoval? removal = null, HostedContactFreeStandingRestore? standing = null)
    {
        if (graphics.ActionGraphics is not { Callback: 0x50BB00 } context || context.Header != reference)
        {
            return null;
        }
        NativeBattleActionHeaderSlot header = nativeActionPackets.ReadHeader(reference);
        if (header.Sequence == 0 || header.Source != context.ResolveActor(graphics))
        {
            return null;
        }
        if (MatchesHostedContactFreeRemoval(graphics, header.Source, removal))
        {
            return new(token, reference, header, null) { SourceRemoval = removal };
        }
        if (MatchesHostedContactFreeStandingRestore(graphics, header.Source, header.Sequence, standing))
        {
            return new(token, reference, header, null) { StandingRestore = standing };
        }
        // Older private continuations derive the nonprogress proof from their retained selector and execution cursor.
        NativeBattleContactFreeRing? proof = NativeBattleContactFreeRing.Read(graphics.ActorModels, header.Source, header.Sequence, owner => NativeActionResource(graphics, owner), selected);
        return proof is not null ? new(token, reference, header, proof) : null;
    }

    internal bool HasHostedContactFreeRetirement(long token, BattleActionHeaderReference reference, NativeBattleActionHeaderPreparation expected)
    {
        if (token <= 0 || token != lastHostedActionCompleted || token != lastHostedActionIssued || hostedPresentationInvocation is not null || NativeGraphics is not { } graphics)
        {
            return false;
        }
        HostedContactFreeRetirement? retirement = hostedContactFreeRetirement ?? ReadHostedContactFreeRetirement(graphics, token, reference, null);
        if (retirement is null || retirement.Token != token || retirement.HeaderReference != reference)
        {
            return false;
        }
        NativeBattleActionHeaderSlot header = nativeActionPackets.ReadHeader(reference);
        return header == retirement.Header && header.Source == expected.Source && header.Command == expected.Command &&
            header.Action == expected.Action && header.Effect == expected.Effect && header.Sequence == expected.Sequence && header.Data == expected.Data &&
            graphics.ActionGraphics is { Callback: 0x50BB00 } context && context.Header == reference && context.ResolveActor(graphics) == header.Source &&
            (MatchesHostedContactFreeRemoval(graphics, header.Source, retirement.SourceRemoval) ||
                MatchesHostedContactFreeStandingRestore(graphics, header.Source, header.Sequence, retirement.StandingRestore) ||
                retirement.Ring is { } ring && ring.Source == header.Source && ring.Matches(graphics.ActorModels, owner => NativeActionResource(graphics, owner)));
    }

    private bool MatchesHostedContactFreeStandingRestore(NativeBattleGraphicsState graphics, BattleModelOwner source, byte sequence, HostedContactFreeStandingRestore? standing)
    {
        return standing is { Observed: true } && standing.Owner == source && standing.Sequence.Sequence == sequence && (graphics.ActorModels.Get(source).Flags0 & 2) != 0 &&
            standing.Sequence.Program.AsSpan().SequenceEqual(NativeActionResource(graphics, source).SequenceSection.AsSpan());
    }

    private static bool MatchesHostedContactFreeRemoval(NativeBattleGraphicsState graphics, BattleModelOwner source, HostedContactFreeSourceRemoval? removal)
    {
        if (removal is not { Phase: ContactFreeRemovalPhase.Unloaded } || removal.Owner != source)
        {
            return false;
        }
        NativeBattleGraphicsModel model = graphics.ActorModels.Get(source);
        return model is { Kind5: 0, Flags0: 0 } && removal.MatchesModel(model);
    }
}
