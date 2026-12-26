using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using static Memoria.FF9.Runtime.Ff9Session;

namespace Memoria.FF9.Runtime;

public sealed partial class DialogState
{
    internal int VisibleCharacters => SignalFrame is int frame && Timing != null
        ? Timing[Step.GetValueOrDefault()].VisibleCharacters(frame / (double)FieldTicksPerSecond)
        : int.MaxValue;

    internal DialogStep[] ResolveTiming(DialogPage page, GameProgress progress, Ff9Resources resources, FieldResources? field, IReadOnlyDictionary<int, int> values)
    {
        if (Timing != null)
        {
            return Timing;
        }
        if (!page.HasSubstitutions)
        {
            return Timing = page.Steps;
        }

        // Freeze the widths at opening. A script may change a message register
        // before a save, while a later signal still belongs to this sentence.
        List<int> lengths = [];
        DialogStep[] timing = page.ResolveTiming(Length);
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
                : progress.MessageParts(resources, field, marker, values).Sum(part => DialogPage.CharacterCount(part.Text));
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

    internal void BeginStep(DialogPage page, int index, int mask, ref int signal, ref int choice)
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
    internal bool Advance(DialogPage page, int mask, ref int triggered, ref int signal, ref int choice)
    {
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
                BeginStep(page, Step.GetValueOrDefault() + 1, mask, ref signal, ref choice);
            }
            return false;
        }
        if (Timer > 0 && --Timer == 0)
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
