using Memoria.FF8.Events;
using Memoria.FF8.GameUi;

namespace Memoria.FF8;

internal sealed class DialoguePageCache
{
    internal readonly record struct Opening(long Generation, long Request, int Page);
    internal readonly record struct Layout(DialogueWindow? Window, string Family, float Size, string ExpandedKey, GameTextLayoutMode Mode = default, int RetiredRows = 0);
    internal sealed record Presentation(IReadOnlyList<DialogueVisualPage> Pages, DialoguePager Pager, float LineHeight);
    private sealed record Entry(DialogueState Dialogue, Opening? Opening, bool ValueIdentity, Layout Layout, Presentation Presentation);

    private readonly Dictionary<int, Entry> entries = [];

    public (IReadOnlyList<DialogueVisualPage> Pages, DialoguePager Pager) Get(DialogueState dialogue, DialogueWindow? window, string family, float size, string expandedKey, bool valueIdentity, Func<IReadOnlyList<DialogueVisualPage>> create, bool retainPosition = false)
    {
        Layout layout = new(window, family, size, expandedKey);
        Presentation result = GetOrCreate(dialogue, null, valueIdentity, layout, create, static factory => (factory(), 0), retainPosition);
        return (result.Pages, result.Pager);
    }

    internal Presentation? Read(int channel, Opening opening)
    {
        return entries.TryGetValue(channel, out Entry? entry) && entry.Opening == opening ? entry.Presentation : null;
    }

    internal Presentation Get(DialogueState dialogue, Opening opening, Layout layout, Func<(IReadOnlyList<DialogueVisualPage> Pages, float LineHeight)> create)
    {
        return GetOrCreate(dialogue, opening, false, layout, create, static factory => factory(), true);
    }

    private Presentation GetOrCreate<T>(DialogueState dialogue, Opening? opening, bool valueIdentity, Layout layout, T source, Func<T, (IReadOnlyList<DialogueVisualPage> Pages, float LineHeight)> create, bool retainPosition)
    {
        entries.TryGetValue(dialogue.Channel, out Entry? entry);
        bool sameOpening = entry is not null && entry.Opening == opening && (opening.HasValue || SameOpening(entry.Dialogue, dialogue, valueIdentity));
        if (sameOpening && entry!.ValueIdentity == valueIdentity && entry.Layout == layout)
        {
            return entry.Presentation;
        }

        var (pages, lineHeight) = create(source);
        DialoguePager pager = new();
        if (retainPosition && sameOpening)
        {
            Presentation previous = entry!.Presentation;
            pager.ReflowFrom(previous.Pager, pages, entry.Layout.RetiredRows != layout.RetiredRows ? previous.Pages : null);
        }
        Presentation presentation = new(pages, pager, lineHeight);
        entries[dialogue.Channel] = new(dialogue, opening, valueIdentity, layout, presentation);
        return presentation;
    }

    internal static bool SameOpening(DialogueState previous, DialogueState current, bool valueIdentity)
    {
        if (valueIdentity)
        {
            if (previous.Operation == WorldMapScene.NativeEventChoiceOperation && current.Operation == WorldMapScene.NativeEventChoiceOperation)
            {
                return previous with { InitialChoice = current.InitialChoice, CanConfirm = current.CanConfirm } == current;
            }
            return previous == current;
        }
        // Confirmation and MESSYNC replace the dialogue record but retain the physical window.
        return previous.NativeWindow is not null ? ReferenceEquals(previous.NativeWindow, current.NativeWindow) : ReferenceEquals(previous, current);
    }

    public void RetainChannels(IReadOnlyList<int> channels)
    {
        RetainChannels(channels, static channel => channel);
    }

    internal void RetainChannels<T>(IReadOnlyList<T> active, Func<T, int?> channelOf)
    {
        foreach (int channel in entries.Keys)
        {
            int index = 0;
            while (index < active.Count && channelOf(active[index]) != channel)
            {
                index++;
            }
            if (index == active.Count)
            {
                entries.Remove(channel);
            }
        }
    }

    public void Complete(DialogueState dialogue)
    {
        if (dialogue.FirstChoice is not null || dialogue.IsNamePrompt)
        {
            if (dialogue.NativeWindow is null)
            {
                entries.Remove(dialogue.Channel);
            }
            return;
        }
        // Native windows remain visible during closing; RetainChannels removes them once hidden.
        foreach (int channel in entries.Where(pair => pair.Value.Dialogue is { CanConfirm: true, FirstChoice: null, IsNamePrompt: false, NativeWindow: null }).Select(pair => pair.Key).ToArray())
        {
            entries.Remove(channel);
        }
    }

    internal DialoguePager? ReadPager(int channel) => entries.GetValueOrDefault(channel)?.Presentation.Pager;

    public void Clear()
    {
        entries.Clear();
    }
}
