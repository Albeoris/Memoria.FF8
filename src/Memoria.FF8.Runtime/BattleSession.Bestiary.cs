using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private const uint NativeEnemyStolenFlag = 0x800;

    /// <summary>
    /// Reads what this battle revealed for the Bestiary from facts the session already keeps across turn advances and
    /// snapshots: the event log, accepted defeats, party Scan knowledge and each enemy's stolen flag.
    /// </summary>
    public BestiaryBattleObservation ObserveBestiary()
    {
        Dictionary<string, BattleCombatant> enemies = combatants.Where(actor => !actor.IsPlayer && actor.ModelId is >= 0 and <= BestiaryProfile.MaximumModelId).ToDictionary(actor => actor.Id, StringComparer.Ordinal);
        HashSet<string> party = combatants.Where(actor => actor.IsPlayer).Select(actor => actor.Id).ToHashSet(StringComparer.Ordinal);
        // A fleeing enemy leaves without a defeat fact or a Defeated event, so it is never counted here.
        HashSet<string> defeated = enemyDefeats.Select(defeat => defeat.AllocationId).Concat(events.Where(item => item.Kind == "Defeated").Select(item => item.TargetId))
            .Where(id => id is not null && enemies.ContainsKey(id)).Select(id => id!).ToHashSet(StringComparer.Ordinal);
        HashSet<string> involved = events.SelectMany(item => new[] { item.ActorId, item.TargetId }).Where(id => id is not null && enemies.ContainsKey(id)).Select(id => id!).ToHashSet(StringComparer.Ordinal);
        int[] encountered = enemies.Values.Where(enemy => involved.Contains(enemy.Id) || defeated.Contains(enemy.Id) || enemy.IsActive && !enemy.Hidden).Select(enemy => enemy.ModelId).Distinct().Order().ToArray();
        int[] scanned = scanKnowledge.Observations.Where(observation => observation.Observer == BattleObserverSide.Party && enemies.ContainsKey(observation.TargetId)).Select(observation => enemies[observation.TargetId].ModelId).Distinct().Order().ToArray();
        int[] mugged = enemies.Values.Where(enemy => (enemy.NativeCombatantFlags & NativeEnemyStolenFlag) != 0 && (InitialCombatantFlags(enemy) & NativeEnemyStolenFlag) == 0).Select(enemy => enemy.ModelId).Distinct().Order().ToArray();
        BestiaryDraw[] draws = events.Where(item => item is { Kind: "Draw", DrawnMagicId: not null, ActorId: not null, TargetId: not null } && party.Contains(item.ActorId!) && enemies.ContainsKey(item.TargetId!))
            .Select(item => new BestiaryDraw(enemies[item.TargetId!].ModelId, item.DrawnMagicId!.Value)).Distinct().OrderBy(draw => draw.ModelId).ThenBy(draw => draw.MagicId).ToArray();
        return new()
        {
            Encountered = [.. encountered],
            Scanned = [.. scanned],
            Defeated = [.. defeated.Select(id => enemies[id].ModelId).Order()],
            Mugged = [.. mugged],
            Draws = [.. draws]
        };
    }

    private static uint InitialCombatantFlags(BattleCombatant actor) => actor.SourceDefinition.NativeCombatantFlags | (actor.SourceDefinition.NativeTemplate?.NativeCombatantFlags ?? 0);
}
