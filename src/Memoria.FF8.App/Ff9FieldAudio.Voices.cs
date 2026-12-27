using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff9FieldAudio
{
    private readonly Ff9Resources? speech;
    private readonly Dictionary<int, DialogVoice> dialogs = [];
    private sealed record DialogVoice(DialogState Dialog, int Page, int? Option);

    internal void UpdateVoices(FieldResources field, FieldState state)
    {
        if (speech?.Voice is not { } settings)
        {
            return;
        }
        foreach (int window in dialogs.Keys.ToArray())
        {
            DialogVoice previous = dialogs[window];
            if (!state.Dialogs.TryGetValue(window, out var current) || current != previous.Dialog || current.Page != previous.Page)
            {
                dialogs.Remove(window);
                if (settings.StopVoiceWhenDialogDismissed)
                {
                    StopVoice(window);
                }
            }
        }
        foreach ((int window, DialogState dialog) in state.Dialogs)
        {
            int? option = dialog.ChoiceCount == 0 ? null : dialog.Selection;
            bool existing = dialogs.TryGetValue(window, out var previous);
            if (existing && previous!.Option == option)
            {
                continue;
            }
            int page = dialog.Page;
            DialogVoice entry = new(dialog, page, option);
            dialogs[window] = entry;
            int? actor = state.Actors.ContainsKey(dialog.Owner) ? dialog.Owner : null;
            Ff9VoiceKey? key = speech.FieldVoice(field, dialog.TextId, page, actor, existing ? option : null);
            bool readChoice = key != null && !existing && option.HasValue;
            if (key == null && !existing && option.HasValue)
            {
                key = speech.FieldVoice(field, dialog.TextId, page, actor, option);
            }
            if (key != null)
            {
                PlayVoice(key, window, completed: Finished);
            }

            void Finished()
            {
                if (!ReferenceEquals(dialogs.GetValueOrDefault(window), entry) || state.Dialogs.GetValueOrDefault(window) != dialog || dialog.Page != page)
                {
                    return;
                }
                if (readChoice && dialog.Selection == option && speech.FieldVoice(field, dialog.TextId, page, actor, option) is { } choice)
                {
                    PlayVoice(choice, window);
                }
                else if (settings.AutoDismissDialogAfterCompletion && dialog.ChoiceCount == 0)
                {
                    dialog.CompleteVoice(page);
                }
            }
        }
    }

    internal void PlayVoice(Ff9VoiceKey key, int slot, int priority = 0, Action? completed = null)
    {
        if (speech?.Voice is { } settings)
        {
            Play(Ff9SoundBank.Voice, 0, settings.Volume * 127 / 100, slot: slot, voice: key, completed: completed, priority: priority);
        }
    }

    internal int? VoicePriority(int mask)
    {
        return channels.Find(channel => channel.Key.Bank == Ff9SoundBank.Voice && (channel.Slot & mask) != 0)?.Priority;
    }

    internal void PlayBattleVoice(BattleSpeech cue)
    {
        if (cue.Speakers != 0)
        {
            bool Overlaps(Channel channel) => channel.Key.Bank == Ff9SoundBank.Voice && (channel.Slot & cue.Speakers) != 0;
            if (channels.Any(channel => Overlaps(channel) && channel.Priority >= cue.Priority))
            {
                return;
            }
            for (int i = channels.Count - 1; i >= 0; i--)
            {
                if (Overlaps(channels[i]))
                {
                    Remove(i);
                }
            }
        }
        PlayVoice(cue.Key, cue.Speakers, cue.Priority);
    }

    private void StopVoice(int slot)
    {
        for (int i = channels.Count - 1; i >= 0; i--)
        {
            if (channels[i].Key.Bank == Ff9SoundBank.Voice && channels[i].Slot == slot)
            {
                Remove(i);
            }
        }
    }
}
