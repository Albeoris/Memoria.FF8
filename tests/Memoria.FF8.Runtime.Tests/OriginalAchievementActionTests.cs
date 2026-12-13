using System.Text.Json;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;
using static Memoria.FF8.Runtime.Tests.NativePlayerDrawTests;

namespace Memoria.FF8.Runtime.Tests;

public sealed class OriginalAchievementActionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void StockReceiptSurvivesRestoreWithoutBeingPreparedAgain(int initialStock)
    {
        BattleSession battle = Create(initialStock);
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        Assert.Empty(battle.Capture().OriginalStockDrawOperations!);
        StepDraw(battle);
        BattleSnapshot prepared = battle.Capture();
        BattleOriginalStockDrawOperation receipt = Assert.Single(prepared.OriginalStockDrawOperations!);
        Assert.Equal(1, receipt.Ordinal);
        Assert.InRange(receipt.Result.Quantity, (byte)1, (byte)9);
        Assert.Equal(initialStock == 100 ? 0 : receipt.Result.Quantity, receipt.Result.Added);
        BattleSession restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 25; frame++)
        {
            StepDraw(restored);
        }
        Assert.Equal(receipt, Assert.Single(restored.Capture().OriginalStockDrawOperations!));
    }

    [Fact]
    public void DrawCastDoesNotProduceAStockOperation()
    {
        BattleSession battle = Create(0);
        battle.QueueAction("party", "source", BattleAbility.Draw, 1, true, drawCastTargetId: "source");
        StepDraw(battle);
        Assert.Empty(battle.Capture().OriginalStockDrawOperations!);
    }

    [Fact]
    public void MissingLegacyLedgerDoesNotReconstructInventoryHistory()
    {
        BattleSession battle = Create(100);
        BattleSnapshot legacy = battle.CaptureForContinuation() with { OriginalStockDrawOperations = null };
        BattleSession restored = RestoreHosted(legacy);
        Assert.Empty(restored.Capture().OriginalStockDrawOperations!);
        restored.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(restored);
        Assert.Equal(1, Assert.Single(restored.Capture().OriginalStockDrawOperations!).Ordinal);
    }

    [Fact]
    public void RestoreRejectsNoncontiguousOperationsAndInvalidCombatantOwners()
    {
        BattleSnapshot snapshot = Create(0).Capture();
        BattleOriginalStockDrawOperation operation = new(1, "party", "source", new(1, 4, 4, false));
        foreach (BattleOriginalStockDrawOperation invalid in new[] { operation with { Ordinal = 2 }, operation with { ActorId = "source" }, operation with { SourceId = "party" }, operation with { Result = new(1, 4, 5, false) } })
        {
            Assert.Throws<InvalidDataException>(() => BattleSession.Restore(snapshot with { OriginalStockDrawOperations = [invalid] }));
        }
    }

    [Fact]
    public void AcceptedActionKeepsCapturedOwnerAndRequiresMatchingReceipt()
    {
        AchievementOwner owner = new("test", "original", "first", "profile");
        GameSession session = new(new GameState());
        session.CaptureAchievementOwner = () => owner;
        session.AcceptOriginalAchievementAction(OriginalAchievementActionKind.FinishGame, "finish", "movie", 6999);
        OriginalAchievementActionEvent fact = Assert.Single(session.State.PendingOriginalAchievementActions);
        owner = owner with { User = "second" };
        session.AcceptOriginalAchievementAction(OriginalAchievementActionKind.FinishGame, "finish", "movie", 6999);
        Assert.Equal("first", Assert.Single(session.State.PendingOriginalAchievementActions).Owner!.User);
        Assert.Throws<InvalidDataException>(() => session.AcceptOriginalAchievementAction(OriginalAchievementActionKind.FinishGame, "finish", "movie", 7000));
        Assert.Single(session.State.PendingOriginalAchievementActions);
        session.AcknowledgeOriginalAchievementActions([fact with { Owner = owner }]);
        Assert.Single(session.State.PendingOriginalAchievementActions);
        session.AcknowledgeOriginalAchievementActions([fact]);
        Assert.Empty(session.State.PendingOriginalAchievementActions);
    }

    [Fact]
    public void LivePublicationStagesEachStockOperationOnceAndKeepsCursorAfterAcknowledgment()
    {
        BattleSession battle = Create(100);
        GameSession session = CreateDrawGame(battle);
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        session.SetLiveBattle(battle);
        OriginalAchievementActionEvent fact = Assert.Single(session.State.PendingOriginalAchievementActions);
        Assert.Equal(OriginalAchievementActionKind.StockDraw, fact.Kind);
        Assert.True(fact.StockDraw!.Quantity > 0);
        Assert.Equal(0, fact.StockDraw.Added);
        session.SetLiveBattle(battle);
        Assert.Single(session.State.PendingOriginalAchievementActions);
        session.AcknowledgeOriginalAchievementActions([fact]);
        for (int callback = 0; callback < 25 && battle.ActiveAction is not null; callback++)
        {
            StepDraw(battle);
        }
        Assert.Null(battle.ActiveAction);
        session.SetLiveBattle(battle);
        GameState checkpoint = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State with { Battle = battle.Capture() }))!;
        GameSession restored = new(checkpoint);
        restored.SetBattle(checkpoint.Battle);
        Assert.Empty(restored.State.PendingOriginalAchievementActions);
        Assert.Equal(1, restored.State.OriginalAchievementDrawCursor!.Operations);
        Assert.Throws<InvalidDataException>(() => restored.SetBattle(Create(100).Capture()));
        Assert.Equal(1, restored.State.OriginalAchievementDrawCursor.Operations);
    }

    [Fact]
    public void RestoredDrawCursorChecksTheEntirePrefixBeforeAcceptingNewReceipts()
    {
        BattleSession battle = Create(100);
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        for (int callback = 0; callback < 25 && battle.ActiveAction is not null; callback++)
        {
            StepDraw(battle);
        }
        Assert.Null(battle.ActiveAction);
        BattleSnapshot snapshot = battle.Capture();
        BattleOriginalStockDrawOperation first = Assert.Single(snapshot.OriginalStockDrawOperations!);
        BattleOriginalStockDrawOperation second = first with { Ordinal = 2 };
        GameSession session = CreateDrawGame(battle);
        session.SetBattle(snapshot with { OriginalStockDrawOperations = [first, second] });
        OriginalAchievementActionEvent receipt = Assert.Single(session.State.PendingOriginalAchievementActions);
        session.AcknowledgeOriginalAchievementActions([receipt]);
        GameSession restored = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        BattleOriginalStockDrawOperation changed = first with { Result = first.Result with { Quantity = first.Result.Quantity == 1 ? (byte)2 : (byte)1 } };
        BattleOriginalStockDrawOperation third = first with { Ordinal = 3 };
        Assert.Throws<InvalidDataException>(() => restored.SetBattle(snapshot with { OriginalStockDrawOperations = [changed, second, third] }));
        Assert.Empty(restored.State.PendingOriginalAchievementActions);
        restored.SetBattle(snapshot with { OriginalStockDrawOperations = [first, second, third] });
        Assert.Equal(3, restored.State.OriginalAchievementDrawCursor!.Operations);
        Assert.Single(restored.State.PendingOriginalAchievementActions);
    }

    [Fact]
    public void LegacyAcceptedBattleSeedsCursorWithoutHistoricalActionBackfill()
    {
        BattleSession battle = Create(0);
        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        GameSession session = CreateDrawGame(battle);
        session.SetLiveBattle(battle);
        Assert.Empty(session.State.PendingOriginalAchievementActions);
        Assert.Equal(1, session.State.OriginalAchievementDrawCursor!.Operations);
    }

    [Fact]
    public void ReexecutedStockDrawUsesNewLiveBranchAfterReplacingPendingFacts()
    {
        BattleSession battle = Create(0);
        GameSession session = CreateDrawGame(battle);
        session.SetLiveBattle(battle);
        BattleSnapshot continuation = battle.CaptureForContinuation();
        GameState beforeDraw = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State with { Battle = battle.Capture() }))!;

        battle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(battle);
        session.SetLiveBattle(battle);
        OriginalAchievementActionEvent first = Assert.Single(session.State.PendingOriginalAchievementActions);

        session.Restore(beforeDraw);
        Assert.Empty(session.State.PendingOriginalAchievementActions);
        BattleSession rewound = RestoreHosted(continuation);
        rewound.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(rewound);
        session.SetLiveBattle(rewound);
        OriginalAchievementActionEvent second = Assert.Single(session.State.PendingOriginalAchievementActions);
        Assert.Equal(first.EventId, second.EventId);
        Assert.NotEqual(first.ContextId, second.ContextId);
        Assert.Equal(first.StockDraw, second.StockDraw);
        session.SetLiveBattle(rewound);
        Assert.Equal(second, Assert.Single(session.State.PendingOriginalAchievementActions));

        GameSession cold = new(beforeDraw);
        BattleSession coldBattle = RestoreHosted(continuation);
        coldBattle.QueueAction("party", "source", BattleAbility.Draw, 1);
        StepDraw(coldBattle);
        cold.SetLiveBattle(coldBattle);
        OriginalAchievementActionEvent third = Assert.Single(cold.State.PendingOriginalAchievementActions);
        Assert.Equal(first.EventId, third.EventId);
        Assert.NotEqual(first.ContextId, third.ContextId);
        Assert.NotEqual(second.ContextId, third.ContextId);
        Assert.Equal(first.StockDraw, third.StockDraw);
    }

    private static BattleEncounterOccurrence Encounter() => new("stock-encounter", 1, new string('a', 64), SceneKind.Field, 74, 0, new string('b', 64), null);

    private static GameSession CreateDrawGame(BattleSession battle)
    {
        return new(new GameState
        {
            Scene = SceneKind.Field,
            FieldId = 74,
            PendingBattleEncounter = Encounter(),
            Battle = battle.Capture(),
            GlobalSoundProcess = battle.NativeGlobalSoundProcess,
            GameplayPreferences = new() { DrawOncePerSpell = true }
        });
    }

    [Theory]
    [InlineData(9999, true, true, true)]
    [InlineData(9977, true, true, false)]
    [InlineData(9999, false, true, false)]
    [InlineData(9999, true, false, false)]
    public void MaximumHpRequiresAnActiveNativePlayableStatisticOwner(int maximumHp, bool active, bool native, bool expected)
    {
        BattleSession battle = NativeMaximumHpBattle(maximumHp, active, native);
        GameSession session = new(new GameState { Scene = SceneKind.Field, FieldId = 74, PendingBattleEncounter = Encounter() });
        session.SetLiveBattle(battle);
        Assert.Equal(expected ? 1 : 0, session.State.PendingOriginalAchievementActions.Count(fact => fact.Kind == OriginalAchievementActionKind.MaximumHitPoints));
        session.SetLiveBattle(battle);
        Assert.Equal(expected ? 1 : 0, session.State.PendingOriginalAchievementActions.Count(fact => fact.Kind == OriginalAchievementActionKind.MaximumHitPoints));
    }

    [Fact]
    public void MaximumHpExplicitSnapshotOperandIsValidatedWhileMissingLegacyOperandRemainsUnknown()
    {
        BattleSnapshot snapshot = NativeMaximumHpBattle(9999, true, true).Capture();
        BattleCombatantSnapshot actor = snapshot.Combatants[0];
        Assert.Equal(9999, actor.NativeParticipant!.MaximumHitPoints);
        BattleCombatantSnapshot[] altered = snapshot.Combatants.ToArray();
        altered[0] = actor with { NativeParticipant = actor.NativeParticipant with { MaximumHitPoints = 9977 } };
        Assert.Throws<InvalidDataException>(() => BattleSession.Restore(snapshot with { Combatants = altered }));
        altered[0] = actor with { NativeParticipant = actor.NativeParticipant with { MaximumHitPoints = null } };
        Assert.Equal(9999, BattleSession.Restore(snapshot with { Combatants = altered }).Combatants[0].MaximumHp);
    }

    private static BattleSession NativeMaximumHpBattle(int maximumHp, bool active, bool native)
    {
        byte[] character = new byte[36];
        for (int offset = 12; offset < 36; offset += 4)
        {
            character[offset + 1] = 1;
            character[offset + 2] = 40;
            character[offset + 3] = 1;
        }
        ImmutableArray<ImmutableArray<byte>> spells = Enumerable.Range(0, 57).Select(_ => new byte[60].ToImmutableArray()).ToImmutableArray();
        ImmutableArray<ImmutableArray<byte>> passives = Enumerable.Range(0, 19).Select(_ => new byte[8].ToImmutableArray()).ToImmutableArray();
        NativeStatCurve curve = new(100, 0, 0, 255, 0);
        NativeStatModifier modifier = new(0, 9, 0);
        NativeStatDefinitions definitions = new(Enumerable.Repeat(curve, 11).ToImmutableArray(), new byte[57].ToImmutableArray(), Enumerable.Repeat(modifier, 19).ToImmutableArray(), Enumerable.Repeat(curve, 16).ToImmutableArray(), Enumerable.Repeat(modifier, 9).ToImmutableArray());
        BattleNativePlayerStatRules rules = new(0, 1, character.ToImmutableArray(), new byte[12].ToImmutableArray(), spells, passives, new byte[20].ToImmutableArray(), 0, definitions) { NativeStatusPassiveFlags = 0 };
        BattleSession battle = new(new BattleDefinition
        {
            EncounterId = 1,
            Combatants =
            [
                new() { Id = "party", Name = "Caster", IsPlayer = true, MagicRecordId = 0, MaximumHp = maximumHp, CurrentHp = 100, NativePlayerStatRules = native ? rules : null, NativeGrowth = new(checked((ushort)maximumHp), new byte[6].ToImmutableArray()) },
                new() { Id = "source", Name = "Source", MaximumHp = 100, CurrentHp = 100 }
            ]
        }, BattleAtbMode.TurnBased);
        battle.Combatants[0].ReprojectNativePlayerStatistics();
        battle.Combatants[0].IsActive = active;
        return battle;
    }
}
