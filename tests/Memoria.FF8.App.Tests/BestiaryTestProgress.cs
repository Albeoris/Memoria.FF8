using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

/// <summary>
/// Builds a playthrough's Bestiary for menu tests the way a save holds it: the Bestiary record, the native Scan flags
/// and the granted-drop history. The menu reads the same projection the game does.
/// </summary>
internal sealed class BestiaryTestProgress
{
    private BestiaryRecord record = new();
    private NativeScannedModels scans = NativeScannedModels.FromNativeWords([0, 0, 0, 0, 0, 0, 0, 0]);
    private BattleDropHistory drops = new();

    public BestiaryProfile Profile => BestiaryProfile.Project(record, scans, drops);

    public BestiaryEnemyProgress? Find(int model) => Profile.Find(model);

    public void Record(Facts facts)
    {
        record = record.Record(new()
        {
            Encountered = facts.Encountered,
            Defeated = facts.Defeated,
            Mugged = facts.Mugged,
            Carded = facts.Carded,
            Draws = facts.Draws,
            Steals = facts.Steals,
            Devours = facts.Devours
        });
        foreach (int model in facts.Scanned)
        {
            scans = scans.Add(model);
        }
        drops = drops.Record(facts.Drops.Select(drop => new BattleGrantedDrop(drop.ModelId, drop.ItemId)));
    }

    internal sealed record Facts
    {
        public ImmutableArray<int> Encountered { get; init; } = [];
        public ImmutableArray<int> Scanned { get; init; } = [];
        public ImmutableArray<int> Defeated { get; init; } = [];
        public ImmutableArray<int> Mugged { get; init; } = [];
        public ImmutableArray<int> Carded { get; init; } = [];
        public ImmutableArray<BestiaryDraw> Draws { get; init; } = [];
        public ImmutableArray<BestiaryItem> Drops { get; init; } = [];
        public ImmutableArray<BestiaryItem> Steals { get; init; } = [];
        public ImmutableArray<BestiaryDevour> Devours { get; init; } = [];
    }
}
