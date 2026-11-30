using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeRepeatedInputTests
{
    [Fact]
    public void OriginalBoundedLoopCountsSeparatePhysicalPresses()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeRepeatedInputTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(197, original.FieldId);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("native-repeated-input");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        ScriptedInputQuery query = new(5, 64, 838, "KEYON", 128);
        ScriptedInputMetadata input = Assert.IsType<ScriptedInputMetadata>(world.Events.DiscoverObservedScriptedInput([query]));
        Assert.Null(world.Events.ReadNativeRepeatedPressLoop(query with { Operation = 839 }));
        JsmProgram program = JsmProgram.Read(world.Field!.Jsm);
        EventScript script = program.Objects[5].Scripts.Single(value => value.Id == 64);
        Assert.True(world.Events.IsAtScriptedInputLoop(5, 64, 833, 849), "The exact restored fiber must own the original repeat loop.");
        Assert.True(world.Events.ReadNativeRepeatedPressLoop(query) is not null, string.Join("; ", Enumerable.Range(833, 21).Select(index => $"{index} {program.Operations[index].Opcode}/{program.Operations[index].Parameter} reachable={script.ContainsOperation(index)}")));
        NativeRepeatedPressLoop initial = Assert.IsType<NativeRepeatedPressLoop>(world.Events.ReadNativeRepeatedPressLoop(query));
        Assert.Equal(400, initial.Limit);
        AutoPlayController controller = new(session, () => world, _ => throw new InvalidOperationException("Repeated input must not restore a checkpoint."), output);
        List<long> presses = [];
        world.Events.CommandExecuted += command =>
        {
            if (command.ObjectId == query.ObjectId && command.ScriptId == query.ScriptId && command.Operation == query.Operation && ((world.Events.ButtonInput?.Pressed ?? 0) & 128) != 0)
            {
                presses.Add(world.Events.Frame);
            }
        };

        Assert.True(controller.TryDriveNativeRepeatedPress(input, allowControlled: false));

        Assert.Null(world.Events.ReadNativeRepeatedPressLoop(query));
        Assert.InRange(initial.Presses + presses.Count, 50, 200);
        Assert.All(presses.Zip(presses.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 2));
        Assert.Equal(0, session.State.FieldButtonInput!.PhysicalHeld);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
    }
}
