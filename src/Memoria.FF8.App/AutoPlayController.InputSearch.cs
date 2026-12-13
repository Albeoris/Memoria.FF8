using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum AutoPlayInputTrialOutcome
{
    Pending,
    ReturnedToObservedContext,
    ReachedNewBoundary,
    NativeLoss,
    ControlReturn,
    ControlReturnWithoutInput
}

internal sealed class AutoPlayInputSearchTrial
{
    public int Selection { get; set; }
    public int? Mask { get; set; }
    public bool Sampled { get; set; }
    public ScriptedInputQuery? SampledQuery { get; set; }
    public AutoPlayNeutralInputReceipt? NeutralReceipt { get; set; }
    public AutoPlayInputTrialOutcome Outcome { get; set; }
    public string? ChildId { get; set; }
    public NativeGameOverReceipt? Loss { get; set; }
    public string? Diagnostic { get; set; }
}

internal sealed record AutoPlayNeutralInputReceipt(ScriptedInputQuery Query, NativeFieldButtonInput Buttons);

internal sealed class AutoPlayInputSearchFrame
{
    public string Id { get; set; } = string.Empty;
    public string? ParentId { get; set; }
    public int? ParentTrial { get; set; }
    public string Checkpoint { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public int FieldId { get; set; }
    public string ProgramHash { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public ScriptedInputMetadata? Input { get; set; }
    public DialogueState? Dialogue { get; set; }
    public bool Prepared { get; set; }
    public bool AllowControlled { get; set; }
    public bool IncludeNeutralInput { get; set; }
    public List<int> Options { get; set; } = [];
    public int? PreferredSelection { get; set; }
    public int? PreviousInputSelection { get; set; }
    public List<AutoPlayChoiceSelection>? BeforeSelections { get; set; }
    public AutoPlayInputSearchContext Context { get; set; } = new();
    public List<AutoPlayInputSearchTrial> Trials { get; set; } = [];
    public int? ActiveTrial { get; set; }
    public bool Exhausted { get; set; }
}

internal sealed class AutoPlayInputSearch
{
    public int Version { get; set; } = 1;
    public const int MaximumTrials = 10000;
    public List<AutoPlayInputSearchFrame> Frames { get; set; } = [];
    public string? ActiveFrameId { get; set; }
    public int TrialCount { get; set; }
    public HashSet<string> SampledPhysicalEdges { get; set; } = new(StringComparer.Ordinal);
    public int DistinctSampledPhysicalEdges { get; set; }
    public bool Closed { get; set; }
    public bool SnapshotsRetired { get; set; }
}

internal sealed partial class AutoPlayController
{
    private async ValueTask DriveInputSearchBoundary(ScriptedInputMetadata? input, bool allowControlled, DialogueState? dialogue = null, string? dialogueKey = null, GameState? preparedCheckpoint = null, int? preferredSelection = null)
    {
        if (input is not null && (!input.ObservedQueriesProven || !HasNeutralScriptedInput(session.State.FieldButtonInput, session.State.FieldId, getWorld().Events.Frame)))
        {
            throw new NotSupportedException("Local input search requires an authentic neutral prepared query checkpoint.");
        }
        if (run.InputSearch is null || run.InputSearch.Closed)
        {
            if (run.InputSearch is not null)
            {
                run.InputSearchHistory.Add(run.InputSearch);
            }
            run.InputSearch = new();
        }
        AutoPlayInputSearch search = run.InputSearch;
        if (search.Frames.Count >= AutoPlayInputSearch.MaximumTrials)
        {
            throw new NotSupportedException("Local input search exhausted its bounded authentic checkpoint budget.");
        }
        AutoPlayInputSearchFrame? parent = search.Frames.SingleOrDefault(frame => frame.Id == search.ActiveFrameId);
        string key = input is null ? dialogueKey! : $"input:{session.State.FieldId}:{input.Fingerprint}";
        string checkpoint = NewCaptureName($"input-search-{run.Steps:D10}-{search.Frames.Count:D5}.json");
        GameState native = preparedCheckpoint ?? CaptureState();
        if (native.FieldId != session.State.FieldId || native.EventState?.GetProperty("Frame").GetInt64() != getWorld().Events.Frame || preparedCheckpoint is not null && !HasNeutralScriptedInput(native.FieldButtonInput, native.FieldId, getWorld().Events.Frame))
        {
            throw new InvalidDataException("The prepared input checkpoint no longer matches its exact native callback boundary.");
        }
        string program = native.EventState?.GetProperty("ProgramHash").GetString() ?? throw new InvalidDataException("An input search checkpoint requires the actual native program hash.");
        string checkpointPath = Path.Combine(runDirectory!, checkpoint);
        string checkpointSha256;
        if (UseBackgroundCapture)
        {
            TaskCompletionSource<string> identity = new(TaskCreationOptions.RunContinuationsAsynchronously);
            QueueOwnedCheckpoint(checkpointPath, native, ReadOwnedCaptureConfiguration()!.Value, identity);
            using (idleDeadline.Suspend())
            {
                checkpointSha256 = await identity.Task;
            }
        }
        else
        {
            SaveGame(checkpointPath, native);
            checkpointSha256 = CheckpointHash(checkpointPath);
        }
        AutoPlayInputSearchFrame frame = new()
        {
            Id = Path.GetFileNameWithoutExtension(checkpoint),
            ParentId = parent?.Id,
            ParentTrial = parent?.ActiveTrial,
            Checkpoint = checkpoint,
            Sha256 = checkpointSha256,
            FieldId = native.FieldId,
            ProgramHash = program,
            Key = key,
            Input = input,
            Dialogue = SnapshotInputSearchDialogue(dialogue),
            Prepared = input is not null,
            AllowControlled = allowControlled,
            IncludeNeutralInput = input is not null,
            Options = input is null ? Enumerable.Range(dialogue!.FirstChoice!.Value, dialogue.LastChoice!.Value - dialogue.FirstChoice.Value + 1).ToList() : Enumerable.Range(0, input.Masks.Count + 1).ToList(),
            PreferredSelection = preferredSelection,
            PreviousInputSelection = input is null ? null : PreviousInputSelection(search, parent, key),
            BeforeSelections = run.ActiveSelections?.ToList(),
            Context = CaptureInputSearchContext()
        };
        if (preferredSelection is int preferred && (parent is not null || !frame.Options.Contains(preferred) || input is not null && preferred >= input.Masks.Count))
        {
            throw new InvalidDataException("A planned local replay requires a root occurrence and an actual visible alternative.");
        }
        search.Frames.Add(frame);
        run.InputSearchChoiceKeys.Add(key);
        if (input is not null)
        {
            run.ScriptedChoiceInputs.TryAdd(key, input);
        }
        RegisterInputSearchChoiceCheckpoint(run, planner, frame);
        if (parent is not null && parent.ActiveTrial is int active)
        {
            AutoPlayInputSearchTrial trial = parent.Trials[active];
            trial.ChildId = frame.Id;
            // Polling can recur while an accepted request is still running; it does not authorize rollback.
            trial.Outcome = parent.Key == frame.Key ? AutoPlayInputTrialOutcome.ReturnedToObservedContext : AutoPlayInputTrialOutcome.ReachedNewBoundary;
        }
        search.ActiveFrameId = frame.Id;
        ExecuteInputSearchTrial(frame);
    }

    internal static void RegisterInputSearchChoiceCheckpoint(AutoPlayRunState state, AutoPlayPlanner planner, AutoPlayInputSearchFrame frame)
    {
        planner.ObserveChoice(frame.Key, frame.Input?.Masks.Count ?? frame.Options.Count, frame.Options[0]);
        AutoPlayChoiceCoverage choice = state.Coverage.Choices.Single(item => item.Key == frame.Key);
        if (choice.BeforeCheckpoint is null)
        {
            if (state.ForwardOnlyDialogue && frame.Input is not null)
            {
                // An actual new input occurrence still owns its own recovery checkpoint.
                choice.Finished = false;
            }
            planner.RegisterChoiceCheckpoint(frame.Key, frame.Checkpoint);
            choice.InputCheckpointPrepared = frame.Prepared;
            choice.BeforeSelections = frame.BeforeSelections?.ToList();
            choice.BeforeContext = CaptureInputSearchContext(state);
        }
    }

    private async ValueTask BeginPlannedInputSearchReplay(AutoPlayChoiceCoverage choice, int selection, GameState checkpoint, ScriptedInputMetadata? input = null, bool allowControlled = false)
    {
        if (run.InputSearch is { Closed: false })
        {
            throw new InvalidOperationException("Global choice replay requires the preceding local episode's actual control return.");
        }
        if (choice.CompletedOptions.Contains(selection) || choice.PolicyDeferredOptions.Contains(selection) || selection < choice.FirstOption || (long)selection >= (long)choice.FirstOption + choice.OptionCount)
        {
            throw new InvalidOperationException("A planned global replay must select an uncompleted, nondeferred alternative within its original domain.");
        }
        GameWorld world = getWorld();
        world.EnsureField();
        if (input is not null)
        {
            if (!choice.InputCheckpointPrepared)
            {
                throw new NotSupportedException("An observed global input replay requires its authenticated prepared first-occurrence checkpoint.");
            }
            ScriptedInputMetadata? current = world.Events.DiscoverObservedScriptedInput(input.Queries, allowControlled && run.ActiveObjectId >= 0 ? run.ActiveObjectId : null);
            if (current is null || current.Fingerprint != input.Fingerprint || !current.Masks.SequenceEqual(input.Masks) || !current.Queries.SequenceEqual(input.Queries))
            {
                throw new NotSupportedException("A planned global input alternative no longer matches its original observed physical domain.");
            }
            ResetIdleDeadline();
            await DriveInputSearchBoundary(current, allowControlled, preparedCheckpoint: checkpoint, preferredSelection: selection);
            return;
        }
        DialogueState dialogue = world.CurrentDialogue ?? throw new NotSupportedException("A planned dialogue replay requires its actual saved native choice.");
        string key = $"{VisitKey()}:{dialogue.ObjectId}:{dialogue.ScriptId}:{dialogue.Operation}:{dialogue.MessageId}:{dialogue.FirstChoice}:{dialogue.LastChoice}";
        if (!dialogue.CanConfirm || dialogue.FirstChoice is null || dialogue.LastChoice is null || key != choice.Key)
        {
            throw new NotSupportedException("A planned dialogue replay no longer matches its original native owner and visible range.");
        }
        ResetIdleDeadline();
        await DriveInputSearchBoundary(null, false, dialogue, key, preferredSelection: selection);
    }

    internal static DialogueState? SnapshotInputSearchDialogue(DialogueState? dialogue)
    {
        return dialogue is null ? null : dialogue with { NativeWindow = dialogue.NativeWindow is null ? null : dialogue.NativeWindow with { } };
    }

    internal static int? PreviousInputSelection(AutoPlayInputSearch search, AutoPlayInputSearchFrame? parent, string key)
    {
        for (AutoPlayInputSearchFrame? frame = parent; frame is not null; frame = frame.ParentId is string id ? search.Frames.Single(item => item.Id == id) : null)
        {
            if (frame.Key == key && frame.Input is not null && frame.ActiveTrial is int active)
            {
                AutoPlayInputSearchTrial trial = frame.Trials[active];
                if (trial.Sampled || HasNeutralInputSearchReceipt(frame, trial))
                {
                    return trial.Selection;
                }
            }
        }
        return null;
    }

    internal static int? NextInputSearchSelection(AutoPlayInputSearchFrame frame, bool includeNeutral = true)
    {
        // NG-143. Waiting at the confirmed game-over prompt can only postpone the same loss.
        const string gameOverProgram = "6769F7A3978B627EF772CD7825C161AAD0846F21EF16727234633D282F1EA6F5";
        if (includeNeutral && frame is { FieldId: 75, ProgramHash: gameOverProgram, IncludeNeutralInput: true } &&
            frame.Trials.Any(trial => trial is
            {
                Outcome: AutoPlayInputTrialOutcome.NativeLoss,
                Sampled: true,
                SampledQuery: { ObjectId: 0, ScriptId: 1, Operation: 125, Opcode: "KEYON", Mask: 64 },
                Loss: { FieldId: 75, ProgramHash: gameOverProgram, ObjectId: 0, ScriptId: 1, Operation: 137, RequestKind: 4 } loss
            } && NativeFieldRuntimeProfile.IsSupportedImage(loss.ExecutableHash)))
        {
            includeNeutral = false;
        }
        int positiveCount = frame.Input?.Masks.Count ?? frame.Options.Count;
        int start = 0;
        if (frame.PreferredSelection is int preferred)
        {
            if (!frame.Options.Contains(preferred) || frame.Input is not null && preferred >= frame.Input.Masks.Count)
            {
                throw new InvalidDataException("The planned local input alternative is outside its original domain.");
            }
            start = frame.Options.IndexOf(preferred);
        }
        else if (frame.PreviousInputSelection is int previousInput)
        {
            if (frame.Input is null || !frame.Options.Contains(previousInput))
            {
                throw new InvalidDataException("The preceding input occurrence is outside its original domain.");
            }
            int next = (frame.Options.IndexOf(previousInput) + 1) % frame.Options.Count;
            if (next == positiveCount && includeNeutral && !frame.Trials.Any(trial => trial.Selection == frame.Options[next]))
            {
                return frame.Options[next];
            }
            start = next < positiveCount ? next : 0;
        }
        else if (frame.BeforeSelections?.LastOrDefault(selection => selection.Key == frame.Key) is { } previous)
        {
            int previousIndex = frame.Options.IndexOf(previous.Selection);
            if (previousIndex >= 0 && previousIndex < positiveCount)
            {
                start = (previousIndex + 1) % positiveCount;
            }
        }
        for (int offset = 0; offset < frame.Options.Count; offset++)
        {
            int selection = frame.Options[offset < positiveCount ? (start + offset) % positiveCount : offset];
            if (!includeNeutral && frame.IncludeNeutralInput && frame.Input is { } input && selection == input.Masks.Count)
            {
                continue;
            }
            if (!frame.Trials.Any(trial => trial.Selection == selection))
            {
                return selection;
            }
        }
        return null;
    }

    private void ExecuteInputSearchTrial(AutoPlayInputSearchFrame frame, bool includeNeutral = true)
    {
        AutoPlayInputSearch search = run.InputSearch!;
        if (search.TrialCount >= AutoPlayInputSearch.MaximumTrials)
        {
            throw new NotSupportedException("Local input search exhausted 10000 actual trials without a native control return.");
        }
        int selection = NextInputSearchSelection(frame, includeNeutral) ?? throw new NotSupportedException("The local input checkpoint has no untried physical alternative.");
        bool neutral = frame.IncludeNeutralInput && frame.Input is { } neutralInput && selection == neutralInput.Masks.Count;
        AutoPlayInputSearchTrial trial = new() { Selection = selection, Mask = neutral ? 0 : frame.Input?.Masks[selection] };
        frame.ActiveTrial = frame.Trials.Count;
        frame.Trials.Add(trial);
        search.ActiveFrameId = frame.Id;
        search.TrialCount++;
        if (!neutral)
        {
            run.ActiveSelections?.Add(new(frame.Key, selection));
        }
        if (frame.Input is { } input)
        {
            run.ScriptedInputs[input.Fingerprint] = run.ScriptedInputs.GetValueOrDefault(input.Fingerprint) + 1;
            if (neutral)
            {
                trial.NeutralReceipt = ObserveNeutralInputSearchCallback(frame);
                return;
            }
            trial.Sampled = PulseScriptedInput(input.Masks[selection], input, frame.AllowControlled, prepared: true, query => trial.SampledQuery = query);
            if (RecordInputSearchKnowledge(search, frame, trial))
            {
                run.LastProgressStep = run.Steps;
                ResetIdleDeadline();
            }
        }
        else
        {
            run.DialogueSelections[frame.Key] = selection;
            ApplyDialogueSelection(selection);
            trial.Sampled = true;
        }
    }

    private AutoPlayNeutralInputReceipt ObserveNeutralInputSearchCallback(AutoPlayInputSearchFrame frame)
    {
        GameWorld world = getWorld();
        int field = session.State.FieldId;
        long before = world.Events.Frame;
        if (!HasScriptedInputOwner(world, field, frame.AllowControlled) || !HasNeutralScriptedInput(session.State.FieldButtonInput, field, before))
        {
            throw new NotSupportedException("A neutral input alternative requires its authentic prepared field callback.");
        }
        AutoPlayNeutralInputReceipt? receipt = null;
        void Observe(ScriptCommand command)
        {
            if (command.FieldId != field || command.Arguments.Count != 1 || command.Name is not ("KEYSCAN" or "KEYSCAN2" or "KEYON" or "KEYON2"))
            {
                return;
            }
            ScriptedInputQuery query = new(command.ObjectId, command.ScriptId, command.Operation, command.Name, unchecked((ushort)command.Arguments[0]));
            if (frame.Input!.Queries.Contains(query) && session.State.FieldButtonInput is { } buttons && HasNeutralScriptedInput(buttons, field, world.Events.Frame))
            {
                receipt ??= new(query, buttons);
            }
        }
        Apply(new(PlayerActionKind.FieldButtons, 0));
        world.Events.CommandExecuted += Observe;
        try
        {
            AdvanceInputFrame(world);
        }
        finally
        {
            world.Events.CommandExecuted -= Observe;
        }
        if (receipt is null || world.Events.Frame != before + 1 || receipt.Buttons.SampledFrame != before + 1)
        {
            throw new NotSupportedException("A neutral input alternative did not observe its zero-input native query in exactly one callback.");
        }
        return receipt;
    }

    internal static bool HasNeutralInputSearchReceipt(AutoPlayInputSearchFrame frame, AutoPlayInputSearchTrial trial)
    {
        return frame.IncludeNeutralInput && frame.Input is { } input && trial.Selection == input.Masks.Count && trial.Mask == 0 && !trial.Sampled && trial.SampledQuery is null && trial.NeutralReceipt is { } receipt && input.Queries.Contains(receipt.Query) && receipt.Buttons.Version == 3 && receipt.Buttons.SampledFrame > 0 && HasNeutralScriptedInput(receipt.Buttons, frame.FieldId, receipt.Buttons.SampledFrame);
    }

    internal static bool RecordInputSearchKnowledge(AutoPlayInputSearch search, AutoPlayInputSearchFrame frame, AutoPlayInputSearchTrial trial)
    {
        if (!trial.Sampled || trial.Mask is not int mask || mask <= 0 || frame.Input is null || trial.SampledQuery is null || !frame.Input.Queries.Contains(trial.SampledQuery))
        {
            return false;
        }
        string edge = JsonSerializer.Serialize(new { frame.Key, Mask = mask });
        if (!search.SampledPhysicalEdges.Add(edge))
        {
            return false;
        }
        search.DistinctSampledPhysicalEdges++;
        return true;
    }

    internal static void RestoreInputSearchKnowledge(AutoPlayInputSearch search, bool ledgerPresent)
    {
        if (ledgerPresent)
        {
            return;
        }
        search.SampledPhysicalEdges.Clear();
        search.DistinctSampledPhysicalEdges = 0;
        foreach (AutoPlayInputSearchFrame frame in search.Frames)
        {
            foreach (AutoPlayInputSearchTrial trial in frame.Trials)
            {
                RecordInputSearchKnowledge(search, frame, trial);
            }
        }
    }

    private async ValueTask<bool> RecoverNativeInputSearchLoss()
    {
        NativeGameOverReceipt? receipt = session.State.NativeGameOver;
        if (receipt is null)
        {
            return false;
        }
        receipt.Validate();
        if (!NativeFieldRuntimeProfile.IsSupportedImage(receipt.ExecutableHash))
        {
            throw new NotSupportedException("Local input loss recovery requires an authenticated original native loss receipt.");
        }
        AutoPlayInputSearch? search = run.InputSearch;
        AutoPlayInputSearchFrame? frame = search?.Frames.SingleOrDefault(candidate => candidate.Id == search.ActiveFrameId);
        if (frame?.ActiveTrial is not int trialIndex || search is null || search.Closed)
        {
            throw new NotSupportedException("A confirmed native loss has no authenticated local input checkpoint with an untried alternative.");
        }
        AutoPlayInputSearchTrial failed = frame.Trials[trialIndex];
        failed.Outcome = AutoPlayInputTrialOutcome.NativeLoss;
        failed.Loss = receipt;
        AutoPlayInputSearchFrame? next = SelectInputSearchRecoveryFrame(search, frame);
        if (next is not null)
        {
            await RestoreInputSearchFrame(next);
            ExecuteInputSearchTrial(next, includeNeutral: NextInputSearchSelection(next, includeNeutral: false) is null);
            return true;
        }
        throw new NotSupportedException("The bounded local input search exhausted its retained authentic alternatives after a native loss.");
    }

    internal static AutoPlayInputSearchFrame? SelectInputSearchRecoveryFrame(AutoPlayInputSearch search, AutoPlayInputSearchFrame failed)
    {
        Dictionary<string, AutoPlayInputSearchFrame> frames = search.Frames.ToDictionary(frame => frame.Id, StringComparer.Ordinal);
        List<AutoPlayInputSearchFrame> ancestors = [];
        for (AutoPlayInputSearchFrame? frame = failed; frame is not null; frame = frame.ParentId is string parent ? frames[parent] : null)
        {
            ancestors.Add(frame);
        }
        foreach (AutoPlayInputSearchFrame frame in search.Frames)
        {
            frame.Exhausted = NextInputSearchSelection(frame) is null;
        }
        // Keep every deferred neutral occurrence, but try actual positive alternatives before waiting again at a loss prompt.
        return ancestors.FirstOrDefault(frame => NextInputSearchSelection(frame, includeNeutral: false) is not null)
            ?? search.Frames.FirstOrDefault(frame => NextInputSearchSelection(frame, includeNeutral: false) is not null)
            ?? ancestors.FirstOrDefault(frame => !frame.Exhausted)
            ?? search.Frames.FirstOrDefault(frame => !frame.Exhausted);
    }

    private AutoPlayInputSearchContext CaptureInputSearchContext() => CaptureInputSearchContext(run);

    private static AutoPlayInputSearchContext CaptureInputSearchContext(AutoPlayRunState run)
    {
        return new()
        {
            Visit = run.ActiveVisit,
            Navigation = run.ActiveNavigationKey,
            NavigationSource = run.ActiveNavigationSource,
            Event = run.ActiveEvent,
            Field = run.ActiveField,
            Story = run.ActiveStory,
            ObjectId = run.ActiveObjectId,
            Conditions = run.ActiveConditionSignature,
            BeforeCheckpoint = run.ActiveBeforeCheckpoint,
            Target = run.ActiveTargetId,
            AbsenceGuard = run.ActiveAbsenceGuardKey,
            Availability = run.ActiveAvailabilityFingerprint,
            ObservedControlLoss = run.ObservedControlLoss,
            SceneChoices = run.SceneChoices.ToList()
        };
    }

    private async ValueTask RestoreInputSearchFrame(AutoPlayInputSearchFrame frame)
    {
        GameState checkpoint;
        using (idleDeadline.Suspend())
        {
            string directory = runDirectory!;
            checkpoint = await ReadCaptureInBackground(() => ValidateInputSearchCheckpoint(frame, directory));
        }
        await restore(checkpoint, null);
        GameWorld world = getWorld();
        world.EnsureField();
        if (frame.Input is { } observed)
        {
            ScriptedInputMetadata? current = world.Events.DiscoverObservedScriptedInput(observed.Queries, frame.AllowControlled && frame.Context.ObjectId >= 0 ? frame.Context.ObjectId : null);
            if (current is null || current.Fingerprint != observed.Fingerprint || !current.Masks.SequenceEqual(observed.Masks) || !current.Queries.SequenceEqual(observed.Queries))
            {
                throw new InvalidDataException("The restored original input query domain differs from its authenticated prepared frame.");
            }
        }
        else if (!Equals(world.CurrentDialogue, frame.Dialogue))
        {
            throw new InvalidDataException("The restored native dialogue differs from its saved original choice owner.");
        }
        RestoreInputSearchContext(frame.Context, frame.BeforeSelections);
        run.InputSearch!.ActiveFrameId = frame.Id;
        for (AutoPlayInputSearchFrame? child = frame; child.ParentId is string parentId;)
        {
            AutoPlayInputSearchFrame parent = run.InputSearch.Frames.Single(candidate => candidate.Id == parentId);
            parent.ActiveTrial = child.ParentTrial;
            child = parent;
        }
    }

    private void RestoreInputSearchContext(AutoPlayInputSearchContext context, IReadOnlyList<AutoPlayChoiceSelection>? selections)
    {
        run.ActiveVisit = context.Visit;
        run.ActiveNavigationKey = context.Navigation;
        run.ActiveNavigationSource = context.NavigationSource;
        run.ActiveEvent = context.Event;
        run.ActiveField = context.Field;
        run.ActiveStory = context.Story;
        run.ActiveObjectId = context.ObjectId;
        run.ActiveConditionSignature = context.Conditions;
        run.ActiveBeforeCheckpoint = context.BeforeCheckpoint;
        run.ActiveTargetId = context.Target;
        run.ActiveAbsenceGuardKey = context.AbsenceGuard;
        run.ActiveAvailabilityFingerprint = context.Availability;
        run.ObservedControlLoss = context.ObservedControlLoss;
        run.SceneChoices = context.SceneChoices.ToList();
        run.ActiveSelections = selections?.ToList();
        run.ActiveObservedInput = null;
        run.ObserveContactInput = false;
        run.ActiveTravelRoute = null;
        run.SettleFrames = 0;
        run.SceneFrames = 0;
    }

    private static bool IsUnconsumedPhysicalTrial(AutoPlayInputSearchFrame frame, AutoPlayInputSearchTrial trial)
    {
        if (frame is not { Prepared: true, Input: { ObservedQueriesProven: true } input } ||
            trial is not { Sampled: false, SampledQuery: null, NeutralReceipt: null, Loss: null, ChildId: null })
        {
            return false;
        }
        return trial.Selection >= 0 && trial.Selection < input.Masks.Count && trial.Mask == input.Masks[trial.Selection] ||
            frame.IncludeNeutralInput && trial.Selection == input.Masks.Count && trial.Mask == 0;
    }

    internal static AutoPlayInputSearchTrial? DiscardUnsampledInputSelectionAtControlReturn(AutoPlayRunState state)
    {
        if (state.InputSearch is not { Closed: false } search ||
            search.Frames.SingleOrDefault(candidate => candidate.Id == search.ActiveFrameId) is not { ActiveTrial: int active } frame ||
            frame.Trials[active] is not { Outcome: AutoPlayInputTrialOutcome.Pending } trial || !IsUnconsumedPhysicalTrial(frame, trial))
        {
            return null;
        }

        IReadOnlyList<AutoPlayChoiceSelection>? prefix = frame.BeforeSelections;
        List<AutoPlayChoiceSelection>? selections = state.ActiveSelections;
        if (prefix is null && selections is null)
        {
            return trial;
        }
        if (prefix is null || selections is null || !prefix.SequenceEqual(selections.Take(prefix.Count)))
        {
            throw new InvalidDataException("An unsampled local input trial does not match its original executed selection prefix.");
        }
        if (selections.Count == prefix.Count)
        {
            return trial;
        }
        if (trial.Mask is not > 0 || selections.Count != prefix.Count + 1 ||
            selections[^1] != new AutoPlayChoiceSelection(frame.Key, trial.Selection))
        {
            throw new InvalidDataException("An unsampled local input trial does not match the trailing pending selection.");
        }
        selections.RemoveAt(prefix.Count);
        return trial;
    }

    internal static void CompleteInputSearchAtControlReturn(AutoPlayRunState state)
    {
        if (state.InputSearch is not { Closed: false } search)
        {
            return;
        }
        AutoPlayInputSearchTrial? unconsumed = DiscardUnsampledInputSelectionAtControlReturn(state);
        AutoPlayInputSearchFrame? frame = search.Frames.SingleOrDefault(candidate => candidate.Id == search.ActiveFrameId);
        List<(AutoPlayInputSearchFrame Frame, AutoPlayInputSearchTrial Trial)> path = [];
        while (frame is not null && frame.ActiveTrial is int active)
        {
            AutoPlayInputSearchTrial trial = frame.Trials[active];
            if (!ReferenceEquals(trial, unconsumed))
            {
                if ((!trial.Sampled && !HasNeutralInputSearchReceipt(frame, trial)) || trial.Outcome == AutoPlayInputTrialOutcome.NativeLoss)
                {
                    throw new InvalidDataException("A failed or unsampled local input trial cannot receive control-return coverage.");
                }
                path.Add((frame, trial));
            }
            frame = search.Frames.SingleOrDefault(parent => parent.Id == frame.ParentId);
        }
        HashSet<string> credited = new(StringComparer.Ordinal);
        for (int index = path.Count - 1; index >= 0; index--)
        {
            (AutoPlayInputSearchFrame observed, AutoPlayInputSearchTrial trial) = path[index];
            trial.Outcome = AutoPlayInputTrialOutcome.ControlReturn;
            if (HasNeutralInputSearchReceipt(observed, trial))
            {
                continue;
            }
            if (credited.Add(observed.Key))
            {
                AutoPlayChoiceCoverage choice = state.Coverage.Choices.Single(candidate => candidate.Key == observed.Key);
                choice.ActiveOption ??= trial.Selection;
                if (!state.SceneChoices.Contains(observed.Key))
                {
                    state.SceneChoices.Add(observed.Key);
                }
            }
        }
        if (unconsumed is not null)
        {
            unconsumed.Outcome = AutoPlayInputTrialOutcome.ControlReturnWithoutInput;
        }
        search.Closed = true;
    }

    internal static void RetireExhaustedForwardInputChoices(AutoPlayRunState state, IEnumerable<AutoPlayInputSearch> searches)
    {
        if (!state.ForwardOnlyDialogue || state.InputSearch is { Closed: false } || state.InputSearchHistory.Any(search => !search.Closed))
        {
            return;
        }

        var frames = searches.Where(search => search.Closed).SelectMany(search => search.Frames).Where(frame => frame.Prepared && frame.Input is { ObservedQueriesProven: true }).ToLookup(frame => frame.Key, StringComparer.Ordinal);
        foreach (AutoPlayChoiceCoverage choice in state.Coverage.Choices)
        {
            if (choice.Finished || choice.ActiveOption is not null || choice.BeforeCheckpoint is null || choice.ContinuationCheckpoint is null ||
                choice.BeforeContext is not { } context || !choice.InputCheckpointPrepared || choice.SupersededInputDomain is not null ||
                choice.ReplayDeferredReason is not null || choice.PolicyExhausted || choice.PolicyScope is not null ||
                choice.PolicyDeferredOptions.Count != 0 || choice.PolicyCheckpoints.Count != 0 || state.SceneChoices.Contains(choice.Key) ||
                !state.InputSearchChoiceKeys.Contains(choice.Key) || !state.ScriptedChoiceInputs.TryGetValue(choice.Key, out ScriptedInputMetadata? input) ||
                !input.ObservedQueriesProven || input.Queries.Count == 0 || choice.FirstOption != 0 || choice.OptionCount != input.Masks.Count ||
                choice.OptionCount <= 0 || !choice.CompletedOptions.ToHashSet().SetEquals(Enumerable.Range(0, choice.OptionCount)))
            {
                continue;
            }

            var credited = frames[choice.Key]
                .Where(frame => MatchesObservedInputChoiceFrame(frame, choice, input, context))
                .SelectMany(frame => frame.Trials)
                .Where(trial => trial.Sampled && trial.Outcome == AutoPlayInputTrialOutcome.ControlReturn && trial.Selection >= 0 &&
                    trial.Selection < input.Masks.Count && trial.Mask == input.Masks[trial.Selection] &&
                    trial.SampledQuery is { } query && input.Queries.Contains(query))
                .Select(trial => trial.Selection).ToHashSet();
            if (credited.Count == choice.OptionCount)
            {
                choice.Finished = true;
                choice.BeforeCheckpoint = null;
                choice.ContinuationCheckpoint = null;
                choice.BeforeContext = null;
            }
        }
    }

    private static bool MatchesObservedInputChoiceFrame(AutoPlayInputSearchFrame frame, AutoPlayChoiceCoverage choice, ScriptedInputMetadata input, AutoPlayInputSearchContext context)
    {
        return choice.Key == $"input:{frame.FieldId}:{input.Fingerprint}" && frame.Input!.Fingerprint == input.Fingerprint &&
            frame.Input.Masks.SequenceEqual(input.Masks) && frame.Input.Queries.SequenceEqual(input.Queries) && MatchesInputReplayContext(frame.Context, context) &&
            (frame.BeforeSelections ?? []).SequenceEqual(choice.BeforeSelections ?? []);
    }

    private static bool MatchesInputReplayContext(AutoPlayInputSearchContext first, AutoPlayInputSearchContext second)
    {
        return first.Visit == second.Visit && first.Navigation == second.Navigation && first.NavigationSource == second.NavigationSource && first.Event == second.Event &&
            first.Field == second.Field && first.Story == second.Story && first.ObjectId == second.ObjectId && first.Conditions == second.Conditions &&
            first.Target == second.Target && first.AbsenceGuard == second.AbsenceGuard && first.Availability == second.Availability &&
            first.ObservedControlLoss == second.ObservedControlLoss && first.SceneChoices.SequenceEqual(second.SceneChoices);
    }

    private static string CheckpointHash(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    internal static GameState ValidateInputSearchCheckpoint(AutoPlayInputSearchFrame frame, string directory)
    {
        if (frame.Checkpoint != Path.GetFileName(frame.Checkpoint) || string.IsNullOrEmpty(frame.Checkpoint) || frame.Sha256 != CheckpointHash(Path.Combine(directory, frame.Checkpoint)))
        {
            throw new InvalidDataException("A local input search checkpoint has a missing or changed byte identity.");
        }
        GameState state = AutoPlayCheckpointStore.Load(Path.Combine(directory, frame.Checkpoint));
        ValidateInputSearchCheckpointMetadata(frame, state.FieldId, state.EventState?.GetProperty("ProgramHash").GetString(), state.EventState?.GetProperty("Frame").GetInt64() ?? -1, state.FieldButtonInput);
        return state;
    }

    private static void ValidateInputSearchCheckpointMetadata(AutoPlayInputSearchFrame frame, int field, string? program, long callback, NativeFieldButtonInput? buttons)
    {
        if (field != frame.FieldId || program != frame.ProgramHash || frame.Input is { } input && (!frame.Prepared || !input.ObservedQueriesProven || input.Queries.Count == 0 || input.Masks.Count + (frame.IncludeNeutralInput ? 1 : 0) != frame.Options.Count || !HasNeutralScriptedInput(buttons, frame.FieldId, callback)) || frame.Input is null && (frame.IncludeNeutralInput || frame.Prepared || frame.Dialogue?.FirstChoice is null) || frame.Trials.Any(trial => trial.NeutralReceipt is { } receipt && (!HasNeutralInputSearchReceipt(frame, trial) || receipt.Buttons.SampledFrame != callback + 1)))
        {
            throw new InvalidDataException("A local input search checkpoint lost its original field, program, query domain or prepared input owner.");
        }
    }

    private sealed record InputSearchSnapshotHeader([property: JsonRequired] int FieldId, [property: JsonRequired] NativeFieldButtonInput? FieldButtonInput, [property: JsonRequired] InputSearchVmHeader EventState);
    private sealed record InputSearchVmHeader([property: JsonRequired] string ProgramHash, [property: JsonRequired] long Frame);

    internal static void ValidateImportedInputSearchCheckpoint(AutoPlayInputSearchFrame frame, string directory)
    {
        if (frame.Checkpoint != Path.GetFileName(frame.Checkpoint) || string.IsNullOrEmpty(frame.Checkpoint))
        {
            throw new InvalidDataException("A local input search checkpoint requires its original basename.");
        }
        using FileStream stream = File.OpenRead(Path.Combine(directory, frame.Checkpoint));
        if (frame.Sha256 != Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant())
        {
            throw new InvalidDataException("A local input search checkpoint has a missing or changed byte identity.");
        }
        // Import validates immutable bytes and replay metadata; full owner validation
        // still runs through GameSession.Load whenever a retained state is restored.
        InputSearchSnapshotHeader header = AutoPlayCheckpointStore.ReadProjection<InputSearchSnapshotHeader>(Path.Combine(directory, frame.Checkpoint));
        if (header.EventState is null)
        {
            throw new InvalidDataException("A local input search checkpoint requires its native VM header.");
        }
        ValidateInputSearchCheckpointMetadata(frame, header.FieldId, header.EventState.ProgramHash, header.EventState.Frame, header.FieldButtonInput);
    }

    internal static void ValidateInputSearchLedger(AutoPlayInputSearch search)
    {
        if (search.SnapshotsRetired && !search.Closed || search.Version != 1 || search.DistinctSampledPhysicalEdges != search.SampledPhysicalEdges.Count || search.DistinctSampledPhysicalEdges > search.TrialCount || search.TrialCount != search.Frames.Sum(frame => frame.Trials.Count) || search.TrialCount > AutoPlayInputSearch.MaximumTrials || search.Frames.Count > AutoPlayInputSearch.MaximumTrials || search.Frames.Select(frame => frame.Id).Distinct(StringComparer.Ordinal).Count() != search.Frames.Count || search.ActiveFrameId is not null && !search.Frames.Any(frame => frame.Id == search.ActiveFrameId))
        {
            throw new InvalidDataException("Unsupported or inconsistent local input search ledger.");
        }
        Dictionary<string, AutoPlayInputSearchFrame> frames = search.Frames.ToDictionary(frame => frame.Id, StringComparer.Ordinal);
        foreach (AutoPlayInputSearchFrame frame in search.Frames)
        {
            int first = frame.Input is null ? frame.Dialogue?.FirstChoice ?? -1 : 0;
            int count = frame.Input is null ? (frame.Dialogue?.LastChoice ?? -2) - first + 1 : frame.Input.Masks.Count + (frame.IncludeNeutralInput ? 1 : 0);
            if (frame.PreviousInputSelection is int previousInput && (frame.Input is null || !frame.Options.Contains(previousInput)))
            {
                throw new InvalidDataException("The preceding input occurrence is outside its original domain.");
            }
            if (first < 0 || count <= 0 || frame.IncludeNeutralInput && frame.Input is null || frame.PreferredSelection is int preferred && (frame.ParentId is not null || !frame.Options.Contains(preferred) || frame.Input is not null && preferred >= frame.Input.Masks.Count) || !frame.Options.SequenceEqual(Enumerable.Range(first, count)) || frame.Input is { } input && (input.Masks.Distinct().Count() != input.Masks.Count || input.Masks.Any(mask => mask is <= 0 or > ushort.MaxValue)) || frame.Trials.Select(trial => trial.Selection).Distinct().Count() != frame.Trials.Count || frame.ActiveTrial is int active && (active < 0 || active >= frame.Trials.Count))
            {
                throw new InvalidDataException("A local input search ledger has a changed ordered option domain or active trial.");
            }
            if (frame.ParentId is string parentId)
            {
                if (!frames.TryGetValue(parentId, out AutoPlayInputSearchFrame? parent) || frame.ParentTrial is not int parentTrial || parentTrial < 0 || parentTrial >= parent.Trials.Count || parent.Trials[parentTrial].ChildId != frame.Id)
                {
                    throw new InvalidDataException("A local input search ledger has an invalid parent edge.");
                }
            }
            else if (frame.ParentTrial is not null)
            {
                throw new InvalidDataException("A root local input frame cannot have a parent trial.");
            }
            HashSet<string> ancestors = [frame.Id];
            AutoPlayInputSearchFrame ancestor = frame;
            while (ancestor.ParentId is string ancestorId)
            {
                if (!ancestors.Add(ancestorId) || !frames.TryGetValue(ancestorId, out AutoPlayInputSearchFrame? next))
                {
                    throw new InvalidDataException("A local input search ledger has a cyclic or missing ancestor.");
                }
                ancestor = next;
            }
            for (int index = 0; index < frame.Trials.Count; index++)
            {
                AutoPlayInputSearchTrial trial = frame.Trials[index];
                bool neutral = frame.IncludeNeutralInput && frame.Input is { } neutralInput && trial.Selection == neutralInput.Masks.Count;
                bool physicalSelection = frame.Input is null || trial.Selection >= 0 && trial.Selection < frame.Input.Masks.Count;
                int? expectedMask = neutral ? 0 : physicalSelection ? frame.Input?.Masks[trial.Selection] : null;
                if (!frame.Options.Contains(trial.Selection) || trial.Mask != expectedMask || !neutral && trial.NeutralReceipt is not null || neutral && (trial.Sampled || trial.SampledQuery is not null || trial.NeutralReceipt is not null && !HasNeutralInputSearchReceipt(frame, trial)) || trial.Sampled && frame.Input is not null && (trial.SampledQuery is null || !frame.Input.Queries.Contains(trial.SampledQuery)) || trial.Outcome is AutoPlayInputTrialOutcome.ReturnedToObservedContext or AutoPlayInputTrialOutcome.ReachedNewBoundary or AutoPlayInputTrialOutcome.ControlReturn && !trial.Sampled && !HasNeutralInputSearchReceipt(frame, trial) || (trial.Outcome == AutoPlayInputTrialOutcome.NativeLoss) != (trial.Loss is not null))
                {
                    throw new InvalidDataException("A local input search trial has inconsistent sampling, outcome or physical alternative.");
                }
                trial.Loss?.Validate();
                if (trial.Loss is { } loss && !NativeFieldRuntimeProfile.IsSupportedImage(loss.ExecutableHash))
                {
                    throw new InvalidDataException("A failed local input trial requires its authenticated original loss receipt.");
                }
                if (trial.ChildId is string childId && (!frames.TryGetValue(childId, out AutoPlayInputSearchFrame? child) || child.ParentId != frame.Id || child.ParentTrial != index))
                {
                    throw new InvalidDataException("A local input search trial has an invalid retained child edge.");
                }
                if (trial.Outcome == AutoPlayInputTrialOutcome.ControlReturnWithoutInput &&
                    (!search.Closed || frame.Id != search.ActiveFrameId || index != frame.ActiveTrial || !IsUnconsumedPhysicalTrial(frame, trial)))
                {
                    throw new InvalidDataException("A control return without input requires its closed, unsampled terminal trial.");
                }
            }
        }
        AutoPlayInputSearch observedKnowledge = new();
        foreach (AutoPlayInputSearchFrame frame in search.Frames)
        {
            foreach (AutoPlayInputSearchTrial trial in frame.Trials)
            {
                RecordInputSearchKnowledge(observedKnowledge, frame, trial);
            }
        }
        if (!search.SampledPhysicalEdges.SetEquals(observedKnowledge.SampledPhysicalEdges))
        {
            throw new InvalidDataException("Local input search progress must match its actual sampled native receipts.");
        }
    }

    private void ImportInputSearch(AutoPlayRunState saved, string directory, Func<string?, string?> import, JsonElement manifest)
    {
        IEnumerable<AutoPlayInputSearch> searches = saved.InputSearch is { } active ? saved.InputSearchHistory.Append(active) : saved.InputSearchHistory;
        int historyIndex = 0;
        foreach (AutoPlayInputSearch search in searches)
        {
            JsonElement serialized = ReferenceEquals(search, saved.InputSearch) ? manifest.GetProperty(nameof(AutoPlayRunState.InputSearch)) : manifest.GetProperty(nameof(AutoPlayRunState.InputSearchHistory))[historyIndex++];
            RestoreInputSearchKnowledge(search, serialized.TryGetProperty(nameof(AutoPlayInputSearch.SampledPhysicalEdges), out _));
            ValidateInputSearchLedger(search);
            foreach (AutoPlayInputSearchFrame frame in search.Frames)
            {
                if (!saved.InputSearchChoiceKeys.Contains(frame.Key))
                {
                    throw new InvalidDataException("A local input search frame lost its separate coverage ownership.");
                }
                if (search.Closed)
                {
                    frame.Checkpoint = string.Empty;
                    frame.Context.BeforeCheckpoint = null;
                    continue;
                }
                if (search.SnapshotsRetired)
                {
                    throw new InvalidDataException("An open input search cannot retire its replay snapshots.");
                }
                ValidateImportedInputSearchCheckpoint(frame, directory);
                frame.Checkpoint = import(frame.Checkpoint)!;
                frame.Sha256 = CheckpointHash(Path.Combine(runDirectory!, frame.Checkpoint));
                frame.Context.BeforeCheckpoint = import(frame.Context.BeforeCheckpoint);
            }
            search.SnapshotsRetired = search.Closed;
        }
    }
}
