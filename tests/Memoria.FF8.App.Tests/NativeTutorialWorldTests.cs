using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeTutorialWorldTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FieldAndBrowserLaunchJunctionLessonsWithTheHostsLayout(bool browser, bool classic)
    {
        (string directory, GameState source) = Source();
        GameSession session = new(source);
        UiPreferences preferences = new()
        {
            MenuPresentation = MenuPresentation.Classic,
            CustomJunctionLayout = classic ? JunctionMenuLayout.Classic : JunctionMenuLayout.Dashboard
        };
        using GameWorld world = new(session, directory) { ReadTutorialPreferences = () => preferences };
        world.EnsureField();
        world.Events.Step();
        if (browser)
        {
            world.Events.Scene.UnlockedTutorials.Add(62);
            world.BeginMenuTutorial(0);
        }
        else
        {
            FocusOriginalRequest(world, 0);
        }
        NativeTutorialPlayer tutorial = Assert.IsType<NativeTutorialPlayer>(world.Tutorial);
        Assert.Equal(classic ? "junction" : "junction-dashboard", tutorial.Menu.ScreenId);
        long fieldFrame = world.Events.Frame;
        JsonElement live = LiveOwners(session);
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 30)).Accepted);
        JsonElement checkpoint = world.Events.Capture();
        world.Events.Restore(checkpoint);
        Assert.NotSame(tutorial, world.Tutorial);
        Assert.Equal(classic ? "junction" : "junction-dashboard", world.Tutorial!.Menu.ScreenId);
        Assert.Equal(fieldFrame, world.Events.Frame);
        Assert.True(JsonElement.DeepEquals(live, LiveOwners(session)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void UnavailableLessonRetainsItsRequestAndReturnsFromBothMenuLayouts(bool browser, bool classic)
    {
        (string directory, GameState source) = Source();
        GameSession session = new(source);
        using GameAssets assets = new(directory);
        GameplayTuningPolicy unavailable = TutorialNoticePolicy(TutorialNoticeRule(assets.ReadNativeTutorialCatalog()));
        Assert.Equal("Урок недоступен.", Assert.Single(unavailable.TutorialUnavailability.Values).Message("ru-RU"));
        GameplayTuningPolicy selected = classic ? unavailable : GameplayTuningPolicy.Empty;
        UiPreferences preferences = new()
        {
            MenuPresentation = classic ? MenuPresentation.Classic : MenuPresentation.Vector,
            CustomJunctionLayout = classic ? JunctionMenuLayout.Classic : JunctionMenuLayout.Dashboard
        };
        using GameWorld world = new(session, directory, sharedAssets: assets, readGameplayPolicy: () => selected) { ReadTutorialPreferences = () => preferences };
        world.EnsureField();
        world.Events.Step();
        if (browser)
        {
            world.Events.Scene.UnlockedTutorials.Add(62);
            world.BeginMenuTutorial(0);
        }
        else
        {
            FocusOriginalRequest(world, 0);
        }

        JsonElement? oldPlayback = null;
        if (!classic)
        {
            NativeTutorialPlayer original = Assert.IsType<NativeTutorialPlayer>(world.Tutorial);
            Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 18)).Accepted);
            oldPlayback = original.Capture();
            _ = world.Events.Capture();
            selected = unavailable;
        }

        NativeTutorialNotice notice = Assert.IsType<NativeTutorialNotice>(world.Tutorial);
        Assert.Equal("tutorial-unavailable", notice.Menu.ScreenId);
        Assert.True(notice.WaitingForInput);
        Assert.Equal(preferences.MenuPresentation, notice.Menu.Presentation);
        Assert.Equal("Lesson unavailable.", JsonSerializer.SerializeToElement(notice.Status).GetProperty("Notice").GetString());
        long fieldFrame = world.Events.Frame;
        JsonElement live = LiveOwners(session);
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 300)).Accepted);
        JsonElement checkpoint = world.Events.Capture();
        world.Events.Restore(checkpoint);
        NativeTutorialNotice reopened = Assert.IsType<NativeTutorialNotice>(world.Tutorial);
        Assert.NotSame(notice, reopened);
        Assert.Equal(fieldFrame, world.Events.Frame);
        Assert.True(JsonElement.DeepEquals(reopened.Capture(), notice.Capture()));
        if (oldPlayback is JsonElement playback)
        {
            Assert.True(JsonElement.DeepEquals(playback, reopened.Capture()));
        }
        Assert.True(JsonElement.DeepEquals(live, LiveOwners(session)));

        Assert.True(world.Apply(new PlayerAction(classic ? PlayerActionKind.Confirm : PlayerActionKind.Cancel)).Accepted);
        Assert.Null(world.Tutorial);
        Assert.Null(world.Events.Scene.NativeTutorialPlayback);
        if (browser)
        {
            Assert.Null(world.Events.Scene.NativeMenuTutorial);
            Assert.Equal(fieldFrame, world.Events.Frame);
        }
        else
        {
            Assert.Null(world.Events.Scene.NativeTutorial);
            Assert.True(world.Events.Frame > fieldFrame);
        }
        Assert.True(JsonElement.DeepEquals(live, LiveOwners(session)));
    }

    [Fact]
    public void ComposedUnavailabilityUsesBothSourceHashesBeforePriority()
    {
        (string directory, GameState source) = Source();
        using GameAssets assets = new(directory);
        NativeTutorialCatalog catalog = assets.ReadNativeTutorialCatalog();
        NativeTutorialUnavailability genuine = TutorialNoticeRule(catalog);
        NativeTutorialUnavailability otherInput = genuine with { InputSha256 = new string('A', 64) };
        NativeTutorialUnavailability otherKernel = genuine with { KernelSha256 = new string('B', 64) };
        GameplayTuningPolicy selected = TutorialNoticePolicy(otherInput, otherKernel);
        Assert.Equal(2, selected.TutorialUnavailability.Count);
        GameSession session = new(source);
        using GameWorld world = new(session, directory, sharedAssets: assets, readGameplayPolicy: () => selected);
        world.EnsureField();
        world.Events.Step();
        world.Events.Scene.UnlockedTutorials.Add(62);
        world.BeginMenuTutorial(0);
        Assert.IsType<NativeTutorialPlayer>(world.Tutorial);

        NativeTutorialUnavailability lower = genuine with { Messages = new Dictionary<string, string> { ["en"] = "Second declaration." } };
        selected = TutorialNoticePolicy(otherInput, otherKernel, genuine, lower);
        Assert.Equal(3, selected.TutorialUnavailability.Count);
        NativeTutorialNotice notice = Assert.IsType<NativeTutorialNotice>(world.Tutorial);
        Assert.Equal("Lesson unavailable.", JsonSerializer.SerializeToElement(notice.Status).GetProperty("Notice").GetString());
    }

    private static NativeTutorialUnavailability TutorialNoticeRule(NativeTutorialCatalog catalog)
    {
        return new(0, catalog.Get(0).InputSha256, catalog.SourceKernelSha256,
            new Dictionary<string, string> { ["en"] = "Lesson unavailable.", ["ru"] = "Урок недоступен." });
    }

    private static GameplayTuningPolicy TutorialNoticePolicy(params NativeTutorialUnavailability[] rules)
    {
        List<ModPackage> packages = [];
        List<ModFile> files = [];
        for (int index = 0; index < rules.Length; index++)
        {
            string id = $"test-tutorial-notice-{index}";
            string descriptorPath = TestResources.ArtifactFile($"{id}-{Guid.NewGuid():N}.json");
            File.WriteAllBytes(descriptorPath, JsonSerializer.SerializeToUtf8Bytes(new { id, name = "Test", package = "Test", description = new { en = "Test tutorial notice." } }));
            NativeModDescriptor descriptor = NativeModDescriptor.Read(descriptorPath);
            ModPackage package = new("Memoria/" + id, "Test", ModFormat.Memoria, null, true, ModEffectiveStatus.Active, ".") { Descriptor = descriptor };
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, lessons = new[] { rules[index] } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            packages.Add(package);
            files.Add(new(package.Id, ModFormat.Memoria, "tables/tutorial-unavailability.json", 1, () => bytes));
        }
        return GameplayTuningPolicy.FromCatalog(new(1, packages, files));
    }

    [Fact]
    public void RestoringTheSameTutorialRequestDiscardsTheAdvancedPlayerBeforeCapture()
    {
        (string directory, GameState source) = Source();
        GameSession session = new(source);
        using GameWorld world = new(session, directory);
        world.EnsureField();
        world.Events.Step();
        FocusOriginalRequest(world, 4);
        Assert.NotNull(world.Tutorial);
        JsonElement before = world.Events.Capture();
        var original = world.Tutorial;
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 30)).Accepted);
        Assert.False(JsonElement.DeepEquals(before.GetProperty("Scene").GetProperty("NativeTutorialPlayback"), world.Tutorial.Capture()));
        world.Events.Restore(before);
        Assert.True(JsonElement.DeepEquals(before, world.Events.Capture()));
        Assert.NotSame(original, world.Tutorial);
        Assert.True(JsonElement.DeepEquals(before.GetProperty("Scene").GetProperty("NativeTutorialPlayback"), world.Tutorial!.Capture()));
    }

    [Fact]
    public void TutorialCallbacksRetainTheirSnapshotAndDirectSaveCapturesCurrentPlayback()
    {
        (string directory, GameState source) = Source();
        GameSession session = new(source);
        using GameWorld world = new(session, directory);
        world.EnsureField();
        world.Events.Step();
        FocusOriginalRequest(world, 4);
        Assert.NotNull(world.Tutorial);
        for (int callback = 0; callback < 3000 && !world.Tutorial.WaitingForInput; callback++)
        {
            Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
        }
        Assert.True(world.Tutorial.WaitingForInput);
        world.Events.Capture();
        JsonElement retained = world.Events.Scene.NativeTutorialPlayback!.Value;
        long heldFrame = world.Events.Frame;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int callback = 0; callback < 120; callback++)
        {
            Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
            Assert.True(retained.Equals(world.Events.Scene.NativeTutorialPlayback!.Value));
        }
        timer.Stop();
        long callbackBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        double callbackMilliseconds = timer.Elapsed.TotalMilliseconds;
        allocated = GC.GetAllocatedBytesForCurrentThread();
        timer.Restart();
        for (int callback = 0; callback < 120; callback++)
        {
            Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
            _ = world.Tutorial.Capture();
        }
        timer.Stop();
        Console.WriteLine($"Tutorial 120 held callbacks: deferred {callbackMilliseconds:F3}ms/{callbackBytes} bytes; explicit per-callback snapshot {timer.Elapsed.TotalMilliseconds:F3}ms/{GC.GetAllocatedBytesForCurrentThread() - allocated} bytes.");
        Assert.True(retained.Equals(world.Events.Scene.NativeTutorialPlayback!.Value));
        Assert.Equal(heldFrame, world.Events.Frame);

        string snapshot = TestResources.ArtifactFile("tutorial-deferred-playback.json");
        session.Save(snapshot, compact: true);
        Assert.False(retained.Equals(world.Events.Scene.NativeTutorialPlayback!.Value));
        GameSession independent = new(GameSession.Load(snapshot));
        using GameWorld restored = new(independent, directory);
        restored.EnsureField();
        Assert.NotNull(restored.Tutorial);
        Assert.True(JsonElement.DeepEquals(world.Tutorial.Capture(), restored.Tutorial.Capture()));
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        PlayerAction next = new(PlayerActionKind.Wait);
        Assert.True(world.Apply(next).Accepted);
        Assert.True(restored.Apply(next).Accepted);
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
    }

    [Fact]
    public void OriginalField159RequestRestoresPlaybackAndKeepsLivePartyIsolated()
    {
        (string directory, GameState source) = Source();
        GameSession session = new(source);
        using GameWorld world = new(session, directory);
        world.EnsureField();
        world.Events.Step();
        FocusOriginalRequest(world, 4);
        NativeTutorialRequest request = Assert.IsType<NativeTutorialRequest>(world.Events.Scene.NativeTutorial);
        Assert.Equal((159, 11, 88, 1742, 4, (byte?)4), (request.FieldId, request.ObjectId, request.ScriptId, request.Operation, request.RawArgument, request.TutorialId));
        string output = Environment.GetEnvironmentVariable("MEMORIA_FF8_TUTORIAL_OUTPUT_DIRECTORY") ?? Path.Combine(Path.GetTempPath(), "ff8-native-tutorial-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        string before = Path.Combine(output, "field159-original-tuto4-request-pending.json");
        session.SetEventState(world.Events.Capture());
        session.Save(before);
        JsonElement live = LiveOwners(session);
        long heldFrame = world.Events.Frame;
        Assert.NotNull(world.Tutorial);
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 48)).Accepted);
        Assert.Equal(heldFrame, world.Events.Frame);
        Assert.True(JsonElement.DeepEquals(live, LiveOwners(session)));
        Assert.False(world.Apply(new PlayerAction(PlayerActionKind.SetJunctionMagic, 0, Quantity: 1)).Accepted);
        Assert.True(JsonElement.DeepEquals(live, LiveOwners(session)));
        string pending = Path.Combine(output, "field159-original-tuto4-pending.json");
        session.SetEventState(world.Events.Capture());
        session.Save(pending);
        GameSession independent = new(GameSession.Load(pending));
        using GameWorld restored = new(independent, directory);
        restored.EnsureField();
        Assert.NotNull(restored.Tutorial);
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        bool confirmed = false;
        bool cancelled = false;
        for (int step = 0; step < 3000 && world.Events.Scene.NativeTutorial is not null; step++)
        {
            bool gate = world.Tutorial!.WaitingForInput;
            PlayerAction action = gate ? new PlayerAction(confirmed ? PlayerActionKind.Cancel : PlayerActionKind.Confirm) : new PlayerAction(PlayerActionKind.Wait, Frames: 8);
            Assert.True(world.Apply(action).Accepted);
            Assert.True(restored.Apply(action).Accepted);
            if (gate)
            {
                cancelled |= confirmed;
                confirmed = true;
            }
            Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
            Assert.True(JsonElement.DeepEquals(live, LiveOwners(session)));
            Assert.True(JsonElement.DeepEquals(live, LiveOwners(independent)));
        }
        Assert.True(confirmed && cancelled);
        Assert.Null(world.Events.Scene.NativeTutorial);
        Assert.Null(restored.Events.Scene.NativeTutorial);
        Assert.Null(world.Events.Scene.NativeTutorialPlayback);
        Assert.Equal(heldFrame + 1, world.Events.Frame);
        string after = Path.Combine(output, "field159-original-tuto4-explicitly-closed.json");
        session.SetEventState(world.Events.Capture());
        session.Save(after);
        using GameWorld afterRestore = new(new GameSession(GameSession.Load(after)), directory);
        afterRestore.EnsureField();
        Assert.True(afterRestore.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
        Assert.Equal(world.Events.Frame + 1, afterRestore.Events.Frame);
        File.WriteAllText(Path.Combine(output, "continuation.json"), JsonSerializer.Serialize(new
        {
            Source = "Fresh diagnostic native field159 allocation with authentic installed initialization resources; original program bytes retained. No gameplay route or historical migration.",
            DiagnosticSetup = "Unrelated original default fibers held until frame100000; requested door slot7/priority0 carries script88 at original TUTO1742 with raw4. Native init/default saved-result owners retained. Original visibility restored before issuing callback; current skin receipts verified.",
            Field = 159,
            PendingFrame = heldFrame,
            AfterFrame = world.Events.Frame,
            Before = before,
            During = pending,
            After = after,
            Boundary = "TUTO4 explicitly cancelled at second native confirmation gate after one Confirm. Event resumed one native callback. Other field scripts remain diagnostically held; unrelated SCROLLMODE2 renderer boundary is outside this tutorial check.",
            Validation = "Pending standalone loaded independently; same tutorial actions produced identical VM snapshots and unchanged live character/junction/economy/card/limit state. After-event standalone loaded and advanced one ordinary callback.",
            ResumeCommand = $"dotnet run --project recreate/product/src/Memoria.FF8.App -- --headless-control --game-dir \"{directory}\" --state \"{after}\" --control-dir \"{Path.Combine(output, "control")}\""
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Original TUTO4 native host pending: {before}; playback: {pending}; explicitly closed: {after}; field159/frame{world.Events.Frame}, visible callback receipts and independent next callback verified.");
    }

    [Theory]
    [InlineData(0x104, 4)]
    [InlineData(0x1FF, 8)]
    public void OriginalRequestRetainsRawArgumentAndUsesNativeLowByteFallback(int raw, int expected)
    {
        (string directory, GameState source) = Source();
        using GameWorld world = new(new GameSession(source), directory);
        world.EnsureField();
        world.Events.Step();
        FocusOriginalRequest(world, raw);
        Assert.Equal(raw, world.Events.Scene.NativeTutorial!.RawArgument);
        Assert.Equal(unchecked((byte)raw), world.Events.Scene.NativeTutorial.TutorialId);
        JsonElement status = JsonSerializer.SerializeToElement(world.Tutorial!.Status);
        Assert.Equal(expected, status.GetProperty("TutorialId").GetInt32());
    }

    [Fact]
    public void HeadlessBrowserRejectsOrdinaryFieldMutationsUntilExplicitCancel()
    {
        (string directory, GameState source) = Source();
        GameSession session = new(source);
        using GameWorld world = new(session, directory);
        world.EnsureField();
        //This bounded module tests host admission independently of field travel.
        byte[] program = BrowserProgram();
        world.Events.LoadField(159, program, [], nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En);
        world.Events.Step();
        world.Events.Step();
        Assert.Null(world.Events.Scene.NativeTutorial!.TutorialId);
        Assert.Null(world.Tutorial);
        JsonElement held = world.Events.Capture();
        JsonElement live = LiveOwners(session);
        foreach (PlayerActionKind kind in Enum.GetValues<PlayerActionKind>().Where(kind => kind is not (PlayerActionKind.Wait or PlayerActionKind.Cancel)))
        {
            Assert.False(world.Apply(new PlayerAction(kind)).Accepted);
            Assert.True(JsonElement.DeepEquals(held, world.Events.Capture()));
            Assert.True(JsonElement.DeepEquals(live, LiveOwners(session)));
        }
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 300)).Accepted);
        Assert.True(JsonElement.DeepEquals(held, world.Events.Capture()));
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Cancel)).Accepted);
        Assert.Null(world.Events.Scene.NativeTutorial);
        Assert.True(JsonElement.DeepEquals(live, LiveOwners(session)));
    }

    [Fact]
    public void BrowserSelectedLessonRestoresAndReturnsWithoutAFieldCallback()
    {
        (string directory, GameState source) = Source();
        GameSession session = new(source);
        using GameWorld world = new(session, directory);
        world.EnsureField();
        world.Events.Step();
        FocusOriginalRequest(world, 4);
        CloseAtNextGate(world);
        long fieldFrame = world.Events.Frame;
        JsonElement live = LiveOwners(session);
        world.Events.Scene.UnlockedTutorials.Remove(66);
        Assert.Throws<InvalidOperationException>(() => world.BeginMenuTutorial(4));
        world.Events.Scene.UnlockedTutorials.Add(66);
        world.BeginMenuTutorial(4);
        Assert.Null(world.Events.Scene.NativeTutorial);
        Assert.Equal(4, world.Events.Scene.NativeMenuTutorial!.TutorialId);
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 48)).Accepted);
        Assert.Equal(fieldFrame, world.Events.Frame);
        Assert.False(world.Apply(new PlayerAction(PlayerActionKind.UseFieldItem, 1, Quantity: 0)).Accepted);
        string output = Environment.GetEnvironmentVariable("MEMORIA_FF8_TUTORIAL_OUTPUT_DIRECTORY") ?? Path.Combine(Path.GetTempPath(), "ff8-native-menu-tutorial-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        string pending = Path.Combine(output, "field159-browser-lesson4-pending.json");
        session.SetEventState(world.Events.Capture());
        session.Save(pending);
        GameSession independent = new(GameSession.Load(pending));
        using GameWorld restored = new(independent, directory);
        restored.EnsureField();
        Assert.NotNull(restored.Tutorial);
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        for (int tick = 0; tick < 3000 && world.Events.Scene.NativeMenuTutorial is not null; tick++)
        {
            PlayerAction action = new(world.Tutorial!.WaitingForInput ? PlayerActionKind.Cancel : PlayerActionKind.Wait);
            Assert.True(world.Apply(action).Accepted);
            Assert.True(restored.Apply(action).Accepted);
            Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        }
        Assert.Null(world.Events.Scene.NativeMenuTutorial);
        Assert.Null(restored.Events.Scene.NativeMenuTutorial);
        Assert.Null(world.Events.Scene.NativeTutorialPlayback);
        Assert.Equal(fieldFrame, world.Events.Frame);
        Assert.True(JsonElement.DeepEquals(live, LiveOwners(session)));
        string returned = Path.Combine(output, "field159-browser-lesson4-returned.json");
        session.SetEventState(world.Events.Capture());
        session.Save(returned);
        Console.WriteLine($"Browser lesson4 standalone {pending}; returned {returned}; field159/frame{fieldFrame} unchanged across close.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0x40)]
    public void NativeMenuInputBaselinePreventsStaleHeldButtonsAndInventedReturnEdges(ushort heldAtExit)
    {
        (string directory, GameState source) = Source();
        GameSession session = new(source);
        using GameWorld world = new(session, directory);
        world.EnsureField();
        world.Events.Step();
        FocusOriginalRequest(world, 4);
        long frame = world.Events.Frame;
        world.Events.ObserveNativeMenuButtons(0x40);
        world.Events.ObserveNativeMenuButtons(heldAtExit);
        Assert.Equal(frame, world.Events.Frame);
        Assert.Equal(heldAtExit, session.FieldButtonInput!.RawHeld);
        Assert.Equal((ushort)0, session.FieldButtonInput.RawPressed);
        CloseAtNextGate(world);
        Assert.Equal(frame + 1, world.Events.Frame);
        Assert.Equal(heldAtExit, session.FieldButtonInput.RawHeld);
        Assert.Equal((ushort)0, session.FieldButtonInput.RawPressed);
        Assert.Equal(heldAtExit, session.FieldButtonInput.Held);
        Assert.Equal((ushort)0, session.FieldButtonInput.Pressed);
        Assert.Throws<InvalidOperationException>(() => world.Events.ObserveNativeMenuButtons(0));
    }

    private static void CloseAtNextGate(GameWorld world)
    {
        for (int tick = 0; tick < 3000 && world.Tutorial is not null; tick++)
        {
            PlayerAction action = new(world.Tutorial.WaitingForInput ? PlayerActionKind.Cancel : PlayerActionKind.Wait);
            Assert.True(world.Apply(action).Accepted);
        }
        Assert.Null(world.Tutorial);
    }

    [Fact]
    public void BrowserLessonCannotReplaceAnActiveNativePartySelectionMenu()
    {
        (string directory, GameState source) = Source();
        GameSession session = new(source);
        using GameWorld world = new(session, directory);
        world.EnsureField();
        world.Events.LoadField(159, BrowserProgram(Jsm.Opcode.MENUPHS), [], nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En);
        world.Events.Step();
        world.Events.Step();
        for (int callback = 0; callback < 100 && world.Events.PartyMenu?.Phase != NativePartyMenuPhase.Active; callback++)
        {
            world.Events.Step();
        }
        Assert.Equal(NativeFieldMenuKind.PartySelection, world.Events.PartyMenu!.Kind);
        Assert.Equal(NativePartyMenuPhase.Active, world.Events.PartyMenu.Phase);
        world.Events.Scene.UnlockedTutorials.Add(66);
        JsonElement before = world.Events.Capture();
        Assert.Throws<InvalidOperationException>(() => world.BeginMenuTutorial(4));
        Assert.Null(world.Events.Scene.NativeMenuTutorial);
        Assert.True(JsonElement.DeepEquals(before, world.Events.Capture()));
    }

    internal static void FocusOriginalRequest(GameWorld world, int raw)
    {
        JsmProgram program = JsmProgram.Read(world.Field!.Jsm);
        Assert.Equal(Jsm.Opcode.TUTO, program.Operations[1742].Opcode);
        Assert.Equal(4, program.Operations[1741].Parameter);
        bool[] visibility = world.Events.Actors.Select(actor => actor.Visible).ToArray();
        JsonNode saved = JsonNode.Parse(world.Events.Capture().GetRawText())!;
        //Isolate the requested original operation from unrelated field scripts/body drawing.
        //This explicit diagnostic fixture preserves native allocation and scheduler ownership.
        foreach (JsonNode? actor in saved["Actors"]!.AsArray())
        {
            actor!["Visible"] = false;
        }
        JsonArray fibers = saved["Fibers"]!.AsArray();
        foreach (JsonNode? fiber in fibers.Where(item => !item!["Initialization"]!.GetValue<bool>()))
        {
            fiber!["WaitReason"] = "Frames";
            fiber["WaitUntil"] = 100000;
        }
        JsonNode root = fibers.Single(item => item!["ObjectId"]!.GetValue<int>() == 11 && !item["Initialization"]!.GetValue<bool>())!;
        JsonNode requested = root.DeepClone();
        long sequence = saved["Sequence"]!.GetValue<long>() + 1;
        requested["Sequence"] = sequence;
        requested["ScriptId"] = 88;
        requested["Position"] = 1742;
        requested["Priority"] = 0;
        requested["Started"] = true;
        requested["WaitReason"] = "None";
        requested["WaitUntil"] = 0;
        requested["NativeDoorSlot"] = 7;
        requested["NativeDoorDefaultFrame"] = false;
        requested["NativeResultFrameEntered"] = true;
        requested["NativeDoorSavedResults"] = new JsonArray(Enumerable.Range(0, 8).Select(index => root["Results"]![index.ToString()]?.DeepClone() ?? JsonValue.Create(0)).ToArray());
        requested["Results"] = new JsonObject();
        requested["Stack"] = new JsonArray(raw);
        requested["StackExpressions"] = new JsonArray(raw.ToString(System.Globalization.CultureInfo.InvariantCulture));
        fibers.Add(requested);
        saved["Sequence"] = sequence;
        JsonNode scheduler = saved["Actors"]![11]!["NativeDoorScheduler"]!;
        scheduler["CurrentSlot"] = 7;
        scheduler["CurrentSequence"] = sequence;
        scheduler["RetiredOperation"] = null;
        world.Events.Restore(JsonSerializer.SerializeToElement(saved));
        //The allocation's first frame has no native skin callback. Restore the authentic
        //visibility only after diagnostic setup, before executing the first full callback.
        System.Reflection.PropertyInfo visible = typeof(ActorState).GetProperty(nameof(ActorState.Visible))!;
        for (int index = 0; index < visibility.Length; index++)
        {
            visible.SetValue(world.Events.Actors[index], visibility[index]);
        }
        world.Events.Step();
        Assert.Contains(world.Events.Actors, actor => actor.Visible && actor.ModelId >= 0);
        Assert.All(world.Events.Scene.ModelParts!.Instances.Where(instance => world.Events.Actors[instance.ObjectId].Visible), instance => Assert.Equal(world.Events.Frame, world.Events.Scene.ModelParts.Draws[instance.ObjectId].Frame));
        Assert.Equal(PlayerTriggerKind.Tutorial, world.NextTrigger.Kind);
    }

    private static JsonElement LiveOwners(GameSession session) => JsonSerializer.SerializeToElement(new { session.State.CharacterVitals, session.State.Economy, session.State.KnownMagic, session.State.CardInventory, session.State.LimitProgress });

    private static (string Directory, GameState State) Source()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original resources are required.");
        using GameAssets assets = new(directory);
        return (directory, CreateField159Source(assets));
    }

    internal static GameState CreateField159Source(GameAssets assets)
    {
        // A fresh diagnostic allocation, not gameplay reconstruction or an old-save migration.
        return GameSession.CreateColdProcess().State with
        {
            Scene = SceneKind.Field,
            FieldId = 159,
            FieldName = "bggate_1",
            WorldControls = NativeWorldControlState.CreateNewGame(),
            WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame(),
            SeeD = NativeSeeDState.CreateNewGame() with { SalaryTable = assets.ReadNativeSalaryTable() },
            EventRandom = NativeEventRandomState.FromColdProcess().ClearSavedStateForNewGame(),
            CharacterVitals = assets.ReadNewGameCharacterVitals(),
            CharacterAppearance = assets.ReadNewGameCharacterAppearance(),
            Economy = assets.ReadNewGameEconomy(),
            InputConfiguration = assets.ReadNewGameInputConfiguration(),
            GlobalRandom = assets.ReadNewGameGlobalRandom(),
            CardInventory = NativeCardInventory.CreateNewGame(),
            ShopHistory = assets.ReadNewGameShopHistory(),
            WeaponRecipes = assets.ReadNewGameWeaponRecipes(),
            ShotAvailability = assets.ReadNewGameShotAvailability(),
            LimitProgress = assets.ReadNewGameLimitProgress(),
            SavedBattleFlags = assets.ReadNewGameSavedBattleFlags(),
            KnownMagic = assets.ReadNewGameKnownMagic(),
            ScannedModels = assets.ReadNewGameScannedModels()
        };
    }

    private static byte[] BrowserProgram(Jsm.Opcode menuOpcode = Jsm.Opcode.MENUTUTO)
    {
        (Jsm.Opcode Opcode, int Parameter)[] operations = [(Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 8), (Jsm.Opcode.LBL, 1), (menuOpcode, 0), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)];
        byte[] bytes = new byte[16 + operations.Length * 4];
        bytes[2] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), (ushort)operations.Length);
        for (int index = 0; index < operations.Length; index++)
        {
            (Jsm.Opcode opcode, int argument) = operations[index];
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16 + index * 4), argument == 0 ? (int)opcode : (int)opcode << 24 | argument);
        }
        return bytes;
    }
}
