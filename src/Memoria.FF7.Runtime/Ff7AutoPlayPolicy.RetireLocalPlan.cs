namespace Memoria.FF7.Runtime;

public sealed partial class Ff7AutoPlayPolicy
{
    private static bool RetireValidatedLocalPlan(Ff7AutoPlayState state, Ff7AutoPlayActiveEvent active)
    {
        var coverage = state.Coverage.Visits.SingleOrDefault(visit => visit.Visit.Key == active.VisitId)?.Events.SingleOrDefault(item => item.Event.Id == active.EventId);
        if (coverage?.Conditions?.ActiveEntry == active.ConditionFingerprint)
        {
            coverage.Conditions.ActiveEntry = null;
        }
        state.Active = null;
        state.NavigationGoal = null;
        state.TravelCommitment = null;
        return true;
    }
}
