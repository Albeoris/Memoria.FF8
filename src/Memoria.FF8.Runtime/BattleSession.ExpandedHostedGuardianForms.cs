using static Memoria.FF8.Runtime.BattlePresentationProcess;
namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private bool stagingExpandedHostedGuardianForms;
    private HostedGuardianFormVisualChange? stagedExpandedHostedGuardianForm;
    private bool HasExpandedHostedGuardianFormEntry => (expandedPresentationProcess is not null || stagingExpandedHostedGuardianForms) &&
        guardianForms?.Values.Any(form => form.Phase == BattleGuardianFormPhase.Entering) == true;

    private HostedGuardianFormVisualOwner GuardianFormVisualOwner(BattleCombatant actor, long invocation, int guardianForceId, string variantId)
    {
        return new(CreatePresentationModelOwner(actor) as BattlePartyActorModel ?? throw new InvalidDataException("GF form requires its current party owner."), actor.Id, invocation, guardianForceId, variantId);
    }

    private HostedGuardianFormVisualOwner GuardianFormVisualOwner(BattleGuardianFormState form)
    {
        return GuardianFormVisualOwner(GetActor(form.ActorId), form.InvocationId, form.GuardianForceId, GuardianFormResources(form).VariantId);
    }

    private HostedGuardianFormFrameFacts CaptureExpandedHostedGuardianFormFacts()
    {
        bool hasAction = ActiveAction is not null || resolvingNativeAction is not null || expandedHostedEvent is not null;
        if (guardianForms?.Values.SingleOrDefault(form => form.Phase != BattleGuardianFormPhase.Charging) is not { } form)
        {
            return new(null, null, hasAction, false);
        }
        HostedGuardianFormVisualOwner owner = GuardianFormVisualOwner(form);
        bool finishing = expandedHostedEvent is { LogicallyComplete: false, Command.GuardianFormInvocation: { Mode: GuardianFormInvocationMode.FinisherWithoutEntry } invocation } hosted &&
            hosted.Command.ActorId == form.ActorId && invocation.Id == form.InvocationId && invocation.GuardianForceId == form.GuardianForceId &&
            ReferenceEquals(hosted.ActivePresentation, ActiveAction);
        return new(owner, form.Phase, hasAction, finishing);
    }

    private void ValidateRestoredGuardianFormPresentation(NativeBattleGraphicsState graphics)
    {
        if (graphics.GuardianFormHumanFocalToRestore is not null && (!GuardianFormsEnabled || lastGuardianFormInvocation == 0))
        {
            throw new InvalidDataException("Saved GF camera restoration lacks its feature invocation owner.");
        }
        if (graphics.GuardianFormPresentation is not { } visual)
        {
            if (guardianForms?.Values.Any(form => form.Phase is BattleGuardianFormPhase.Entering or BattleGuardianFormPhase.Active or BattleGuardianFormPhase.Finishing) == true)
            {
                throw new InvalidDataException("Saved GF transformation lacks its presentation.");
            }
            return;
        }
        BattleGuardianFormState form = GetGuardianForm(visual.ActorId) ?? throw new InvalidDataException("Saved GF presentation lacks its logical form owner.");
        if (form.Phase == BattleGuardianFormPhase.Charging)
        {
            throw new InvalidDataException("A charging GF cannot own an active transformation.");
        }
        RequireHostedGuardianFormVisualOwner(graphics, GuardianFormVisualOwner(form));
    }

    private void BeginExpandedHostedGuardianFormEntry(BattlePresentationProcess process, BattleCombatant actor, BattleGuardianForceCast cast)
    {
        if (GetGuardianForm(actor.Id) is not { Phase: BattleGuardianFormPhase.Charging } form ||
            cast.Command.GuardianFormInvocation is not { Mode: GuardianFormInvocationMode.EntryOnly } invocation || invocation.Id != form.InvocationId ||
            invocation.GuardianForceId != form.GuardianForceId || !ReferenceEquals(guardianForceCasts.GetValueOrDefault(actor.Id), cast) || expandedHostedEvent is not null)
        {
            throw new InvalidDataException("Hosted form entry requires its exact completed charge and logical invocation.");
        }
        BattleSnapshot before = Capture();
        BattleSession candidate = CreateExpandedHostedFormCandidate(before);
        BattleGuardianFormResources[] variants = candidate.GuardianFormVariants(form.GuardianForceId);
        int index = variants.Length == 1 ? 0 : candidate.SelectGuardianFormVariant(variants.Length);
        string variantId = variants[index].VariantId;
        HostedGuardianFormVisualOwner owner = GuardianFormVisualOwner(actor, form.InvocationId, form.GuardianForceId, variantId);
        candidate.ReleaseGuardianForceCharge(candidate.GetActor(actor.Id));
        candidate.guardianForms![actor.Id] = form with { Phase = BattleGuardianFormPhase.Entering, VariantId = variantId };
        candidate.BeginNativeBattleActionPause();
        PreparedHostedGuardianFormChange visual = process.PrepareGuardianFormChange(new(owner, Entering: true, candidate.CaptureExpandedHostedGuardianFormFacts()));
        PublishExpandedHostedFormCandidate(process, before, candidate, visual);
    }

    private int SelectGuardianFormVariant(int count)
    {
        if (count is < 2 or > 256)
        {
            throw new InvalidDataException("A GF can select between two and 256 distinct variants.");
        }
        int exclusiveLimit = 256 - 256 % count;
        int roll;
        do
        {
            roll = NextRandomByte();
        }
        while (roll >= exclusiveLimit);
        return roll % count;
    }

    private void StageExpandedHostedGuardianFormReturn(BattleCombatant actor, BattleGuardianFormState form)
    {
        if (stagedExpandedHostedGuardianForm is not null)
        {
            throw new InvalidDataException("A hosted form cannot stage two visual returns.");
        }
        stagedExpandedHostedGuardianForm = new(GuardianFormVisualOwner(actor, form.InvocationId, form.GuardianForceId, GuardianFormResources(form).VariantId), Entering: false, CaptureExpandedHostedGuardianFormFacts());
    }

    private void ReturnExpandedHostedGuardianForm(BattlePresentationProcess process, BattleCombatant actor, bool terminal)
    {
        BattleSnapshot before = Capture();
        BattleSession candidate = CreateExpandedHostedFormCandidate(before);
        candidate.ReturnGuardianForm(candidate.GetActor(actor.Id), terminal);
        PreparedHostedGuardianFormChange? visual = PrepareStagedHostedGuardianForm(process, candidate);
        PublishExpandedHostedFormCandidate(process, before, candidate, visual);
    }

    private void ApplyExpandedHostedGuardianFormLanding(BattlePresentationProcess process, NativeBattleGuardianFormLanded receipt)
    {
        HostedGuardianFormVisualOwner owner = receipt.Form;
        NativeBattleGuardianFormPresentation visual = RequireHostedGuardianFormVisualOwner(process.Graphics, owner);
        if (visual.Phase != 3 || visual.Mode != GuardianFormInvocationMode.EntryOnly ||
            GetGuardianForm(owner.ActorId) is not { Phase: BattleGuardianFormPhase.Entering } form || form.InvocationId != owner.InvocationId ||
            form.GuardianForceId != owner.GuardianForceId || GuardianFormResources(form).VariantId != owner.VariantId || expandedHostedEvent is not null || ActiveAction is not null)
        {
            throw new InvalidDataException("Hosted form landing did not match its current entering invocation.");
        }
        BattleSnapshot before = Capture();
        BattleSession candidate = CreateExpandedHostedFormCandidate(before);
        if (!candidate.ActivateGuardianFormEntry(owner.ActorId, owner.InvocationId))
        {
            PublishExpandedHostedFormCandidate(process, before, candidate, PrepareStagedHostedGuardianForm(process, candidate));
            return;
        }
        BattleCombatant actor = candidate.GetActor(owner.ActorId);
        if (candidate.expandedPartyReadyStatusMirrors is { } mirrors)
        {
            candidate.expandedPartyReadyStatusMirrors = mirrors.SetItem(actor.Id, actor.NativePresentationStatus);
        }
        const uint callback = 0x47DE70;
        BattleNativeAction action = candidate.FindAction(BattleAbility.GuardianForce, owner.GuardianForceId).NativeAction!;
        BattleActionPresentation entry = new(owner.ActorId, owner.ActorId, BattleActionPhase.Recovery, SelectBattleTarget(actor), BattleAbility.GuardianForce, owner.GuardianForceId)
        {
            GuardianFormInvocation = new(owner.InvocationId, owner.GuardianForceId, GuardianFormInvocationMode.EntryOnly),
            NativeQueuedCommand = 254,
            NativeAction = action
        };
        candidate.ActiveAction = entry;
        candidate.nativeActionScratch = candidate.nativeActionScratch with { Command = action.Command, Action = action.ActionId, EventLane = 1 };
        NativeBattlePartyPresentedVital row = RequireExpandedPartyPresentedRow(candidate.expandedPartyPresentation!, owner.ActorId);
        candidate.expandedPartyPresentation = candidate.expandedPartyPresentation!.SetItem(owner.ActorId, row with
        {
            GuardianForceHitPoints = checked((ushort)actor.CurrentHp),
            GuardianForceMaximumHitPoints = checked((ushort)actor.MaximumHp),
            DisplayedGuardianForceHitPointsQ12 = actor.CurrentHp << 12
        });
        candidate.Log("GuardianFormActive", owner.ActorId, owner.ActorId, owner.GuardianForceId, "GF form entrance completed.");
        PreparedHostedDispatch dispatch = process.PrepareDispatch([], completion: new(callback, owner.Actor, owner.ActorId));
        ExpandedHostedEvent hosted = new(entry, entry, callback, dispatch.Completion!.Request.Token, CompletionOwner: owner.Actor);
        PreparedActionPublication publication = new(this, candidate, CreateExpandedHostedFormCandidate(before));
        process.ValidatePreparedDispatch(dispatch);
        publication.Publish();
        expandedPartyPresentation = candidate.expandedPartyPresentation;
        expandedHostedEvent = hosted;
        process.CommitDispatch(dispatch);
        publication.PublishCommittedObservations();
    }

    private BattleSession CreateExpandedHostedFormCandidate(BattleSnapshot before)
    {
        BattleSession candidate = Restore(before);
        candidate.stagingExpandedHostedGuardianForms = true;
        candidate.expandedPartyPresentation = expandedPartyPresentation;
        candidate.expandedPartyReadyStatusMirrors = expandedPartyReadyStatusMirrors;
        candidate.preparedResolutionObservations = DiagnosticResolution is null ? null : [];
        return candidate;
    }

    private static PreparedHostedGuardianFormChange? PrepareStagedHostedGuardianForm(BattlePresentationProcess? process, BattleSession candidate)
    {
        return candidate.stagedExpandedHostedGuardianForm is { } form
            ? (process ?? throw new InvalidOperationException("A staged GF form transition lost its hosted presentation process.")).PrepareGuardianFormChange(form)
            : null;
    }

    private void PublishExpandedHostedFormCandidate(BattlePresentationProcess process, BattleSnapshot before, BattleSession candidate, PreparedHostedGuardianFormChange? visual)
    {
        PreparedActionPublication publication = new(this, candidate, CreateExpandedHostedFormCandidate(before));
        if (visual is not null)
        {
            process.ValidatePreparedGuardianFormChange(visual);
        }
        publication.Publish();
        expandedPartyPresentation = candidate.expandedPartyPresentation;
        if (visual is not null)
        {
            process.CommitGuardianFormChange(visual);
        }
        publication.PublishCommittedObservations();
        PublishHostedGuardianFormAudio(visual);
    }

    private void PublishHostedGuardianFormAudio(PreparedHostedGuardianFormChange? visual)
    {
        if (visual is not null)
        {
            foreach (string message in visual.StopSounds)
            {
                events.Add(new(Frame, "NativeSoundStopAll", null, null, 0, message) { NativeStopAllSounds = true });
            }
        }
    }
}
