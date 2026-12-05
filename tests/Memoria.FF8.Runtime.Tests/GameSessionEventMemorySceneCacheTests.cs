using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class GameSessionEventMemorySceneCacheTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TimerContinuationKeepsDetachedSceneMemoryAndRejectsChangedOwnerRegistrations(int role)
    {
        GameSession session = GameSession.CreateColdProcess();
        NativeEventMemory memory = NativeEventMemory.Empty.Write(201, 1, 0);
        session.SetEventMemory(memory);
        using (JsonDocument document = JsonDocument.Parse(Snapshot(role, new { }, memory).GetRawText()))
        {
            SetSnapshot(session, role, document.RootElement);
        }
        for (int callback = 0; callback < 3; callback++)
        {
            session.SetExamTimer(session.ExamTimer!.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 1));
        }
        GameState before = session.State;
        Assert.Throws<InvalidDataException>(() => SetSnapshot(session, role, Snapshot(role, new { MusicProcess = new { } }, memory)));
        Assert.Same(before, session.State);
        Assert.Throws<InvalidDataException>(() => SetSnapshot(session, role, Snapshot(role, new { DrawPointFieldStateVersion = 2 }, memory)));
        Assert.Same(before, session.State);
        session.SetExamTimer(session.ExamTimer!.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 1));
        Assert.Equal(0, session.EventMemory.Read(201, 1).RequireExact());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void CachedCapturedMemoryIsValidatedAgainstEachNewTimerOwner(int role)
    {
        GameSession session = GameSession.CreateColdProcess();
        SetSnapshot(session, role, Snapshot(role, new { }, NativeEventMemory.Empty.Write(205, 2, 7)));
        session.SetExamTimer(session.ExamTimer!);
        GameState before = session.State;
        Assert.Throws<InvalidDataException>(() => session.SetExamTimer(session.ExamTimer!.SetRemaining(60)));
        Assert.Same(before, session.State);
        Assert.False(session.ExamTimer!.TimerMemoryActivated);
    }

    [Fact]
    public void CachedSceneProjectionStillChecksTheCurrentLiveOwnerProvider()
    {
        GameSession session = GameSession.CreateColdProcess();
        session.SetEventMemory(NativeEventMemory.Empty.Write(201, 1, 0));
        session.SetEventState(Snapshot(1, new { }, session.EventMemory));
        NativeEventSceneMemoryOwners live = NativeEventSceneMemoryOwners.None;
        session.BindEventMemorySceneOwners(() => live);
        session.SetExamTimer(session.ExamTimer!);
        live = NativeEventSceneMemoryOwners.MusicProcess;
        GameState before = session.State;
        Assert.Throws<InvalidDataException>(() => session.SetExamTimer(session.ExamTimer!));
        Assert.Same(before, session.State);
        live = NativeEventSceneMemoryOwners.None;
        session.SetExamTimer(session.ExamTimer!);
        live = (NativeEventSceneMemoryOwners)(1 << 20);
        Assert.Throws<InvalidDataException>(() => session.SetExamTimer(session.ExamTimer!));
    }

    [Fact]
    public void RepeatedTimerPublicationStillValidatesEachNewGenericMemoryAgainstTheSameOwners()
    {
        GameSession session = GameSession.CreateColdProcess();
        session.BindEventMemorySceneOwners(() => NativeEventSceneMemoryOwners.MusicProcess);
        NativeEventMemory adjacent = NativeEventMemory.Empty.Write(199, 2, 123);
        session.SetEventMemory(adjacent);
        session.SetExamTimer(session.ExamTimer!);

        GameState before = session.State;
        NativeEventMemory crossing = adjacent.Write(200, 2, 456);
        Assert.Throws<InvalidDataException>(() => session.SetEventMemory(crossing));
        Assert.Same(before, session.State);

        NativeExamTimerState advanced = before.ExamTimer!.AdvanceCallbacks(NativeTimerCallbackKind.Battle, 1);
        session.SetExamTimer(advanced);
        Assert.Same(adjacent, session.EventMemory);
        Assert.Same(advanced, session.ExamTimer);
        Assert.Equal(123, session.EventMemory.Read(199, 2).RequireExact());
        Assert.Equal(before.ExamTimer.ClockCalls + 4, session.ExamTimer!.ClockCalls);
    }

    [Fact]
    public void OwnerOnlyAndReplacedSnapshotsDoNotRetainAnEarlierSceneOwnerProjection()
    {
        GameSession session = GameSession.CreateColdProcess();
        session.SetEventState(Snapshot(1, new { MusicProcess = new { } }, NativeEventMemory.Empty));
        Assert.Throws<InvalidDataException>(() => session.SetEventMemory(NativeEventMemory.Empty.Write(201, 1, 0)));
        session.SetEventState(JsonSerializer.SerializeToElement(new { Version = 1 }));
        session.SetEventMemory(NativeEventMemory.Empty.Write(201, 1, 0));
        session.SetEventState(Snapshot(1, new { }, session.EventMemory));
        session.SetExamTimer(session.ExamTimer!);
        GameState before = session.State;
        Assert.Throws<InvalidDataException>(() => session.SetEventState(JsonSerializer.SerializeToElement(new { Scene = new { } })));
        Assert.Same(before, session.State);
        session.SetEventState(null);
        session.SetExamTimer(session.ExamTimer!);
    }

    [Fact]
    public void WorldActionCommitsReuseSavedOwnersAcrossCallbacksAndAcrossFieldReturn()
    {
        GameSession session = new(new GameState { Scene = SceneKind.WorldMap, WorldArrival = new WorldTransition(0, 0, 0), World = new WorldState(), WorldProcess = NativeWorldProcess.FromColdProcess(), ExamTimer = NativeExamTimerState.FromColdProcess() });
        NativeEventMemory memory = NativeEventMemory.Empty.Write(205, 2, 7);
        JsonElement departure = Snapshot(2, new { }, memory);
        session.SetDepartingFieldState(departure);

        for (int callback = 1; callback <= 3; callback++)
        {
            GameState before = session.State;
            NativeWorldSalaryState salary = NativeWorldSalaryState.Begin(before).Advance(null, null, null, 0, 1);
            session.CommitWorldAction(before.World! with { Frame = callback }, salary);
        }

        GameState inWorld = session.State;
        Assert.Equal(3, inWorld.World!.Frame);
        Assert.Throws<InvalidDataException>(() => session.Restore(inWorld with { ExamTimer = inWorld.ExamTimer!.SetRemaining(60) }));
        Assert.Same(inWorld, session.State);
        Assert.Equal(departure, session.State.DepartingFieldState);

        GameState inField = inWorld with { Scene = SceneKind.Field, WorldArrival = null, World = null, DepartingFieldState = null, EventState = Snapshot(1, new { MusicProcess = new { } }, NativeEventMemory.Empty) };
        session.Restore(inField);
        Assert.Throws<InvalidDataException>(() => session.SetEventMemory(NativeEventMemory.Empty.Write(201, 1, 0)));
        Assert.Same(inField, session.State);
    }

    [Fact]
    public void WorldActionRejectsADisposedBorrowedSnapshotEvenAfterAValidCommit()
    {
        using JsonDocument document = JsonDocument.Parse(Snapshot(2, new { }, NativeEventMemory.Empty).GetRawText());
        GameSession session = new(new GameState { Scene = SceneKind.WorldMap, WorldArrival = new WorldTransition(0, 0, 0), World = new WorldState(), WorldProcess = NativeWorldProcess.FromColdProcess(), DepartingFieldState = document.RootElement });
        GameState before = session.State;
        NativeWorldSalaryState salary = NativeWorldSalaryState.Begin(before).Advance(null, null, null, 0, 1);
        session.CommitWorldAction(before.World! with { Frame = 1 }, salary);
        document.Dispose();

        before = session.State;
        salary = NativeWorldSalaryState.Begin(before).Advance(null, null, null, 0, 1);
        Assert.Throws<ObjectDisposedException>(() => session.CommitWorldAction(before.World! with { Frame = 2 }, salary));
        Assert.Same(before, session.State);
    }

    private static JsonElement Snapshot(int role, object scene, NativeEventMemory memory)
    {
        return role == 0
            ? JsonSerializer.SerializeToElement(new { Version = 1, FieldId = 0, Scene = scene, EventMemory = memory })
            : JsonSerializer.SerializeToElement(new { Scene = scene, EventMemory = memory });
    }

    private static void SetSnapshot(GameSession session, int role, JsonElement snapshot)
    {
        switch (role)
        {
            case 0:
                session.SetWorldEventState(snapshot);
                break;
            case 1:
                session.SetEventState(snapshot);
                break;
            case 2:
                session.SetDepartingFieldState(snapshot);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(role));
        }
    }
}
