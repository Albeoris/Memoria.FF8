using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private bool TryAdvanceAutoPlayPartyMenu()
    {
        if (autoPlay is not { Running: true, Paused: false } || Session is not { } session || session.Host.Process.Menu is not { Mode: 7, Completed: false } menu)
        {
            return false;
        }
        // QPTY and the following field instructions can leave every active slot empty between groups.
        IFf7GuestFieldVitals? roster = session.BeginGuestFieldEntry?.Invoke().ForParty(Array.ConvertAll(session.Progress.Characters, character => character.Id));
        int[] members = ChooseAutoPlayStoryParty(session.Progress, (roster ?? session.GuestFieldVitals)?.ReadAll(), menu.Parameter);
        if (!session.CompleteStoryPartyMenu(menu.RequestId, members))
        {
            throw new InvalidOperationException("The native party selector rejected the automatic party or its menu ownership.");
        }
        storyPartyMenuRequest = null;
        storyPartyMembers = members;
        ClosePlayerMenu();
        autoPlay.ResetIdleDeadline();
        return true;
    }

    internal static int[] ChooseAutoPlayStoryParty(Ff7Progress progress, IReadOnlyList<Ff7GuestFieldVitalsView>? guests = null, int parameter = 0)
    {
        if (progress.Party.Length != 3)
        {
            throw new InvalidDataException("The native party selector requires three party slots.");
        }
        Ff7StoryPartySelection selection = Ff7StoryPartySelection.Read(parameter);
        Dictionary<int, int> hitPoints = progress.Characters.ToDictionary(character => character.Id, character => character.HitPoints);
        foreach (Ff7GuestFieldVitalsView guest in guests ?? [])
        {
            hitPoints[guest.StoryCharacter] = guest.Hp;
        }
        int[] members = [255, 255, 255];
        HashSet<int> selected = [];
        for (int slot = 0; slot < members.Length; slot++)
        {
            int id = progress.Party[slot];
            if (id is < 0 or > 8)
            {
                continue;
            }
            bool available = (progress.AvailableCharacters & 1 << id) != 0;
            bool locked = (progress.LockedCharacters & 1 << id) != 0;
            if (locked && !available)
            {
                throw new NotSupportedException("The native party selector has an unavailable locked party member.");
            }
            int remainingLocks = progress.Party.Skip(slot + 1).Count(later => later != 255 && (progress.LockedCharacters & (1 << later)) != 0);
            if (available && (locked || selected.Count + remainingLocks < selection.RequiredMembers && hitPoints.GetValueOrDefault(id) > 0))
            {
                if (!selected.Add(id))
                {
                    throw new InvalidDataException("The native party selector contains duplicate current party members.");
                }
                members[slot] = id;
            }
        }
        for (int slot = 0; slot < members.Length; slot++)
        {
            if (selected.Count >= selection.RequiredMembers || members[slot] != 255)
            {
                continue;
            }
            IEnumerable<int> available = Enumerable.Range(0, 9).Where(id => (progress.AvailableCharacters & 1 << id) != 0 && (progress.LockedCharacters & 1 << id) == 0 && !selected.Contains(id));
            int replacement = available.FirstOrDefault(id => hitPoints.GetValueOrDefault(id) > 0, -1);
            if (replacement < 0 && selection.PartyCount > 1)
            {
                // All remaining members can be required. The field opens the equipment menu after selection.
                replacement = available.FirstOrDefault(-1);
            }
            if (replacement < 0)
            {
                throw new NotSupportedException($"Automatic play cannot form a native party of {selection.RequiredMembers} from the available living members and locked slots.");
            }
            members[slot] = replacement;
            selected.Add(replacement);
        }
        if (!selection.Accepts(progress, members))
        {
            throw new NotSupportedException("The locked slots conflict with the required party size.");
        }
        return members;
    }
}
