using System.Reflection;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayTrainSecondWagonTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void OriginalSecondWagonDigitRetainsTheParentResultContract(int expected)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        JsmProgram program = JsmProgram.Read(assets.LoadField(903).Jsm);
        EventEngine engine = Create(program, expected);
        object fiber = Fiber(program, 10, 67, 1791 + (expected - 1) * 8);
        int requests = 0;
        engine.AutoPlayCodeEntry = request =>
        {
            Assert.Equal(new AutoPlayCodeEntryRequest(AutoPlayCodePuzzle.Train, expected, true, true), request);
            requests++;
            return request.ExpectedAnswer;
        };
        Assert.Equal(Jsm.Opcode.REQSW, program.Operations[1790 + (expected - 1) * 8].Opcode);
        Assert.True((bool)Invoke(engine, "TryApplyAutoPlayTrainDigit", fiber, 11, 71 + expected, 1, Jsm.Opcode.REQSW)!);
        Assert.Equal(1, requests);
        Assert.Equal(1, engine.EventMemory.Read(1036, 1).RequireExact());
        Assert.Equal(1, engine.EventMemory.Read(1037, 1).RequireExact());
        Assert.Equal(expected, engine.EventMemory.Read(1033, 1).RequireExact());
        Assert.Equal(0, engine.EventMemory.Read(1038, 1).RequireExact());
        Assert.Equal(0, engine.EventMemory.Read(1041, 1).RequireExact());
        Assert.Equal(0, engine.EventMemory.Read(1042, 1).RequireExact());
    }

    [Theory]
    [InlineData(360, 660, 588, true)]
    [InlineData(359, 660, 588, true)]
    [InlineData(358, 660, 588, false)]
    [InlineData(360, 359, 588, true)]
    [InlineData(360, 358, 588, false)]
    [InlineData(360, 200, 591, false)]
    [InlineData(360, 660, 602, false)]
    public void SecondWagonDescentRequiresAWholePatrolWaitFromBothCurrentFibers(int blueRemaining, int redRemaining, int redPosition, bool safe)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        JsmProgram program = JsmProgram.Read(assets.LoadField(903).Jsm);
        Assert.Equal(Jsm.Opcode.WAIT, program.Operations[471].Opcode);
        Assert.Equal(360, program.Operations[470].Parameter);
        Assert.Equal(Jsm.Opcode.WAIT, program.Operations[588].Opcode);
        Assert.Equal(660, program.Operations[587].Parameter);
        Assert.Equal(Jsm.Opcode.WAIT, program.Operations[591].Opcode);
        Assert.Equal(200, program.Operations[590].Parameter);
        EventEngine engine = Create(program, 1);
        System.Collections.IList fibers = (System.Collections.IList)Get(engine, "fibers");
        foreach ((int owner, int script, int position, int remaining) in new[] { (3, 28, 471, blueRemaining), (4, 34, redPosition, redRemaining) })
        {
            object fiber = Fiber(program, owner, script, position);
            object stack = fiber.GetType().GetProperty("Stack")!.GetValue(fiber)!;
            stack.GetType().GetMethod("Push", [typeof(int)])!.Invoke(stack, [remaining]);
            fibers.Add(fiber);
        }
        Assert.Equal(safe, (bool)Invoke(engine, "HasAutoPlaySecondWagonPatrolWindow")!);
        Assert.Equal(0, engine.EventMemory.Read(1042, 1).RequireExact());
    }

    [Theory]
    [InlineData(259, true)]
    [InlineData(258, false)]
    [InlineData(200, false)]
    public void FinalCodeReservesTheDigitPhaseBeforeNativePatrolCaptureStops(int remaining, bool safe)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        JsmProgram program = JsmProgram.Read(assets.LoadField(903).Jsm);
        EventEngine engine = Create(program, 1, 4);
        System.Collections.IList fibers = (System.Collections.IList)Get(engine, "fibers");
        foreach ((int owner, int script, int position) in new[] { (3, 28, 471), (4, 34, 588) })
        {
            object fiber = Fiber(program, owner, script, position);
            object stack = fiber.GetType().GetProperty("Stack")!.GetValue(fiber)!;
            stack.GetType().GetMethod("Push", [typeof(int)])!.Invoke(stack, [remaining]);
            fibers.Add(fiber);
        }
        Assert.Equal(safe, (bool)Invoke(engine, "HasAutoPlaySecondWagonPatrolWindow")!);
    }

    [Theory]
    [InlineData(100, 200, true, true, true)]
    [InlineData(100, 100, true, true, false)]
    [InlineData(0, 660, true, true, false)]
    [InlineData(100, 200, false, true, false)]
    [InlineData(100, 200, true, false, false)]
    public void PhysicalApproachCreditRequiresBothRetainedWaitsKnownSpeedAndOriginalProgram(int blueRemaining, int redRemaining, bool knownSpeed, bool originalProgram, bool safe)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        JsmProgram program = JsmProgram.Read(assets.LoadField(903).Jsm);
        EventEngine engine = Create(program, 1);
        Set(engine, "programHash", originalProgram ? "D973B02808E6F369463A51D044E949F8CE81B6C4A5A89F7E75D7C21E470730D0" : "unsupported");
        System.Collections.IList actors = (System.Collections.IList)Get(engine, "actors");
        for (int owner = 0; owner <= 4; owner++)
        {
            ActorState guard = new(owner, owner);
            typeof(ActorState).GetProperty(nameof(ActorState.Active))!.SetValue(guard, true);
            typeof(ActorState).GetProperty(nameof(ActorState.Y))!.SetValue(guard, owner == 3 ? 2407f : 1860f);
            typeof(ActorState).GetProperty(nameof(ActorState.NativeMovementBaseSpeed))!.SetValue(guard, knownSpeed ? (short)(owner == 3 ? 1280 : 1792) : null);
            actors.Add(guard);
        }
        System.Collections.IList fibers = (System.Collections.IList)Get(engine, "fibers");
        foreach ((int owner, int script, int position, int remaining) in new[] { (3, 28, 471, blueRemaining), (4, 34, 588, redRemaining) })
        {
            object fiber = Fiber(program, owner, script, position);
            object stack = fiber.GetType().GetProperty("Stack")!.GetValue(fiber)!;
            stack.GetType().GetMethod("Push", [typeof(int)])!.Invoke(stack, [remaining]);
            fibers.Add(fiber);
        }
        Assert.Equal(safe, (bool)Invoke(engine, "HasAutoPlaySecondWagonPatrolWindow")!);
    }

    [Fact]
    public void OriginalStandaloneSecondWagonCompletesFiveCodesBeforeEitherPatrolDeadline()
    {
        string directory = TestResources.GameDirectory;
        string source = TestResources.FixturePath("App.Tests.AutoPlayTrainSecondWagonTests.1");
        byte[] original = File.ReadAllBytes(source);
        GameSession session = new(AutoPlayCheckpointStore.Load(source));
        string[] results = session.State.AppliedBattleResultIds.ToArray();
        using GameWorld world = new(session, directory, validateWorldPresentation: false);
        world.EnsureField();
        EventEngine engine = world.Events;
        Assert.Equal(903, session.State.FieldId);
        Assert.Equal(0, engine.EventMemory.Read(1038, 1).RequireExact());
        long firstFrame = engine.Frame;
        engine.AutoPlayCodeEntry = request => request.ExpectedAnswer;
        long? patrolDeadline = null;
        long? enteredAt = null;
        int descents = 0;
        int clearedVisits = 0;
        bool wasHanging = false;
        long longestVisit = 0;
        long lastCodeAcceptedAfter = 0;
        engine.CommandExecuted += command =>
        {
            if (command is { FieldId: 903, ObjectId: 9, ScriptId: 58, Operation: 1340 })
            {
                Assert.NotNull(patrolDeadline);
                Assert.NotNull(enteredAt);
                int codes = engine.EventMemory.Read(1038, 1).RequireExact();
                if (codes < 5)
                {
                    Assert.True(engine.Frame < patrolDeadline.Value);
                }
                lastCodeAcceptedAfter = engine.Frame - enteredAt.Value;
                output.WriteLine($"Accepted code {codes} at {engine.Frame}, {lastCodeAcceptedAfter} callbacks after descent.");
            }
            if (command is { FieldId: 903, ObjectId: 6, ScriptId: 46, Operation: 1073 })
            {
                System.Collections.IEnumerable fibers = (System.Collections.IEnumerable)Get(engine, "fibers");
                patrolDeadline = engine.Frame + fibers.Cast<object>().Where(fiber => !(bool)Get(fiber, "Complete") && (int)fiber.GetType().GetProperty("ObjectId")!.GetValue(fiber)! is 3 or 4 && (int)Get(fiber, "Position") is 471 or 588 && (WaitReason)Get(fiber, "WaitReason") == WaitReason.None).Min(fiber =>
                {
                    int owner = (int)fiber.GetType().GetProperty("ObjectId")!.GetValue(fiber)!;
                    ActorState guard = engine.Actors[owner];
                    FieldFixedPosition position = (FieldFixedPosition)Invoke(engine, "ReadNativeScriptPosition", guard)!;
                    Assert.True(guard.NativeMovementBaseSpeed is > 0);
                    Assert.False(guard.NativeScriptMovement is { Active: true });
                    int maximumStep = guard.NativeMovementBaseSpeed.Value * 16;
                    long distance = Math.Abs((long)position.Y - (269 << 12));
                    long approach = Math.Max(0, (distance - Math.Max(maximumStep, 2 << 12) - 4096) / maximumStep);
                    return ((IEnumerable<int>)fiber.GetType().GetProperty("Stack")!.GetValue(fiber)!).First() + approach;
                });
                enteredAt = engine.Frame;
                descents++;
                output.WriteLine($"Descent {descents} at {engine.Frame}, earliest patrol deadline {patrolDeadline}, accepted codes {engine.EventMemory.Read(1038, 1).RequireExact()}, timer {session.ExamTimer}.");
            }
        };
        for (int callback = 0; callback < 10000 && (engine.EventMemory.Read(1038, 1).RequireExact() < 5 || !engine.IsUserControlEnabled); callback++)
        {
            if (engine.CurrentDialogue is { CanConfirm: true } dialogue && engine.CanReceiveDialogueInput(dialogue))
            {
                if (engine.CurrentDialogue.FirstChoice is not null)
                {
                    Assert.Equal((1, 17, 260, 5), (engine.CurrentDialogue.ObjectId, engine.CurrentDialogue.ScriptId, engine.CurrentDialogue.Operation, engine.CurrentDialogue.MessageId));
                    Assert.True(engine.TryApplyAutoPlayDirectCodeEntry());
                }
                else
                {
                    engine.ConfirmDialogue();
                }
            }
            world.AdvanceAutoPlayInputFrame();
            Assert.Null(engine.LastFault);
            if (session.State.FieldId != 903)
            {
                output.WriteLine($"Exited at {engine.Frame}, codes {engine.EventMemory.Read(1038, 1).RequireExact()}, capture flag {engine.EventMemory.Read(1042, 1).RequireExact()}, mission captures {engine.EventMemory.Read(729, 1).RequireExact()}, descents {descents}, ascents {clearedVisits}, longest visit {longestVisit}, deadline {patrolDeadline}, timer {session.ExamTimer}.");
            }
            Assert.Equal(903, session.State.FieldId);
            Assert.Equal(0, engine.EventMemory.Read(1042, 1).RequireExact());
            Assert.Equal(0, engine.EventMemory.Read(729, 1).RequireExact());
            bool hanging = engine.EventMemory.Read(1041, 1).RequireExact() != 0;
            if (wasHanging && !hanging)
            {
                Assert.NotNull(patrolDeadline);
                Assert.NotNull(enteredAt);
                Assert.True(engine.Frame < patrolDeadline.Value, "The physical ascent finished after a retained guard deadline.");
                longestVisit = Math.Max(longestVisit, engine.Frame - enteredAt.Value);
                clearedVisits++;
                output.WriteLine($"Cleared hanging at {engine.Frame}, visit {engine.Frame - enteredAt.Value} callbacks, codes {engine.EventMemory.Read(1038, 1).RequireExact()}.");
            }
            wasHanging = hanging;
        }
        Assert.Equal(5, engine.EventMemory.Read(1038, 1).RequireExact());
        Assert.Equal(5, descents);
        Assert.Equal(5, clearedVisits);
        Assert.True(engine.IsUserControlEnabled);
        Assert.Equal(0, engine.EventMemory.Read(1040, 1).RequireExact());
        Assert.Equal(results, session.State.AppliedBattleResultIds);
        Assert.True(session.ExamTimer!.Alternatives.Min(alternative => alternative.Remaining) > 0);
        Assert.InRange(longestVisit, 1L, 358L);
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.InRange(lastCodeAcceptedAfter, 1L, 258L);
        output.WriteLine($"Five codes completed in {engine.Frame - firstFrame} native callbacks; longest completed descent/code/ascent visit {longestVisit} callbacks; final code accepted after {lastCodeAcceptedAfter} callbacks; captures {engine.EventMemory.Read(1042, 1).RequireExact()}.");
    }

    private static EventEngine Create(JsmProgram program, int expected, int completed = 0)
    {
        GameSession session = new(new GameState { Scene = SceneKind.Field, FieldId = 903 });
        EventEngine engine = new(session, NativeEventMemory.Empty.Write(1033, 1, NativeScalarValue.Exact(expected)).Write(1038, 1, NativeScalarValue.Exact(completed)));
        typeof(EventEngine).GetProperty(nameof(EventEngine.FieldId))!.SetValue(engine, 903);
        Set(engine, "program", program);
        return engine;
    }

    private static object Fiber(JsmProgram program, int owner, int scriptId, int position)
    {
        Type type = typeof(EventEngine).GetNestedType("Fiber", BindingFlags.NonPublic)!;
        EventScript script = program.Objects[owner].Scripts.Single(item => item.Id == scriptId);
        object fiber = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [owner, script, 1, 1L, false], null)!;
        Set(fiber, "Position", position);
        return fiber;
    }

    private static object? Invoke(object target, string name, params object[] arguments)
    {
        return target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, arguments);
    }

    private static object Get(object target, string name)
    {
        return target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(target)!;
    }

    private static void Set(object target, string name, object value)
    {
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(target, value);
    }
}
