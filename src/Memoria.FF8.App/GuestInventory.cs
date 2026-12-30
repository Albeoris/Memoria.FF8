using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum GuestInventorySection
{
    Items,
    Magic,
    Equipment,
    Materia,
    Support,
    GuardianForces,
    Junctions,
    Commands,
    Abilities,
    Row,
    Recovery
}

/// <summary>One draft revision, one payer, one native menu operation. Entries never translate an item number between games.</summary>
internal abstract partial class GuestInventory : IDisposable
{
    internal sealed class Entry
    {
        private readonly GuestInventory owner;
        private readonly CombinedSessionSave revision;
        private readonly Func<Entry[]>? open;
        private readonly Func<CombinedSessionSave>? execute;

        internal Entry(GuestInventory owner, string title, string detail, GuestInventorySection? section, Func<Entry[]>? open, Func<CombinedSessionSave>? execute, string? unavailable = null)
        {
            this.owner = owner;
            revision = owner.Source;
            Title = title;
            Detail = detail;
            Section = section;
            this.open = open;
            this.execute = execute;
            Unavailable = unavailable;
        }

        internal string Title { get; }
        internal string Detail { get; }
        internal string? Unavailable { get; }
        internal GuestInventorySection? Section { get; }
        internal bool CanOpen => open is not null;
        internal GuestInventory? Recipient { get; init; }
        internal bool GroupRecovery { get; init; }
        internal Func<CombinedSessionSave, CombinedSessionSave>? Publish { get; init; }

        internal Entry[] Open()
        {
            owner.RequireCurrent(revision);
            if (Unavailable is not null)
            {
                throw new InvalidOperationException(Unavailable);
            }
            return open?.Invoke() ?? throw new InvalidOperationException("This operation has no submenu.");
        }

        internal CombinedSessionSave Commit(CombinedSessionSave current)
        {
            owner.RequireCurrent(revision);
            owner.RequireCurrent(current);
            if (Unavailable is not null || execute is null)
            {
                throw new InvalidOperationException(Unavailable ?? "Choose an action first.");
            }
            Recipient?.RequireCurrent(current);
            if (Interlocked.Exchange(ref owner.committed, 1) != 0)
            {
                throw new InvalidOperationException("This menu action was already applied.");
            }
            CombinedSessionSave next = execute();
            CombinedSessionSave unchanged = owner.Origin switch
            {
                SessionGame.Ff7 => next with { Ff7 = current.Ff7 },
                SessionGame.Ff8 => next with { Ff8Payload = current.Ff8Payload },
                SessionGame.Ff9 => next with { Ff9Payload = current.Ff9Payload },
                _ => throw new InvalidOperationException("Unknown inventory owner.")
            };
            if (!next.HasWorld(owner.Origin) || unchanged != current)
            {
                throw new InvalidOperationException("A native menu operation changed an unrelated world.");
            }
            if (Publish is not null)
            {
                next = Publish(next);
            }
            // The title editor can prepare the guest's world before creating the destination.
            CombinedSessionSave validation = current.HasWorld(current.ActiveGame) ? next : CrossoverSaveAdapter.SelectWorld(next, owner.Origin);
            validation.Validate();
            owner.accepted = next;
            return next;
        }
    }

    private readonly Func<string, string, string> localize;
    private bool disposed;
    private int committed;
    private CombinedSessionSave? accepted;

    protected GuestInventory(CombinedSessionSave source, CharacterAppearanceMapping actor, IEnumerable<CharacterAppearanceMapping> mappings, Func<string, string, string> localize)
    {
        Source = source;
        Origin = actor.AppearanceGame;
        Character = actor.AppearanceCharacter;
        roster = mappings.Where(mapping => mapping.StoryGame == actor.StoryGame).ToArray();
        Party = OwnerMappings.Select(mapping => mapping.AppearanceCharacter).Distinct().ToArray();
        this.localize = localize;
        if (!Party.Contains(Character) || !source.HasWorld(Origin) || Origin == actor.StoryGame || source.Ff7?.Battle is not null || source.MixedBattlePayload is not null)
        {
            throw new InvalidOperationException("Choose a guest with a saved field or world session.");
        }
    }

    protected CombinedSessionSave Source { get; private set; }
    protected IEnumerable<CharacterAppearanceMapping> OwnerMappings => roster.Where(mapping => mapping.AppearanceGame == Origin);
    internal SessionGame Origin { get; }
    protected int Character { get; }
    protected int[] Party { get; }
    internal abstract string Name { get; }
    internal abstract string Summary { get; }
    protected abstract Entry[] OwnerSections();

    internal static GuestInventory Open(LaunchOptions options, CombinedSessionSave source, CharacterAppearanceMapping actor, CharacterAppearanceMapping[] mappings, Func<string, string, string>? localize = null)
    {
        localize ??= (_, fallback) => fallback;
        GuestInventory menu = actor.AppearanceGame switch
        {
            SessionGame.Ff7 => new Ff7GuestInventory(source, actor, mappings, localize),
            SessionGame.Ff8 => new Ff8GuestInventory(source, actor, mappings, localize),
            SessionGame.Ff9 => new Ff9GuestInventory(source, actor, mappings, localize),
            _ => throw new ArgumentOutOfRangeException(nameof(actor))
        };
        try
        {
            menu.options = options;
            menu.Load(options);
            return menu;
        }
        catch
        {
            menu.Dispose();
            throw;
        }
    }

    protected abstract void Load(LaunchOptions options);
    protected abstract void Release();

    internal void Refresh(CombinedSessionSave next)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!ReferenceEquals(next, accepted) || ReferenceEquals(next, Source))
        {
            throw new InvalidOperationException(Text("stale", "The inventory has changed. Open it again."));
        }
        Source = next;
        accepted = null;
        CloseRecipient();
        ReloadOwner();
        committed = 0;
    }

    protected virtual void ReloadOwner()
    {
    }

    protected string Text(string key, string fallback) => localize("inventory." + key, fallback);
    protected string Unavailable => Text("unavailable", "Unavailable for this character.");
    protected string Remove => Text("remove", "Remove");

    protected Entry Category(GuestInventorySection section, string fallback, Func<Entry[]> open, string detail = "", string? unavailable = null)
    {
        return new(this, Text(section.ToString(), fallback), detail, section, open, null, unavailable);
    }

    protected Entry Group(string title, string detail, Func<Entry[]> open, string? unavailable = null)
    {
        return new(this, title, detail, null, open, null, unavailable);
    }

    protected Entry Action(string title, string detail, Func<CombinedSessionSave> execute, string? unavailable = null)
    {
        return new(this, title, detail, null, null, execute, unavailable);
    }

    private void RequireCurrent(CombinedSessionSave current)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!ReferenceEquals(Source, current) || committed != 0)
        {
            throw new InvalidOperationException(Text("stale", "The inventory has changed. Open it again."));
        }
    }

    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            CloseRecipient();
            Release();
        }
    }
}
