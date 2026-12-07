using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeMovementProgressTests
{
    [Fact]
    public void Foreign_Combine_presence_trains_the_single_canonical_counter_and_empty_assignment_disables_native_owner()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeLimitProgress original = Limits(2);
        NativeMovementProgressResult borrowed = NativeMovementProgress.Sample(Memory(angelo: 591), vitals, original, [0, 1, 255], Flags(), 1, combineInParty: true);
        NativeMovementProgressResult removed = NativeMovementProgress.Sample(Memory(angelo: 591), vitals, original, [4, 255, 255], Flags(), 1, combineInParty: false);

        Assert.Equal(1, borrowed.Limits!.TrainingCounters[3]);
        Assert.Equal(2, original.TrainingCounters[3]);
        Assert.Equal(original, removed.Limits);
        Assert.False(borrowed.LearnedAngelo);
    }

    private static NativeSavedBattleFlags Flags(byte value = 0) => new(NativeInputConfiguration.OriginalInitHash, value);
    private static NativeEventMemory Memory(uint total = 0, uint recovery = 0, uint angelo = 0) => NativeEventMemory.FromDWords(new Dictionary<int, int> { [4] = unchecked((int)total), [12] = unchecked((int)recovery), [244] = unchecked((int)angelo) });
    private static uint Read(NativeEventMemory memory, int address) => unchecked((uint)memory.Read(address, 4).RequireExact());
    private static NativeLimitProgress Limits(byte remaining = 0) => new(new string('0', 64), 0, 0, 0, 3, ImmutableArray.CreateRange(new byte[] { 0, 0, 0, remaining, 0, 0, 0, 0 }));

    [Fact]
    public void CountersWrapBeforeUnsignedThresholdsAndDiscardThresholdExcess()
    {
        NativeMovementProgressResult wrapped = NativeMovementProgress.Sample(Memory(uint.MaxValue - 1, uint.MaxValue - 1, uint.MaxValue - 1), null, null, null, null, 3);
        Assert.Equal(1u, Read(wrapped.Memory, 4));
        Assert.Equal(1u, Read(wrapped.Memory, 12));
        Assert.Equal(1u, Read(wrapped.Memory, 244));
        NativeMovementProgressResult threshold = NativeMovementProgress.Sample(Memory(0, 7), MagicSystemFixture.Create(), null, null, null, 5);
        Assert.Equal(5u, Read(threshold.Memory, 4));
        Assert.Equal(0u, Read(threshold.Memory, 12));
        Assert.Equal(5u, Read(threshold.Memory, 244));
    }

    [Fact]
    public void FieldCountersBatchPreservesTypedOverlapsAndThePreviousSnapshot()
    {
        NativeEventMemory before = NativeEventMemory.Empty.Write(2, 4, 0x000500A1).Write(7, 4, 0x02005500).Write(11, 4, 0x000004B3).Write(243, 4, 0x000010C4);
        string previousSnapshot = JsonSerializer.Serialize(before);
        NativeEventMemory sequential = before.Write(4, 4, 8).Write(12, 4, 7).Write(244, 4, 19);

        NativeMovementProgressResult result = NativeMovementProgress.Sample(before, null, null, null, null, 3);

        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(sequential), JsonSerializer.SerializeToElement(result.Memory)));
        Assert.Equal(previousSnapshot, JsonSerializer.Serialize(before));
        Assert.Same(before, NativeMovementProgress.Sample(before, null, null, null, null, 0).Memory);
    }

    [Fact]
    public void FieldOwnersReuseUnchangedDataAndDetachAcceptedExternalChanges()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeEconomy economy = new()
        {
            Version = 1,
            Rule = NativeEconomy.InitializationRule,
            InitOutSha256 = vitals.InitOutSha256,
            Items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray(),
            Gil = 100,
            EventBankGil72 = 100,
            PastGil = 20,
            EventBankPastGil76 = 20
        };
        NativeWorldControlState controls = NativeWorldControlState.CreateNewGame();
        GameSession session = new(new GameState
        {
            Scene = SceneKind.Field,
            FieldId = 74,
            WorldControls = controls,
            CharacterVitals = vitals,
            Economy = economy,
            EventMemory = Memory(),
            EventRandom = NativeEventRandomState.FromColdProcess(),
            LimitProgress = Limits(),
            SeeD = NativeSeeDState.CreateNewGame()
        });
        IEventServices field = session;
        GameState before = session.PrepareSnapshot();
        string frozenBefore = JsonSerializer.Serialize(before);
        NativeMovementProgressResult idle = NativeMovementProgress.Sample(before.EventMemory, before.CharacterVitals, before.LimitProgress, null, null, 0);
        NativeEventRandomState firstDraw = before.EventRandom!.Draw(out _);
        field.CommitNativeFieldCallbackOwners(idle, controls, salaryPaid: false, economy: before.Economy!.CopyGilToEventBank(), eventRandom: firstDraw);

        Assert.Same(before.CharacterVitals, session.CharacterVitals);
        Assert.Same(before.Economy, session.Economy);
        Assert.Same(before.EventMemory, session.EventMemory);
        Assert.Equal(firstDraw, session.EventRandom);

        GameState idleState = session.State;
        NativeCharacterVitals healed = idleState.CharacterVitals!.DeepCopy();
        healed.Records[0] = healed.Records[0] with { HitPoints = new(11, 11) };
        NativeEconomy paid = idleState.Economy!.DeepCopy().AddGil(500, past: false);
        NativeSeeDState nextSeeD = idleState.SeeD! with { RankPoints = 490 };
        NativeEventRandomState secondDraw = firstDraw.Draw(out _);
        NativeMovementProgressResult walking = NativeMovementProgress.Sample(idleState.EventMemory, healed, idleState.LimitProgress, null, null, 3);
        Assert.Throws<InvalidDataException>(() => field.CommitNativeFieldCallbackOwners(walking with { Memory = walking.Memory.Write(72, 4, 7) }, controls, salaryPaid: true, seeD: nextSeeD, economy: paid, eventRandom: secondDraw));
        Assert.Same(idleState, session.State);
        Assert.Empty(session.State.PendingOriginalAchievementActions);

        field.CommitNativeFieldCallbackOwners(walking, controls, salaryPaid: true, seeD: nextSeeD, economy: paid, eventRandom: secondDraw);
        healed.Records[0].StatBonuses[0] = 255;
        paid.Items[0] = new(99, 3);

        Assert.Equal(new NativeHpWord(11, 11), session.CharacterVitals!.Records[0].HitPoints);
        Assert.Equal(0, session.CharacterVitals.Records[0].StatBonuses[0]);
        Assert.Equal(new NativeItemStock(0, 0), session.Economy!.Items[0]);
        Assert.Equal(600u, session.Economy.Gil);
        Assert.Equal(600u, session.Economy.EventBankGil72);
        Assert.Equal(nextSeeD, session.SeeD);
        Assert.Equal(secondDraw, session.EventRandom);
        Assert.Equal(3u, Read(session.EventMemory, 4));
        Assert.Equal(OriginalAchievementActionKind.FirstSalary, Assert.Single(session.State.PendingOriginalAchievementActions).Kind);
        Assert.Equal(frozenBefore, JsonSerializer.Serialize(before));

        GameState prior = session.State;
        session.SetNativeMovementOwners(new(prior.EventMemory, prior.CharacterVitals, prior.LimitProgress, false), controls, economy: prior.Economy);
        prior.CharacterVitals!.Records[0].StatBonuses[0] = 128;
        prior.Economy!.Items[0] = new(36, 2);
        Assert.Equal(0, session.CharacterVitals.Records[0].StatBonuses[0]);
        Assert.Equal(new NativeItemStock(0, 0), session.Economy.Items[0]);
    }

    [Fact]
    public void FieldCallbackUsesTheExistingMovementOverrideForOtherEventServices()
    {
        MovementService service = new();
        IEventServices field = service;
        NativeMovementProgressResult progress = new(Memory(), null, null, false);

        field.CommitNativeFieldCallbackOwners(progress, NativeWorldControlState.CreateNewGame(), salaryPaid: true);

        Assert.Same(progress, service.Progress);
        Assert.True(service.SalaryRecorded);
    }

    private sealed class MovementService : IEventServices
    {
        public NativeMovementProgressResult? Progress { get; private set; }
        public bool SalaryRecorded { get; private set; }
        public bool IsMoviePlaying => false;

        public void SetNativeMovementOwners(NativeMovementProgressResult progress, NativeWorldControlState controls, NativeSeeDState? seeD = null, NativeEconomy? economy = null, NativeGlobalSoundProcess? globalSoundProcess = null, NativeSalaryPresentation? salaryPresentation = null, NativeEventRandomState? eventRandom = null)
        {
            Progress = progress;
        }

        public void RecordOriginalSalaryPayment()
        {
            Assert.NotNull(Progress);
            SalaryRecorded = true;
        }

        public void RequestMovie(int index)
        {
        }

        public void RequestField(int fieldId, int entryPoint)
        {
        }

        public void ShowDialog(string text)
        {
        }
    }

    [Fact]
    public void RecoveryUsesEquippedStatusBit17AndPhysicalCombatRows()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals = vitals with { CombatParty = [2, 1, 255], Definitions = vitals.Definitions with { CharacterStatusPassiveFlags = ImmutableArray.CreateRange(new uint[] { 0x20000, 1 }.Concat(new uint[18])) } };
        vitals.Records[2] = vitals.Records[2] with { HitPoints = new(5, 6), Junction = vitals.Records[2].Junction with { Abilities = 58 } };
        vitals.Records[1] = vitals.Records[1] with { HitPoints = new(5, 5), Junction = vitals.Records[1].Junction with { Abilities = 59 } };
        vitals.Records[0] = vitals.Records[0] with { HitPoints = new(5, 5), Junction = vitals.Records[0].Junction with { Abilities = 58 } };
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { HitPoints = 5, MaximumHitPoints = 10 };
        vitals.GuardianForces[1] = vitals.GuardianForces[1] with { HitPoints = 0, MaximumHitPoints = 10 };
        vitals.GuardianForces[2] = vitals.GuardianForces[2] with { HitPoints = 5, Flags = 0, MaximumHitPoints = 10 };
        NativeCharacterVitals recovered = NativeMovementProgress.Sample(Memory(recovery: 7), vitals, null, null, null, 1).Vitals!;
        Assert.Equal(new NativeHpWord(6, 7), recovered.Records[2].HitPoints);
        Assert.Equal(new NativeHpWord(5, 5), recovered.Records[1].HitPoints);
        Assert.Equal(new NativeHpWord(5, 5), recovered.Records[0].HitPoints);
        NativeCharacterVitals limited = vitals with { Definitions = vitals.Definitions with { SuppressGuardianWalkingRecovery = true } };
        NativeCharacterVitals noGuardianRecovery = NativeMovementProgress.Sample(Memory(recovery: 7), limited, null, null, null, 1).Vitals!;
        Assert.Equal(vitals.GuardianForces[0].HitPoints, noGuardianRecovery.GuardianForces[0].HitPoints);
        Assert.Equal(recovered.Records[2].HitPoints, noGuardianRecovery.Records[2].HitPoints);
        Assert.Equal(6, recovered.GuardianForces[0].HitPoints);
        Assert.Equal(0, recovered.GuardianForces[1].HitPoints);
        Assert.Equal(5, recovered.GuardianForces[2].HitPoints);
        Assert.Equal(new NativeHpWord(5, 6), vitals.Records[2].HitPoints);
    }

    [Fact]
    public void DeadAndFullCharactersDoNotRecover()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals.Records[0] = vitals.Records[0] with { HitPoints = new(0, 0), Junction = vitals.Records[0].Junction with { Abilities = 58 } };
        vitals.Records[1] = vitals.Records[1] with { HitPoints = new(10, 10), Junction = vitals.Records[1].Junction with { Abilities = 58 } };
        NativeCharacterVitals recovered = NativeMovementProgress.Sample(Memory(recovery: 8), vitals, null, null, null, 0).Vitals!;
        Assert.Same(vitals, recovered);
    }

    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(true, 0, 594)]
    [InlineData(false, 16, 594)]
    public void AngeloGatesProcessingButNeverAccumulation(bool dream, byte flags, uint expected)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create() with { DreamEnabled = dream };
        NativeMovementProgressResult sampled = NativeMovementProgress.Sample(Memory(angelo: 591), vitals, Limits(), [0, 255, 255], Flags(flags), 3);
        Assert.Equal(expected, Read(sampled.Memory, 244));
        Assert.False(sampled.LearnedAngelo);
    }

    [Fact]
    public void AngeloDecrementsThenLearnsOnTheNextThresholdUsingFieldIdentity()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeMovementProgressResult decremented = NativeMovementProgress.Sample(Memory(angelo: 591), vitals, Limits(1), [4, 255, 255], Flags(), 1);
        Assert.Equal(0, decremented.Limits!.TrainingCounters[3]);
        Assert.Equal(0, decremented.Limits.AngeloFlags);
        Assert.False(decremented.LearnedAngelo);
        NativeMovementProgressResult learned = NativeMovementProgress.Sample(Memory(angelo: 592), vitals, decremented.Limits, [4, 255, 255], Flags(), 0);
        Assert.Equal(8, learned.Limits!.AngeloFlags);
        Assert.True(learned.LearnedAngelo);
        Assert.False(NativeMovementProgress.Sample(Memory(angelo: 592), vitals, learned.Limits, [4, 255, 255], Flags(), 0).LearnedAngelo);
        Assert.Equal(0, NativeMovementProgress.Sample(Memory(angelo: 592), vitals, Limits(), [0, 255, 255], Flags(), 0).Limits!.AngeloFlags);
    }

    [Fact]
    public void UnknownRequiredOwnersRefuseWithoutMutatingInput()
    {
        NativeEventMemory memory = Memory(angelo: 591);
        Assert.Throws<NotSupportedException>(() => NativeMovementProgress.Sample(memory, MagicSystemFixture.Create(), Limits(), [4, 255, 255], null, 1));
        Assert.Equal(591u, Read(memory, 244));
        Assert.Throws<NotSupportedException>(() => NativeMovementProgress.Sample(Memory(angelo: 592), MagicSystemFixture.Create(), Limits() with { TrainingSelection = 8 }, [4, 255, 255], Flags(), 0));
    }

    [Fact]
    public void WorldTransactionRetainsProgressAcrossCallbacksAndColdSnapshots()
    {
        GameState initial = new() { Scene = SceneKind.WorldMap, World = new(), EventMemory = Memory(recovery: 7), CharacterVitals = MagicSystemFixture.Create(), LimitProgress = Limits(), SavedBattleFlags = Flags(), OriginalSave = null };
        NativeWorldSalaryState batch = NativeWorldSalaryState.Begin(initial).PrepareMovementProgress(3).PrepareMovementProgress(3);
        GameState result = batch.ApplyTo(initial, initial.World);
        Assert.Equal(6u, Read(result.EventMemory, 4));
        Assert.Equal(3u, Read(result.EventMemory, 12));
        GameState restored = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(result))!;
        Assert.Equal(Read(result.EventMemory, 244), Read(restored.EventMemory, 244));
        Assert.Equal(JsonSerializer.Serialize(result.LimitProgress), JsonSerializer.Serialize(restored.LimitProgress));
    }
}
