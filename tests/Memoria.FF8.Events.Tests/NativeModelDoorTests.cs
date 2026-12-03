using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events.Tests;

internal static partial class Program
{
    private static void NativeModelDoorContract(string gameDirectory)
    {
        using GameAssets assets = new(gameDirectory);
        FieldAssets field = assets.LoadField(919);
        FieldModel model = field.Models[13];
        NativeModelPartsDefinition definition = model.NativeParts!;
        EventEngine Create((Jsm.Opcode, int)[] main, bool provider = true, bool peer = false, NativeModelPartsDefinition? originalParts = null)
        {
            List<(Jsm.Opcode, int)[]> scripts = [[(Jsm.Opcode.LBL, 0), (Jsm.Opcode.SETMODEL, 13), (Jsm.Opcode.RET, 8)], main];
            if (peer)
            {
                scripts.Add([(Jsm.Opcode.LBL, 8), (Jsm.Opcode.SETMODEL, 13), (Jsm.Opcode.RET, 8)]);
                scripts.Add([(Jsm.Opcode.LBL, 9), (Jsm.Opcode.UNUSE, 0), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)]);
            }
            GameSession session = GameSession.CreateColdProcess();
            session.StartNewGame();
            session.InitializeNewGameCharacterVitals(assets.ReadNewGameCharacterVitals());
            session.InitializeNewGameEconomy(assets.ReadNewGameEconomy());
            EventEngine engine = new(session)
            {
                AnimationFrameCount = field.GetAnimationFrameCount,
                ReadNativeModelParts = provider ? id => id == 13 ? originalParts ?? definition : null : null
            };
            engine.LoadField(600, SyntheticObjects(peer ? [1, (8 << 7) | 1] : [1], scripts), [], nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En);
            return engine;
        }
        (Jsm.Opcode, int)[] commands = [(Jsm.Opcode.LBL, 1), (Jsm.Opcode.PSHN_L, 1), (Jsm.Opcode.MODELDOOROPEN, 0), (Jsm.Opcode.PSHN_L, 2), (Jsm.Opcode.MODELDOORCLOSE, 0), (Jsm.Opcode.PSHN_L, 77), (Jsm.Opcode.POPM_L, 6000), (Jsm.Opcode.PSHN_L, 30), (Jsm.Opcode.WAIT, 0), (Jsm.Opcode.PSHN_L, 1), (Jsm.Opcode.MODELDOORCLOSE, 0), (Jsm.Opcode.PSHN_L, 88), (Jsm.Opcode.POPM_L, 6001), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)];
        (Jsm.Opcode, int)[] idleScript = [(Jsm.Opcode.LBL, 1), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)];
        EventEngine idle = Create(idleScript);
        idle.Step();
        idle.Step();
        IReadOnlyDictionary<int, Vector3> empty = idle.GetNativeModelPartTranslations(0)!;
        long allocationStart = GC.GetAllocatedBytesForCurrentThread();
        bool heldEmpty = true;
        for (int draw = 0; draw < 256; draw++)
        {
            heldEmpty &= ReferenceEquals(empty, idle.GetNativeModelPartTranslations(0));
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
        Require(empty.Count == 0 && heldEmpty && allocated == 0, $"Idle native model draws rebuilt a skin state or allocated {allocated} bytes.");

        EventEngine live = Create(commands);
        live.Step();
        Require(live.Scene.ModelParts?.Resources[13].Translations.Count == 0, "Normal model registration did not execute flags-only allocation.");
        live.Step();
        Require(CapturedVariables(live.Capture()).GetProperty("6000").GetInt32() == 77 && live.Scene.ModelParts!.Resources[13].Translations[1].TargetX == 32 && live.Scene.ModelParts.Resources[13].Translations[1].TargetZ == 207, "Model-door return2 or busy request drop changed the original command contract.");
        Require(live.GetNativeModelPartTranslations(0)![1] == new Vector3(1, 0, 6) && live.Scene.ModelParts!.Resources[13].Translations[1].Counter == 2, "Command callback did not produce the counter1 skin sample before advancing to2.");
        NativeModelPartDraw activeDraw = live.Scene.ModelParts!.Draws[0];
        NativeModelPartTranslation recorded = activeDraw.SampleState.Translations[1];
        activeDraw.SampleState.Translations[1] = recorded with { TargetX = 64 };
        Require(live.GetNativeModelPartTranslations(0)![1] == new Vector3(2, 0, 6), "Same-tick skin translation read hid an in-place sample edit.");
        activeDraw.SampleState.Translations[1] = recorded;
        NativeFieldModelPartsState bank = live.Scene.ModelParts!;
        NativeModelPartTranslation physical = bank.Resources[13].Translations[1];
        bank.Resources[13].Translations[1] = physical with { TargetX = 64 };
        Require(live.GetNativeModelPartTranslations(0)![1] == new Vector3(1, 0, 6), "A physical part edit changed the executed draw sample.");
        bank.Resources[13].Translations[1] = physical;
        NativeFieldModelInstance instance = bank.Instances[0];
        bank.Instances[0] = instance with { ModelId = 12 };
        try
        {
            live.GetNativeModelPartTranslations(0);
            throw new InvalidOperationException("An in-place registration mismatch returned the previous model's draw sample.");
        }
        catch (NotSupportedException)
        {
        }
        bank.Instances[0] = instance;
        Require(live.GetNativeModelPartTranslations(0)![1] == new Vector3(1, 0, 6), "Restoring the live registration did not restore the draw sample.");
        JsonObject legacyActive = JsonNode.Parse(live.Capture().GetRawText())!.AsObject();
        legacyActive["LegacyModelPresentation"] = new JsonObject { ["Version"] = 1 };
        JsonNode legacyActiveDraw = legacyActive["Scene"]!["ModelParts"]!["Draws"]!["0"]!;
        legacyActiveDraw["SampleState"]!["Translations"] = new JsonObject();
        legacyActiveDraw["LegacySkinTranslations"] = new JsonObject { ["1"] = new JsonObject { ["X"] = 1, ["Y"] = 0, ["Z"] = 6 } };
        EventEngine reconstructedActive = Create(commands);
        reconstructedActive.Restore(JsonSerializer.SerializeToElement(legacyActive));
        Require(reconstructedActive.GetNativeModelPartTranslations(0)![1] == new Vector3(1, 0, 6) && reconstructedActive.Scene.ModelParts!.Draws[0].SampleState.Translations[1].Counter == 1 && reconstructedActive.Scene.ModelParts.Resources[13].Translations[1].Counter == 2, "Historical active draw did not resolve its prior native sample separately from live progression.");

        for (int tick = 0; tick < 9; tick++)
        {
            live.Step();
        }
        JsonElement saved = live.Capture();
        EventEngine restored = Create(commands);
        restored.Restore(saved);
        for (int tick = 0; tick < 50; tick++)
        {
            JsonElement before = live.Capture();
            Vector3[] first = model.Pose(0, 0, skinTranslations: live.GetNativeModelPartTranslations(0));
            Vector3[] second = model.Pose(0, 0, skinTranslations: live.GetNativeModelPartTranslations(0));
            Require(first.SequenceEqual(second) && JsonElement.DeepEquals(before, live.Capture()), "Repeated model rendering mutated native callback state.");
            live.Step();
            restored.Step();
            Require(JsonElement.DeepEquals(live.Capture(), restored.Capture()), "Native model-part restore changed later callback samples or command completion.");
        }
        Require(live.Scene.ModelParts!.Resources[13].Translations[1].Mode == 4 && live.Scene.ModelParts.Resources[13].Translations[1].TargetX == 0 && live.Scene.ModelParts.Resources[13].Translations[1].TargetZ == 0 && live.GetNativeModelPartTranslations(0)![1] == Vector3.Zero, "Model-door close failed retained target subtraction or persistent terminal placement.");

        (Jsm.Opcode, int)[] open = [(Jsm.Opcode.LBL, 1), (Jsm.Opcode.PSHN_L, 1), (Jsm.Opcode.MODELDOOROPEN, 0), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)];
        EventEngine shared = Create(open, peer: true);
        shared.Step();
        shared.Step();
        Require(shared.Scene.ModelParts!.Resources.Count == 1 && shared.Scene.ModelParts.Instances.Length == 2 && !shared.Actors[1].Active && shared.GetNativeModelPartTranslations(0)![1] == new Vector3(1, 0, 6) && shared.GetNativeModelPartTranslations(1)![1] == new Vector3(2, 0, 13) && shared.Scene.ModelParts.Resources[13].Translations[1].Counter == 3, "Registered shared-resource instances did not tick in order independently of UNUSE.");

        foreach (bool known in new[] { true, false })
        {
            (Jsm.Opcode, int)[] invalid = [(Jsm.Opcode.LBL, 1), (Jsm.Opcode.PSHN_L, known ? 257 : 1), (Jsm.Opcode.MODELDOOROPEN, 0), (Jsm.Opcode.PSHN_L, 99), (Jsm.Opcode.POPM_L, 6000), (Jsm.Opcode.RET, 8)];
            EventEngine blocked = Create(invalid, provider: known);
            blocked.Step();
            JsonElement before = blocked.Capture().GetProperty("Scene").GetProperty("ModelParts");
            try
            {
                blocked.Step();
                throw new InvalidOperationException("Model-door command accepted an unsupported selector/resource.");
            }
            catch (EventScriptException)
            {
            }
            JsonElement failed = blocked.Capture();
            JsonElement fiber = failed.GetProperty("Fibers").EnumerateArray().Single(item => item.GetProperty("ScriptId").GetInt32() == 1);
            Require(blocked.LastFault?.Opcode == "MODELDOOROPEN" && fiber.GetProperty("Position").GetInt32() == blocked.LastFault.Operation && fiber.GetProperty("Stack")[0].GetInt32() == (known ? 257 : 1) && !CapturedVariables(failed).TryGetProperty("6000", out _) && JsonElement.DeepEquals(before, failed.GetProperty("Scene").GetProperty("ModelParts")), "Model-door refusal changed PC, operands, memory or physical part rows.");
        }
        JsonNode malformed = JsonNode.Parse(saved.GetRawText())!;
        malformed["Scene"]!.AsObject().Remove("ModelParts");
        EventEngine fresh = Create(commands);
        fresh.Step();
        JsonElement unchanged = fresh.Capture();
        try
        {
            fresh.Restore(JsonSerializer.SerializeToElement(malformed));
            throw new InvalidOperationException("Native model restore accepted an old missing owner.");
        }
        catch (JsonException)
        {
        }
        Require(JsonElement.DeepEquals(unchanged, fresh.Capture()), "Missing model-part owner refusal partially mutated the VM.");
        Action<JsonNode>[] corruptions =
        [
            snapshot => snapshot["Scene"]!["ModelParts"]!["Draws"]!.AsObject().Remove("0"),
            snapshot => snapshot["Scene"]!["ModelParts"]!["Draws"]!["0"]!["Frame"] = saved.GetProperty("Frame").GetInt64() - 1,
            snapshot => snapshot["Scene"]!["ModelParts"]!["Draws"]!["0"]!["ModelId"] = 0,
            snapshot => snapshot["Scene"]!["ModelParts"]!["Draws"]!["0"]!["SampleState"]!["Translations"]!["1"]!["StartX"] = 0.5,
            snapshot => snapshot["Scene"]!["ModelParts"]!["Draws"]!["0"]!["SampleState"]!["Translations"]!["1"]!["TargetZ"] = 100000,
            snapshot => snapshot["Scene"]!["ModelParts"]!["Draws"]!["0"]!["SampleState"]!["Translations"]!.AsObject().Remove("1"),
            snapshot => snapshot["Scene"]!["ModelParts"]!["Instances"]![0] = null,
            snapshot => snapshot["Scene"]!["ModelParts"]!["Resources"]!["13"] = null,
            snapshot => snapshot["Scene"]!["ModelParts"]!["Resources"]!["13"]!["Translations"]!["1"]!["Mode"] = 3,
            snapshot => snapshot["Scene"]!["ModelParts"]!["Resources"]!["13"]!["Translations"]!["1"]!["TargetZ"] = 100000
        ];
        foreach (Action<JsonNode> corrupt in corruptions)
        {
            JsonNode invalid = JsonNode.Parse(saved.GetRawText())!;
            corrupt(invalid);
            try
            {
                fresh.Restore(JsonSerializer.SerializeToElement(invalid));
                throw new InvalidOperationException("Native model restore accepted a missing, malformed or obsolete skin/body sample.");
            }
            catch (Exception exception) when (exception is InvalidDataException or JsonException)
            {
            }
            Require(JsonElement.DeepEquals(unchanged, fresh.Capture()), "Malformed native model restore partially mutated the VM.");
        }
        EventEngine missingDraw = Create(open);
        missingDraw.Step();
        missingDraw.Scene.ModelParts!.Draws.Remove(0);
        try
        {
            missingDraw.GetNativeModelPartTranslations(0);
            throw new InvalidOperationException("Missing executed native skin sample silently rendered base geometry.");
        }
        catch (NotSupportedException)
        {
        }
        short[] overlappingPart = definition.Parts[2].Words.ToArray();
        overlappingPart[0] = 1;
        NativeModelPartsDefinition[] overlappingDefinitions =
        [
            definition with { Parts = [definition.Parts[0], definition.Parts[1], new NativeModelPartDefinition(overlappingPart)] },
            definition with { SkinBindings = [definition.SkinBindings[0], definition.SkinBindings[1], definition.SkinBindings[2] with { FirstVertex = 990 }] }
        ];
        foreach (NativeModelPartsDefinition overlap in overlappingDefinitions)
        {
            EventEngine blocked = Create(open, originalParts: overlap);
            blocked.Step();
            JsonElement before = blocked.Capture().GetProperty("Scene").GetProperty("ModelParts");
            try
            {
                blocked.Step();
                throw new InvalidOperationException("Native model translation silently merged overlapping part geometry.");
            }
            catch (EventScriptException)
            {
            }
            JsonElement failed = blocked.Capture();
            JsonElement fiber = failed.GetProperty("Fibers").EnumerateArray().Single(item => item.GetProperty("ScriptId").GetInt32() == 1);
            Require(blocked.LastFault?.Opcode == "MODELDOOROPEN" && fiber.GetProperty("Position").GetInt32() == blocked.LastFault.Operation && fiber.GetProperty("Stack")[0].GetInt32() == 1 && JsonElement.DeepEquals(before, failed.GetProperty("Scene").GetProperty("ModelParts")), "Overlapping native geometry refusal changed PC, operands or physical rows.");
        }
        JsonObject legacyIdle = JsonNode.Parse(idle.Capture().GetRawText())!.AsObject();
        legacyIdle["LegacyModelPresentation"] = new JsonObject { ["Version"] = 1 };
        legacyIdle["Scene"]!["ModelParts"] = null;
        legacyIdle["Actors"]![0]!["NativeAnimationHeader"] = null;
        legacyIdle["Actors"]![0]!["NativeAnimationBackup"] = null;
        foreach (bool withInvalidMarker in new[] { false, true })
        {
            JsonObject invalid = (JsonObject)legacyIdle.DeepClone();
            if (withInvalidMarker)
            {
                invalid["LegacyModelPresentation"]!["Version"] = 2;
            }
            else
            {
                invalid.Remove("LegacyModelPresentation");
            }
            JsonElement beforeInvalidMigration = idle.Capture();
            try
            {
                idle.Restore(JsonSerializer.SerializeToElement(invalid));
                throw new InvalidOperationException("A current or corrupt migration shape silently recovered a missing native model bank.");
            }
            catch (InvalidDataException)
            {
            }
            Require(JsonElement.DeepEquals(beforeInvalidMigration, idle.Capture()), "Invalid historical model input mutated the native VM.");
        }
        EventEngine reconstructedIdle = Create(idleScript);
        reconstructedIdle.Restore(JsonSerializer.SerializeToElement(legacyIdle));
        Require(reconstructedIdle.Actors[0].RenderModelId == 13 && reconstructedIdle.GetNativeModelPartTranslations(0)!.Count == 0 && reconstructedIdle.Scene.ModelParts!.Draws[0].Origin == NativeModelPartDrawOrigin.SnapshotReconstruction, "A historical model-less bank did not recover current presentation from installed model 13.");

        JsonObject legacySettled = JsonNode.Parse(live.Capture().GetRawText())!.AsObject();
        legacySettled["LegacyModelPresentation"] = new JsonObject { ["Version"] = 1 };
        JsonNode legacyDraw = legacySettled["Scene"]!["ModelParts"]!["Draws"]!["0"]!;
        legacyDraw["SampleState"]!["Translations"] = new JsonObject();
        legacyDraw["LegacySkinTranslations"] = new JsonObject { ["1"] = new JsonObject { ["X"] = 0, ["Y"] = 0, ["Z"] = 0 } };
        EventEngine reconstructedSettled = Create(commands);
        reconstructedSettled.Restore(JsonSerializer.SerializeToElement(legacySettled));
        Require(reconstructedSettled.Scene.ModelParts!.Resources[13].Translations[1] == live.Scene.ModelParts!.Resources[13].Translations[1] && reconstructedSettled.GetNativeModelPartTranslations(0)![1] == Vector3.Zero, "A settled historical door lost its live translation or retained rendered position.");
        Require(!ReferenceEquals(reconstructedSettled.Scene.ModelParts!.Resources[13], reconstructedSettled.Scene.ModelParts.Draws[0].SampleState), "Historical draw fallback shares the live translation owner.");
        EventEngine reconstructedAgain = Create(commands);
        JsonElement reconstructed = reconstructedSettled.Capture();
        Require(!reconstructed.TryGetProperty("LegacyModelPresentation", out _), "A converted native model save retained the compatibility input marker.");
        reconstructedAgain.Restore(reconstructed);
        reconstructedAgain.Step();
        reconstructedSettled.Step();
        Require(JsonElement.DeepEquals(reconstructedAgain.Capture(), reconstructedSettled.Capture()), "A converted native model snapshot changed after cold restore and the next callback.");

        EventEngine changedModel = Create([(Jsm.Opcode.LBL, 1), (Jsm.Opcode.SETMODEL, 14), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)]);
        changedModel.Step();
        changedModel.Step();
        Require(changedModel.Scene.ModelParts!.Instances[0].ModelId == 13 && changedModel.Actors[0].ModelId == 14, "SETMODEL silently replaced the retained native instance registration.");
        Require(changedModel.Actors[0].RenderModelId == 13 && changedModel.GetNativeModelPartTranslations(0) is not null, "Draw projection must use the registered resource after the script updates the model word.");
    }
}
