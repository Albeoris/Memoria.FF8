using System.Text.Json;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events.Tests;

internal static partial class Program
{
    private static void NativeTripleTriadContract()
    {
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        foreach (int card in Enumerable.Range(0, 5))
        {
            cards = cards.Acquire(card, out _);
        }
        int[] raw = [377, 0xDF, 257, 306, 263, 260, 383];
        List<(Jsm.Opcode, int)> talk = [(Jsm.Opcode.LBL, 2), (Jsm.Opcode.PSHI_L, 0), (Jsm.Opcode.POPM_L, 900)];
        talk.AddRange(raw.Select(value => (Jsm.Opcode.PSHN_L, value)));
        talk.AddRange([(Jsm.Opcode.CARDGAME, 0), (Jsm.Opcode.PSHI_L, 0), (Jsm.Opcode.POPM_L, 904), (Jsm.Opcode.PSHI_L, 1), (Jsm.Opcode.POPM_L, 908), (Jsm.Opcode.RET, 8)]);
        byte[] content = SyntheticObjects([2], [[(Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 8)], [(Jsm.Opcode.LBL, 1), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)], talk.ToArray()]);
        (GameSession Session, EventEngine Engine) Create(NativeCardInventory inventory, bool host, int boardSize = 3, bool clockEnabled = false, int? clockSeconds = null)
        {
            NativeWorldControlState controls = NativeWorldControlState.CreateNewGame();
            GameSession fresh = GameSession.CreateColdProcess();
            fresh.StartNewGame();
            fresh.SetGameplayPreferences(fresh.GameplayPreferences with { TripleTriad = new TripleTriadSettings { Width = boardSize, Height = boardSize }, Tuning = fresh.GameplayPreferences.Tuning with { UseTripleTriadTurnClock = clockEnabled } });
            NativeEventMemory memory = clockSeconds is int seconds ? fresh.EventMemory.Write(1020, 2, NativeScalarValue.Exact(seconds)).Write(1022, 1, NativeScalarValue.Exact(5)).Write(1023, 1, NativeScalarValue.Exact(77)) : fresh.EventMemory;
            GameSession session = new(fresh.State with { Scene = SceneKind.Field, FieldId = 600, FieldLoadContext = NativeFieldLoadContext.FromOriginalSave(600), CardInventory = inventory, EventMemory = memory, SeeD = null, WorldControls = controls with { EventFlags104 = controls.EventFlags104 | 0x10 } });
            EventEngine engine = new(session);
            if (host)
            {
                engine.ValidateTripleTriad = _ => null;
            }
            engine.LoadField(600, content, [], nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En);
            engine.Step();
            return (session, engine);
        }
        NativeVibrationEnqueue vibration = NativeVibrationProcessState.FromColdProcess().Enqueue(VibrationProfileCatalog.BuiltIn.Field, 1, 1);
        NativeVibrationProcessState active = vibration.State.Advance(4);
        Require(active.IsPlaying(vibration.Handle) && active.Ports[0].RequestedA != 0, "The card transition control needs an already-running motor profile.");
        foreach (int nativeResult in new[] { -1, 0, 1, 2 })
        {
            (GameSession session, EventEngine engine) = Create(cards, true);
            session.SetVibrationProcess(active);
            Require(engine.TalkTo(0, true), "Native card challenge did not queue talk slot7.");
            engine.Step();
            NativeTripleTriadRequest request = engine.PendingTripleTriad ?? throw new InvalidOperationException("CARDGAME did not suspend for its installed host.");
            Require(session.State.Variables[900] == 1 && request.RawOperands.SequenceEqual(raw) && request.OpponentOwner == 121 && request.NativeRuleMask == 0xDF && request.TradeRule == 1 && request.RareChance == 50 && request.Argument4 == 7 && request.Argument5 == 4 && request.CommonLevelMask == 127 && request.AvailableCards == 5, "CARDGAME changed source operand ordering, cast widths, challenge R0 or deck count.");
            Require(request.Rules.HasFlag(TripleTriadRules.Random | TripleTriadRules.SuddenDeath | TripleTriadRules.Elemental), "Native CARDGAME flags were confused with the pure match enum.");
            Require(!session.VibrationProcess!.IsPlaying(vibration.Handle) && session.VibrationProcess.Ports[0] == new NativeVibrationPort(0, 0, true), "Accepted CARDGAME did not stop the field motors on controller exit.");
            long frame = engine.Frame;
            engine.Step();
            Require(engine.Frame == frame && engine.NextTrigger.Kind == PlayerTriggerKind.TripleTriad && !engine.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted, "CARDGAME did not pause the field clock and ordinary input.");
            JsonElement snapshot = engine.Capture();
            (GameSession restoredSession, EventEngine restored) = Create(cards, true);
            restored.Restore(snapshot);
            Require(JsonElement.DeepEquals(snapshot, restored.Capture()), "Independent CARDGAME restore changed its exact pending owner.");
            JsonObject corrupt = JsonNode.Parse(snapshot.GetRawText())!.AsObject();
            corrupt["Scene"]!["TripleTriadRequest"]!["AvailableCards"] = 6;
            (GameSession _, EventEngine rejected) = Create(cards, true);
            try
            {
                rejected.Restore(JsonSerializer.SerializeToElement(corrupt));
                throw new InvalidOperationException("Changed CARDGAME count was accepted.");
            }
            catch (InvalidDataException)
            {
            }
            int published = 0;
            restored.ReturnFromTripleTriad(nativeResult, () => published++);
            Require(published == 1 && restored.PendingTripleTriad is null && restored.Scene.TripleTriadRequest is null, "CARDGAME did not return exactly once.");
            Require(restoredSession.State.Variables[904] == 5 && restoredSession.State.Variables[908] == nativeResult, "CARDGAME completion lost native R0=count or R1=win/loss/draw/cancel.");
            Require(!restoredSession.VibrationProcess!.IsPlaying(vibration.Handle) && restoredSession.VibrationProcess.Ports[0] == new NativeVibrationPort(0, 0, true), "Returning from the card controller replayed the prior field pulse.");
            Require(restored.Capture().GetProperty("EventMemory").ValueKind != JsonValueKind.Null, "CARDGAME lost canonical event memory.");
        }
        (GameSession _, EventEngine largeBoard) = Create(cards, true, boardSize: 5);
        Require(largeBoard.TalkTo(0, true), "The enlarged board did not queue its card challenge.");
        largeBoard.Step();
        NativeTripleTriadRequest largeRequest = largeBoard.PendingTripleTriad ?? throw new InvalidOperationException("The enlarged board requires only the five configured cards.");
        Require((largeRequest.Width, largeRequest.Height, largeRequest.HandSize, largeRequest.AvailableCards) == (5, 5, 5, 5), "The enlarged board changed the configured hand size.");
        JsonElement largeSnapshot = largeBoard.Capture();
        (GameSession _, EventEngine restoredLargeBoard) = Create(cards, true, boardSize: 5);
        restoredLargeBoard.Restore(largeSnapshot);
        Require(JsonElement.DeepEquals(largeSnapshot, restoredLargeBoard.Capture()), "The enlarged board did not restore its five-card request.");
        foreach (bool gainedCard in new[] { false, true })
        {
            (GameSession session, EventEngine engine) = Create(cards, true);
            Require(engine.TalkTo(0, true), "Rematch fixture did not queue its original challenge.");
            engine.Step();
            NativeCardInventory settled = gainedCard ? cards.Acquire(5, out _) : cards.Transfer(0, 121, out _);
            session.SetCardInventory(settled);
            JsonElement snapshot = engine.Capture();
            (GameSession restoredSession, EventEngine restored) = Create(cards, true);
            restored.Restore(snapshot);
            Require(restored.PendingTripleTriad?.AvailableCards == 5, "Rematch restore changed the historical CARDGAME count.");
            Require(restoredSession.CardInventory!.Cards.SequenceEqual(settled.Cards) && restoredSession.CardInventory.ObtainedRareCards.SequenceEqual(settled.ObtainedRareCards), "Rematch restore lost settled card ownership or acquisition history.");
            Require(Enumerable.Range(0, NativeCardInventory.CardCount).Sum(card => Math.Max(0, restoredSession.CardInventory.AvailableCount(card))) == (gainedCard ? 6 : 4), "Rematch restore reconstructed the original inventory instead of preserving the settlement.");
            Require(JsonElement.DeepEquals(snapshot, restored.Capture()), "Rematch restore changed the suspended field snapshot.");
            restored.ReturnFromTripleTriad(gainedCard ? 0 : 1);
            Require(restoredSession.State.Variables[904] == 5 && restoredSession.State.Variables[908] == (gainedCard ? 0 : 1), "Rematch return replaced historical R0 with the settled inventory count.");
        }
        (GameSession ordinarySession, EventEngine ordinary) = Create(cards, true);
        Require(ordinary.TalkTo(0), "Ordinary talk request failed after the card challenge extension.");
        ordinary.Step();
        Require(ordinarySession.State.Variables[900] == 0, "Ordinary talk inherited the card challenge result bit.");
        ordinary.ReturnFromTripleTriad(-1);
        (GameSession insufficientSession, EventEngine insufficient) = Create(cards.Transfer(0, 121, out _), false);
        insufficientSession.SetVibrationProcess(active);
        Require(insufficient.TalkTo(0, true), "Insufficient deck did not enter the original talk request.");
        insufficient.Step();
        Require(insufficient.PendingTripleTriad is null && insufficientSession.State.Variables[904] == 4 && insufficientSession.State.Variables[908] == 0, "Native fewer-than-five path did not return R0=count/R1=0 without a host.");
        Require(insufficientSession.VibrationProcess!.IsPlaying(vibration.Handle), "A rejected card challenge acquired the card controller's vibration-stop authority.");
        (GameSession _, EventEngine missing) = Create(cards, false);
        Require(missing.TalkTo(0, true), "Missing-host fixture did not queue talk.");
        try
        {
            missing.Step();
            throw new InvalidOperationException("CARDGAME without a host was admitted.");
        }
        catch (EventScriptException)
        {
            JsonElement fiber = missing.Capture().GetProperty("Fibers").EnumerateArray().Single(fiber => fiber.GetProperty("ScriptId").GetInt32() == 2);
            Require(fiber.GetProperty("Position").GetInt32() == missing.LastFault!.Operation && fiber.GetProperty("Stack").GetArrayLength() == 7, "Missing CARDGAME host changed its PC or operands before rejection.");
        }
        foreach (bool clockEnabled in new[] { false, true })
        {
            foreach (bool eligible in new[] { false, true })
            {
                var (session, engine) = Create(eligible ? cards : cards.Transfer(0, 121, out _), eligible, clockEnabled: clockEnabled, clockSeconds: 30);
                Require(engine.TalkTo(0, true), "Clock test did not queue its card challenge.");
                engine.Step();
                TripleTriadClockSetup? expected = clockEnabled && eligible ? new(30, 5) : null;
                Require(engine.PendingTripleTriad?.TurnClock == expected, "The clock did not retain the challenge's authored input.");
                Require((int)session.EventMemory.Read(1020, 2) == (clockEnabled ? 0 : 30) && (int)session.EventMemory.Read(1022, 1) == (clockEnabled ? 0 : 5) && (int)session.EventMemory.Read(1023, 1) == 77, "CARDGAME changed the wrong event bytes.");
            }
        }
        Console.WriteLine("Native CARDGAME: seven DWORDs and BYTE casts, rule adapter, challenge entry, min deck, host suspension, result/cancel, independent restore and rejection PASS.");
    }
}
