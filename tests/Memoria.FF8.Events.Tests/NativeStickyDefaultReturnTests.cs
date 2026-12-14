using System.Text.Json;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events.Tests;

internal static partial class Program
{
    private static void NativeStickyDefaultReturnContract(string gameDirectory)
    {
        using GameAssets assets = new(gameDirectory);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        NativeEconomy economy = assets.ReadNewGameEconomy();
        EventEngine Create(bool requested)
        {
            GameSession session = CreateDirectedLinearTurnSession(vitals, economy);
            EventEngine engine = new(session) { AnimationFrameCount = (_, _) => 4 };
            (Jsm.Opcode, int)[] main = requested
                ? [(Jsm.Opcode.LBL, 1), (Jsm.Opcode.PSHN_L, 1), (Jsm.Opcode.PSHN_L, 18), (Jsm.Opcode.REQ, 1), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)]
                : [(Jsm.Opcode.LBL, 1), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)];
            byte[] content = SyntheticObjects([1, (16 << 7) | 2],
            [
                [(Jsm.Opcode.LBL, 0), (Jsm.Opcode.SETMODEL, 0), (Jsm.Opcode.RET, 8)],
                main,
                [(Jsm.Opcode.LBL, 16), (Jsm.Opcode.RET, 8)],
                [(Jsm.Opcode.LBL, 17), (Jsm.Opcode.RET, 8)],
                [(Jsm.Opcode.LBL, 18), (Jsm.Opcode.RET, 8)]
            ]);
            engine.LoadField(600, content, [], nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En);
            return engine;
        }

        static JsonElement DefaultFiber(EventEngine engine) => engine.Capture().GetProperty("Fibers").EnumerateArray().Single(item => item.GetProperty("ScriptId").GetInt32() == 17);
        EventEngine live = Create(false);
        int returns = 0;
        live.CommandExecuted += command =>
        {
            if (command is { ObjectId: 1, ScriptId: 17, Name: "RET" })
            {
                returns++;
            }
        };
        live.Step();
        live.Step();
        JsonElement first = DefaultFiber(live);
        int pc = first.GetProperty("Position").GetInt32();
        Require(returns == 16 && first.GetProperty("NativeDefaultReturnAliasDepth").GetSByte() == 127 && !first.GetProperty("Complete").GetBoolean(), "Sticky RET did not use the unchanged PC and sixteen-operation signed depth wrap.");
        Require(first.GetProperty("Results").EnumerateObject().Count() == 0 && !first.TryGetProperty("NativeDoorSavedResults", out _), "Sticky RET invented a requested frame or concrete result values.");
        JsonElement fork = live.Capture();
        EventEngine copy = Create(false);
        copy.Restore(fork);
        live.Step();
        copy.Step();
        JsonElement next = DefaultFiber(live);
        Require(returns == 32 && next.GetProperty("Position").GetInt32() == pc && next.GetProperty("NativeDefaultReturnAliasDepth").GetSByte() == -1 && JsonElement.DeepEquals(live.Capture(), copy.Capture()), "Sticky RET position, signed depth, or independent restore diverged.");

        JsonNode malformed = JsonNode.Parse(fork.GetRawText())!;
        malformed["Fibers"]!.AsArray().Single(item => item!["ScriptId"]!.GetValue<int>() == 17)!["NativeDefaultReturnAliasDepth"] = 126;
        try
        {
            copy.Restore(JsonSerializer.SerializeToElement(malformed));
            throw new InvalidOperationException("An impossible retained alias depth passed validation.");
        }
        catch (InvalidDataException)
        {
        }

        EventEngine FirstActor()
        {
            GameSession session = CreateDirectedLinearTurnSession(vitals, economy);
            EventEngine engine = new(session) { AnimationFrameCount = (_, _) => 4 };
            byte[] content = SyntheticObjects([1, (16 << 7) | 1],
            [
                [(Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 8)],
                [(Jsm.Opcode.LBL, 1), (Jsm.Opcode.RET, 8)],
                [(Jsm.Opcode.LBL, 16), (Jsm.Opcode.SETMODEL, 0), (Jsm.Opcode.RET, 8)],
                [(Jsm.Opcode.LBL, 17), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)]
            ]);
            engine.LoadField(600, content, [], nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En);
            return engine;
        }

        EventEngine leading = FirstActor();
        leading.Step();
        leading.Step();
        JsonElement checkpoint = leading.Capture();
        JsonElement leadingFiber = checkpoint.GetProperty("Fibers").EnumerateArray().Single(item => item.GetProperty("ScriptId").GetInt32() == 1);
        Require(leadingFiber.GetProperty("NativeDefaultReturnAliasDepth").GetSByte() == 127 && !leadingFiber.GetProperty("Complete").GetBoolean(), "The first native actor lost its sticky RET8 or signed alias depth.");
        EventEngine restored = FirstActor();
        restored.Restore(checkpoint);
        leading.Step();
        restored.Step();
        Require(JsonElement.DeepEquals(leading.Capture(), restored.Capture()), "The first actor's default return diverged after restoring its aliased depth.");

        EventEngine consumer = Create(true);
        try
        {
            consumer.Step();
            consumer.Step();
            throw new InvalidOperationException("An actor with an admitted request silently lost its actual result-bank values.");
        }
        catch (EventScriptException exception) when (exception.Message.Contains("actual requested LBL frame", StringComparison.Ordinal))
        {
        }
    }
}
