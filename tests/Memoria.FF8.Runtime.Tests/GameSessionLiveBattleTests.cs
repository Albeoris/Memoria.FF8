using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class GameSessionLiveBattleTests
{
    [Fact]
    public void LivePublicationDefersPersistenceAndExportsRetainedMemoryAtReturn()
    {
        const uint stagingAddress = 0x1D999C0;
        const byte marker = 33;
        BattleSession battle = CreateBattle();
        battle.Tick();
        GameSession validated = GameSession.CreateColdProcess();
        GameSession live = GameSession.CreateColdProcess();

        validated.SetBattle(battle.Capture());
        live.SetLiveBattle(battle);
        NativeBattleRetainedMemory beforeReturn = live.State.NativeBattleMemory!;
        byte prior = beforeReturn.FileStaging!.ReadByte(stagingAddress);
        battle.Presentation!.NativeFileStaging!.Write(stagingAddress, [marker]);

        Assert.Null(live.State.Battle);
        Assert.True(live.HasActiveBattle);
        Assert.NotNull(live.LiveBattle);
        GameState snapshot = live.PrepareSnapshot();
        Assert.Equal(JsonSerializer.Serialize(validated.State.Battle), JsonSerializer.Serialize(snapshot.Battle));
        Assert.Equal(marker, snapshot.NativeBattleMemory!.FileStaging!.ReadByte(stagingAddress));
        Assert.Same(beforeReturn, live.State.NativeBattleMemory);
        Assert.Equal(prior, beforeReturn.FileStaging.ReadByte(stagingAddress));
        live.SetLiveBattle(null);
        Assert.Null(live.State.Battle);
        Assert.False(live.HasActiveBattle);
        Assert.Null(live.LiveBattle);
        Assert.NotNull(live.State.NativeBattleMemory);
        Assert.NotSame(beforeReturn, live.State.NativeBattleMemory);
        Assert.Equal(marker, live.State.NativeBattleMemory!.FileStaging!.ReadByte(stagingAddress));
    }

    [Fact]
    public void PublishedSnapshotRemainsIndependentOfLaterLiveCommands()
    {
        BattleSession battle = CreateBattle();
        GameSession live = GameSession.CreateColdProcess();
        live.SetLiveBattle(battle);
        BattleSnapshot published = live.PrepareSnapshot().Battle!;
        string before = JsonSerializer.Serialize(published);

        battle.SetMode(BattleAtbMode.TurnBased);

        Assert.Equal(before, JsonSerializer.Serialize(published));
        live.SetLiveBattle(battle);
        Assert.Equal(BattleOutcome.Active, published.Outcome);
        Assert.Null(live.State.Battle);
        BattleSnapshot current = live.PrepareSnapshot().Battle!;
        Assert.Equal(BattleAtbMode.TurnBased, current.Mode);
        Assert.Equal(BattleAtbMode.Normal, published.Mode);
        Assert.NotSame(published.Definition.Combatants, current.Definition.Combatants);
    }

    [Fact]
    public void LiveObservationRepublishesSameCallbackCommandsAndDetachesExternalArrays()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Stock(MagicSystemFixture.Create(), 0, 1, 5);
        BattleSession battle = CreateBattle(vitals, NativeCardInventory.CreateNewGame(), NativeExamTimerState.FromReachedSet(600));
        GameSession session = GameSession.CreateColdProcess();
        session.SetLiveBattle(battle);
        long? before = battle.NativeHostCallbacks;

        Assert.Equal(3, battle.Combatants[0].AddMagic(1, 3));
        battle.SetMode(BattleAtbMode.TurnBased);
        BattleLiveObservation previous = session.LiveBattle!;
        Assert.Equal(5, previous.Vitals!.GetMagicCount(0, 1));
        previous.Vitals.Records[0].MagicInventory[0] = new(1, 2);
        byte originalCard = previous.Cards!.Cards[0];
        previous.Cards.Cards[0] = (byte)(originalCard ^ 1);
        previous.Timer!.Alternatives[0] = previous.Timer.Alternatives[0] with { Remaining = 2 };
        Assert.Same(previous, session.LiveBattle);
        Assert.Equal(600, session.ExamTimer!.RequireRemaining());
        Assert.Equal(8, battle.MagicVitals!.GetMagicCount(0, 1));
        Assert.Equal(originalCard, battle.ObserveLiveState().Cards!.Cards[0]);

        session.SetLiveBattle(battle);
        BattleLiveObservation current = session.LiveBattle!;
        Assert.Equal(before, battle.NativeHostCallbacks);
        Assert.NotSame(previous, current);
        Assert.True(previous.Items.Equals(current.Items));
        Assert.True(previous.MaximumHitPoints.Equals(current.MaximumHitPoints));
        Assert.Equal(8, current.Vitals!.GetMagicCount(0, 1));
        Assert.Equal(2, previous.Vitals.GetMagicCount(0, 1));
        Assert.Equal(originalCard, current.Cards!.Cards[0]);
        Assert.Equal(600, current.Timer!.RequireRemaining());
        Assert.Equal(BattleAtbMode.TurnBased, session.PrepareSnapshot().Battle!.Mode);
    }

    [Fact]
    public void LivePublicationReusesOnlyUnchangedRowsAndLeavesSnapshotsIndependent()
    {
        BattleSession battle = CreateBattle(guardianForces: [new(1, 100, 100)]);
        GameSession session = GameSession.CreateColdProcess();
        session.SetLiveBattle(battle);
        BattleLiveObservation previous = session.LiveBattle!;
        session.SetLiveBattle(battle);
        BattleLiveObservation current = session.LiveBattle!;
        Assert.NotSame(previous, current);
        Assert.True(previous.Items.Equals(current.Items));
        Assert.True(previous.MaximumHitPoints.Equals(current.MaximumHitPoints));
        Assert.True(previous.GuardianForces.Equals(current.GuardianForces));

        NativeItemStock[] saved = session.PrepareSnapshot().Battle!.NativeItemInventory!;
        saved[0] = new(1, 2);
        Assert.Equal(new NativeItemStock(0, 0), current.Items[0]);
        BattleLiveObservation stale = current with
        {
            Items = current.Items.SetItem(0, saved[0]),
            MaximumHitPoints = current.MaximumHitPoints.SetItem(0, current.MaximumHitPoints[0] with { Maximum = true }),
            GuardianForces = current.GuardianForces.SetItem(0, current.GuardianForces[0] with { HitPoints = 1 })
        };
        BattleLiveObservation refreshed = battle.ObserveLiveStateForPublication(stale);
        Assert.Equal(current.Items[0], refreshed.Items[0]);
        Assert.Equal(current.MaximumHitPoints[0], refreshed.MaximumHitPoints[0]);
        Assert.Equal(current.GuardianForces[0], refreshed.GuardianForces[0]);
        Assert.Equal(saved[0], stale.Items[0]);
        Assert.Equal(current.Items[0], session.PrepareSnapshot().Battle!.NativeItemInventory![0]);
    }

    [Fact]
    public void SnapshotPublicationStillRejectsInvalidExternalState()
    {
        GameSession session = GameSession.CreateColdProcess();
        BattleSnapshot invalid = CreateBattle().Capture() with { NativePartyStatusMirrors = null };

        Assert.Throws<InvalidDataException>(() => session.SetBattle(invalid));
        Assert.Null(session.State.Battle);
    }

    [Fact]
    public void DirectSnapshotPreparationCapturesAttachedBattleAndKeepsPresenceGuardsLive()
    {
        GameSession session = GameSession.CreateColdProcess();
        BattleSession battle = CreateBattle();
        session.SetLiveBattle(battle);
        using IDisposable binding = session.BindSnapshotPreparation(state => state with { FieldName = "prepared" });

        battle.Tick();
        battle.SetMode(BattleAtbMode.TurnBased);
        GameState captured = session.PrepareSnapshot();

        Assert.Equal("prepared", captured.FieldName);
        Assert.Equal(battle.Frame, captured.Battle!.Frame);
        Assert.Equal(BattleAtbMode.TurnBased, captured.Battle.Mode);
        Assert.Null(session.State.Battle);
        Assert.True(session.HasActiveBattle);
        session.CompleteSnapshotPreparation(binding);
        Assert.Equal(battle.Frame, session.State.Battle!.Frame);
        Assert.True(session.HasActiveBattle);
    }

    [Fact]
    public void FaultAbandonmentDetachesAnUncapturableLiveBattleWithoutChangingPublishedState()
    {
        GameSession session = GameSession.CreateColdProcess();
        BattleSession battle = CreateBattle();
        session.SetLiveBattle(battle);
        GameState published = session.State;
        using IDisposable binding = session.BindSnapshotPreparation(state => state);
        using NativeBattleFileStagingTransaction transaction = new(NativeBattleFileStaging.Unknown());
        NativeBattleHostedTestFixture.SetProperty(battle.Presentation!, nameof(BattlePresentationProcess.NativeFileStaging), transaction.View);
        Assert.Throws<InvalidOperationException>(() => session.PrepareSnapshot());

        session.AbandonSnapshotPreparation(binding);
        session.CompleteSnapshotPreparation(binding);

        Assert.Null(session.LiveBattle);
        Assert.False(session.HasActiveBattle);
        Assert.Same(published, session.State);
        Assert.Equal(JsonSerializer.Serialize(published), JsonSerializer.Serialize(session.PrepareSnapshot()));
    }

    [Fact]
    public void Reading_definition_copies_catalog_metadata_without_capturing_live_effect_storage()
    {
        BattleSession battle = CreateBattle();
        NativeBattleEffectMemory memory = battle.Presentation!.Memory.BeginLoad(0);
        NativeBattleHostedTestFixture.SetProperty(battle.Presentation!, nameof(BattlePresentationProcess.NativeEffectMemory), memory);
        long captures = memory.Arena!.Working.CaptureBytes;

        BattleDefinition first = battle.ReadDefinition();
        BattleDefinition second = battle.ReadDefinition();

        Assert.NotSame(first.Combatants, second.Combatants);
        Assert.NotSame(first.Combatants[0], second.Combatants[0]);
        Assert.Equal(first.Combatants[0].Id, second.Combatants[0].Id);
        Assert.Equal(captures, memory.Arena.Working.CaptureBytes);
        Assert.Null(first.NativeRetainedMemory?.EffectMemory?.Arena);
    }

    private static BattleSession CreateBattle(NativeCharacterVitals? vitals = null, NativeCardInventory? cards = null, NativeExamTimerState? timer = null, BattleGuardianForceVital[]? guardianForces = null)
    {
        BattleDefinition definition = new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeClockRules = new(10),
            NativeBattleSpeed = 2,
            StageId = 0,
            NativeStageSource = new(0, [], [], new("stage", [])) { PhysicalSource = new(1, 0, []) },
            NativeStageCameraBank = new([]),
            NativeEntryWaveFile = new(0, "entry", []),
            NativeMusicProcess = new(new(1, null, null, null, 0, null), 0, null),
            NativeGlobalSoundProcess = NativeGlobalSoundProcess.FromBufferlessColdProcess(),
            NativeGlobalRandom = new(123),
            NativeExamTimerAtEntry = timer,
            MagicVitals = vitals,
            NativeCards = cards,
            GuardianForces = guardianForces ?? [],
            Combatants =
            [
                new() { Id = "party", IsPlayer = true, Name = "Party", MaximumHp = 1000, CurrentHp = 1000, MagicRecordId = vitals is null ? null : 0 },
                new() { Id = "enemy", Name = "Enemy", MaximumHp = 1000, CurrentHp = 1000, SceneSlot = 0, Information246 = 0 }
            ]
        };
        NativeBattleGraphicsResource model = new([0, 0])
        {
            AnimationFrames = [1],
            ModelLoadSources = [new(0, false, 0, 1, "body", [])]
        };
        NativeBattleGraphicsDefinition graphics = NativeBattleHostedTestFixture.CreateGraphicsDefinition(
            new("party", 0, model) { InitialPosition = new(0, 0, 0) },
            new("enemy", 16, model) { InitialPosition = new(0, 0, 0) });
        return NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.Normal, NativeBattleHostedTestFixture.PrimitiveExecutionGraphics(graphics));
    }
}
