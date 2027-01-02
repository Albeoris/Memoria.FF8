using Memoria.FF8.GameUi;

namespace Memoria.FF8;

/// <summary>Retains only the intent to open the editor. The owner captures its state after settlement.</summary>
internal sealed class WorldSwitchRequest<T> where T : class
{
    private T? owner;

    internal bool Pending => owner != null;

    internal bool Toggle(T current)
    {
        owner = ReferenceEquals(owner, current) ? null : current;
        return Pending;
    }

    internal bool TakeWhenReady(T? current, bool ready)
    {
        if (!ReferenceEquals(current, owner))
        {
            owner = null;
        }
        if (!Pending || !ready)
        {
            return false;
        }
        owner = null;
        return true;
    }

    internal void Connect(MenuController menu, Func<T?> deferredOwner, Func<string?> unavailable, Action open, Action<string> closeWithNotice, Func<string, string, string> text)
    {
        string Label() => text("crossworld.menu", "Cross-world");
        string AfterBattle() => text("crossworld.after-battle", "Open after battle");
        string Cancel() => text("crossworld.cancel-queue", "Cancel pending switch");
        string Help() => deferredOwner() == null ? text("crossworld.help", "Choose a world and assign visiting characters.") : Pending ? Cancel() : AfterBattle();

        void Select()
        {
            if (deferredOwner() is { } current)
            {
                closeWithNotice(Toggle(current) ? AfterBattle() : text("crossworld.cancelled", "Pending switch cancelled."));
                return;
            }
            owner = null;
            open();
        }

        menu.ConnectWorldSwitch(() => deferredOwner() != null ? null : unavailable(), Select, Label, Help);
    }
}
