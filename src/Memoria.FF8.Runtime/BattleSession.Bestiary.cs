using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private const uint NativeEnemyStolenFlag = 0x800;
    // Eject: set when Card, Devour or an Eject status removes an enemy; an enemy that runs away does not get it.
    private const uint NativeEjectedStatus = 0x10000;
    // Enemies that only talk and leave (the Garden Faculty, c0m069): meeting one counts as taking it out.
    private static readonly int[] EncounterIsDefeatModels = [69];

    /// <summary>
    /// Reads what this battle revealed for the Bestiary from facts the session already keeps across turn advances and
    /// snapshots: the event log, accepted defeats and each enemy's stolen flag. The battle result carries it to
    /// <see cref="GameSession.CommitBattleResult"/>, which applies it once; Scans and drops reach the save through
    /// their own native owners.
    /// </summary>
    public BestiaryBattleObservation ObserveBestiary()
    {
        Dictionary<string, BattleCombatant> enemies = combatants.Where(actor => !actor.IsPlayer && actor.ModelId is >= 0 and <= BestiaryProfile.MaximumModelId).ToDictionary(actor => actor.Id, StringComparer.Ordinal);
        HashSet<string> party = combatants.Where(actor => actor.IsPlayer).Select(actor => actor.Id).ToHashSet(StringComparer.Ordinal);
        // A fleeing enemy leaves without a defeat fact or a Defeated event, so it is never counted here.
        HashSet<string> defeated = enemyDefeats.Select(defeat => defeat.AllocationId).Concat(events.Where(item => item.Kind == "Defeated").Select(item => item.TargetId))
            .Concat(enemies.Values.Where(enemy => (enemy.NativeStatus1 & NativeEjectedStatus) != 0).Select(enemy => enemy.Id))
            .Where(id => id is not null && enemies.ContainsKey(id)).Select(id => id!).ToHashSet(StringComparer.Ordinal);
        HashSet<string> involved = events.SelectMany(item => new[] { item.ActorId, item.TargetId }).Where(id => id is not null && enemies.ContainsKey(id)).Select(id => id!).ToHashSet(StringComparer.Ordinal);
        BattleCombatant[] met = [.. enemies.Values.Where(enemy => involved.Contains(enemy.Id) || defeated.Contains(enemy.Id) || enemy.IsActive && !enemy.Hidden)];
        int[] encountered = met.Select(enemy => enemy.ModelId).Distinct().Order().ToArray();
        defeated.UnionWith(met.Where(enemy => EncounterIsDefeatModels.Contains(enemy.ModelId)).Select(enemy => enemy.Id));
        int[] mugged = enemies.Values.Where(enemy => (enemy.NativeCombatantFlags & NativeEnemyStolenFlag) != 0 && (InitialCombatantFlags(enemy) & NativeEnemyStolenFlag) == 0).Select(enemy => enemy.ModelId).Distinct().Order().ToArray();
        int[] carded = events.Where(item => item is { Kind: "CardTransform", ActorId: not null, TargetId: not null } && party.Contains(item.ActorId!) && enemies.ContainsKey(item.TargetId!))
            .Select(item => enemies[item.TargetId!].ModelId).Distinct().Order().ToArray();
        BestiaryDraw[] draws = events.Where(item => item is { Kind: "Draw", DrawnMagicId: not null, ActorId: not null, TargetId: not null } && party.Contains(item.ActorId!) && enemies.ContainsKey(item.TargetId!))
            .Select(item => new BestiaryDraw(enemies[item.TargetId!].ModelId, item.DrawnMagicId!.Value)).Distinct().OrderBy(draw => draw.ModelId).ThenBy(draw => draw.MagicId).ToArray();
        BestiaryItem[] steals = events.Where(item => item is { Kind: "MugItem", StolenItemId: > 0 and <= BestiaryProfile.MaximumItemId, ActorId: not null, TargetId: not null } && party.Contains(item.ActorId!) && enemies.ContainsKey(item.TargetId!))
            .Select(item => new BestiaryItem(enemies[item.TargetId!].ModelId, item.StolenItemId!.Value)).Distinct().OrderBy(item => item.ModelId).ThenBy(item => item.ItemId).ToArray();
        BestiaryDevour[] devours = events.Where(item => item is { Kind: "DevourEffect", DevourEffectId: >= 0 and <= BestiaryProfile.MaximumDevourEffectId, ActorId: not null, TargetId: not null } && party.Contains(item.ActorId!) && enemies.ContainsKey(item.TargetId!))
            .Select(item => new BestiaryDevour(enemies[item.TargetId!].ModelId, item.DevourEffectId!.Value)).Distinct().OrderBy(item => item.ModelId).ThenBy(item => item.EffectId).ToArray();
        return new()
        {
            Encountered = [.. encountered],
            Defeated = [.. defeated.Select(id => enemies[id].ModelId).Order()],
            Mugged = [.. mugged],
            Carded = [.. carded],
            Draws = [.. draws],
            Steals = [.. steals],
            Devours = [.. devours]
        };
    }

    private static uint InitialCombatantFlags(BattleCombatant actor) => actor.SourceDefinition.NativeCombatantFlags | (actor.SourceDefinition.NativeTemplate?.NativeCombatantFlags ?? 0);
}
