using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using static Memoria.FF9.Runtime.Ff9Session;

namespace Memoria.FF9.Runtime;

internal readonly record struct DialogContext(GameProgress Progress, Ff9Resources Resources, FieldResources? Field, IReadOnlyDictionary<int, int> Values, int ChoiceMask, int MessageSpeed = DialogPage.DefaultMessageSpeed);

public sealed partial class DialogState
{
    private bool voiceFinished;

    // Keep an in-progress page on its original signal timeline after a host preference change.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MessageSpeed { get; set; }

    public void CompleteVoice(int page)
    {
        if (Page == page)
        {
            voiceFinished = true;
        }
    }

    internal void BeginPage(DialogPage page, DialogContext context, ref int signal, ref int choice)
    {
        voiceFinished = false;
        MessageSpeed = context.MessageSpeed == DialogPage.DefaultMessageSpeed ? null : context.MessageSpeed;
        Timing = null;
        SubstitutionLengths = null;
        Timer = page.Timer;
        PromptButton = 0;
        ChoiceCount = 0;
        CancelChoice = -1;
        ResolveTiming(page, context);
        BeginStep(page, 0, context.ChoiceMask, ref signal, ref choice);
    }

    internal void Restore(DialogPage page, DialogContext context)
    {
        // Earlier saves without a step already displayed the page and emitted its signals.
        int step = Step ??= page.Steps.Length - 1;
        if ((uint)step >= page.Steps.Length || (uint)WaitTicks > page.Steps[step].Wait ||
            (WaitTicks == 0) != (page.Steps[step].Wait == 0) || SignalFrame < 0 ||
            ChoiceCount > 0 && !Available(Selection))
        {
            throw new InvalidDataException($"Invalid playback position in message {TextId}.");
        }
        // A wait can expire on the next tick even if no printing frame was saved.
        if (SignalFrame.HasValue || WaitTicks > 0)
        {
            ResolveTiming(page, context);
        }
        PromptButton = WaitTicks == 0 ? ButtonFor(page.Button) : 0;
    }

    internal int VisibleCharacters => SignalFrame is int frame && Timing != null
        ? Timing[Step.GetValueOrDefault()].VisibleCharacters(frame / (double)FieldTicksPerSecond)
        : int.MaxValue;

    internal DialogStep[] ResolveTiming(DialogPage page, DialogContext context)
    {
        if (Timing != null)
        {
            return Timing;
        }
        int speed = MessageSpeed ?? DialogPage.DefaultMessageSpeed;
        if (!page.HasSubstitutions)
        {
            return Timing = page.ResolveTiming(static _ => 0, speed);
        }

        // Freeze the widths at opening. A script may change a message register
        // before a save, while a later signal still belongs to this sentence.
        List<int> lengths = [];
        DialogStep[] timing = page.ResolveTiming(Length, speed);
        if (SubstitutionLengths is { } saved && saved.Length != lengths.Count)
        {
            throw new InvalidDataException($"Invalid substitution count in message {TextId}.");
        }
        SubstitutionLengths ??= lengths.ToArray();
        return Timing = timing;

        int Length(string marker)
        {
            int count = SubstitutionLengths is { } stored && lengths.Count < stored.Length
                ? stored[lengths.Count]
                : context.Progress.MessageParts(context.Resources, context.Field, marker, context.Values).Sum(part => DialogPage.CharacterCount(part.Text));
            if (count < 0 || count > ushort.MaxValue)
            {
                throw new InvalidDataException("Invalid dialog substitution length.");
            }
            lengths.Add(count);
            return count;
        }
    }

    private void EmitSignals(DialogStep step, int frame, ref int value)
    {
        SignalFrame = frame < Math.Ceiling(step.Duration * FieldTicksPerSecond) ? frame : null;
        foreach (DialogSignal signal in step.Signals)
        {
            int due = (int)Math.Ceiling(signal.Seconds * FieldTicksPerSecond);
            if (due > frame)
            {
                break;
            }
            if (due == frame)
            {
                value = signal.Value ?? value + 1;
            }
        }
    }

    private void BeginStep(DialogPage page, int index, int mask, ref int signal, ref int choice)
    {
        DialogStep step = (Timing ?? throw new InvalidOperationException("The message has no timeline."))[index];
        Step = index;
        WaitTicks = step.Wait;
        EmitSignals(step, 0, ref signal);
        if (step.Wait > 0)
        {
            return;
        }

        PromptButton = ButtonFor(page.Button);
        ChoiceCount = page.Choices;
        if (ChoiceCount > 0)
        {
            ChoiceMask = page.Masked ? mask : -1;
            CancelChoice = Available(page.Cancel) ? page.Cancel : NextChoice(0, -1);
            Selection = Available(InitialChoice) ? InitialChoice : NextChoice(-1, 1);
            choice = Selection;
        }
    }

    /// <summary>Returns true when the caller can open the next page or release the event thread.</summary>
    internal bool Advance(DialogPage page, DialogContext context, ref int triggered, ref int signal, ref int choice)
    {
        if (Timing == null && (SignalFrame.HasValue || WaitTicks > 0))
        {
            ResolveTiming(page, context);
        }
        if (SignalFrame is int frame)
        {
            DialogStep step = Timing![Step.GetValueOrDefault()];
            EmitSignals(step, frame + 1, ref signal);
            if ((triggered & ConfirmButton) != 0 && !step.Signals.Any(marker => marker.Seconds * FieldTicksPerSecond > frame + 1))
            {
                SignalFrame = null;
                triggered = 0;
            }
            return false;
        }
        if (WaitTicks > 0)
        {
            if (--WaitTicks == 0)
            {
                BeginStep(page, Step.GetValueOrDefault() + 1, context.ChoiceMask, ref signal, ref choice);
            }
            return false;
        }
        if (Timer > 0 && --Timer == 0)
        {
            return true;
        }
        if (voiceFinished && Timer == 0 && PromptButton == 0 && ChoiceCount == 0)
        {
            return true;
        }

        // A question may keep its cursor while the script polls the buttons.
        if (ChoiceCount > 0 && (triggered & 0x50) != 0)
        {
            int delta = (triggered & 0x10) != 0 ? -1 : 1;
            Selection = NextChoice(Selection, delta);
            choice = Selection;
        }
        bool cancel = (triggered & CancelButton) != 0 && CancelChoice >= 0;
        if (Timer != 0 || !cancel && (triggered & ConfirmButton) == 0)
        {
            return false;
        }
        if (ChoiceCount > 0)
        {
            choice = cancel ? CancelChoice : Selection;
        }
        triggered = 0;
        return true;
    }
}
