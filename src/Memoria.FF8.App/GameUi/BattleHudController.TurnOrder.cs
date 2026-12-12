using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class BattleHudController
{
    /// <summary>How the Turn-Based turn order list is shown; mirrors the Turn order setting.</summary>
    public BattleTurnOrderMode TurnOrderMode { get; set; } = BattleTurnOrderMode.Off;

    /// <summary>Corner that holds the turn order list; mirrors the Turn order position setting.</summary>
    public BattleTurnOrderPosition TurnOrderPosition { get; set; } = BattleTurnOrderPosition.TopLeft;

    public BattleTurnOrderPreset TurnOrderPreset { get; set; } = BattleTurnOrderPreset.Classic;
    public double? TurnOrderX { get; set; }
    public double? TurnOrderY { get; set; }

    /// <summary>Party ATB gauge visibility; mirrors the ATB gauges setting.</summary>
    public BattleAtbGaugeMode AtbGaugeMode { get; set; } = BattleAtbGaugeMode.On;

    /// <summary>Combatants the player is aiming at right now, including targets already queued for a multi-cast; empty outside target selection.</summary>
    internal IReadOnlySet<string> TurnOrderTargetIds
    {
        get
        {
            if (!SelectingTarget)
            {
                return EmptyTargetIds;
            }
            HashSet<string> ids = new(selectedMagicTargets, StringComparer.Ordinal);
            if (SelectingTargetGroup)
            {
                foreach (string queued in selectedMagicTargets)
                {
                    BattleCombatant? anchor = session.Combatants.FirstOrDefault(candidate => candidate.Id == queued);
                    if (anchor is not null)
                    {
                        ids.UnionWith(SelectingBothSides(SelectedAction) ? Targets.Select(target => target.Id) : SelectableTargets.Where(target => target.IsPlayer == anchor.IsPlayer).Select(target => target.Id));
                    }
                }
                ids.UnionWith(Targets.Select(target => target.Id));
            }
            else if (SelectedTarget is { } target)
            {
                ids.Add(target.Id);
            }
            return ids;
        }
    }

    private static readonly IReadOnlySet<string> EmptyTargetIds = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Reports whether an active mod supplies a portrait for an original monster model.</summary>
    public Func<int, bool>? EnemyPortraitAvailable { get; set; }
}
