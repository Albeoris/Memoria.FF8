namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    internal enum EntryStage
    {
        None,
        Actors,
        Camera
    }

    private EntryStage entryStage;

    // Only the time outside regular simulation belongs to the camera offset.
    // The setup ticks are already included in Frame and in the actors' clocks.
    internal int OpeningFrame { get; private set; }
    public bool Entering => Frame == 0 || entryStage != EntryStage.None;

    internal bool AdvanceOpening(int length, Ff9Session? session)
    {
        if (!Entering || OpeningFrame + Frame >= length)
        {
            entryStage = EntryStage.None;
            return false;
        }
        if (session != null && !ReferenceEquals(session.Battle, this))
        {
            throw new InvalidOperationException("The selected battle has left this session.");
        }

        // Service the actor initializers and the root's first opportunity to
        // see their masks. Commands enqueued by that pass wait for the shot.
        bool settingUp = entryStage != EntryStage.Camera;
        if (settingUp && _commands.Count == 0 && Message == null)
        {
            bool rootCanSeeActors = _initialized;
            if (session == null)
            {
                Tick();
            }
            else
            {
                session.Tick();
            }
            entryStage = rootCanSeeActors ? EntryStage.Camera : EntryStage.Actors;
        }
        else
        {
            entryStage = EntryStage.Camera;
            OpeningFrame++;
        }
        if (settingUp && entryStage == EntryStage.Camera)
        {
            foreach (BattleUnit unit in Units)
            {
                unit.StartsPaused |= !unit.Active || unit.Hidden || unit.MotionPaused;
            }
        }
        if (OpeningFrame + Frame >= length || Finished)
        {
            entryStage = EntryStage.None;
        }
        return true;
    }
}
