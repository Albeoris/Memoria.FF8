using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class FieldChoiceExtensionInstalledTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EditorAddedMagicAnswerReturnsControlAndNativeCancelKeepsTheOriginalPath(bool thirdAnswer)
    {
        string? configured = Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTHORED_CHOICE_PACKAGE");
        Assert.SkipUnless(configured is not null && File.Exists(Path.Combine(configured, NativeModDescriptor.FileName)), "Set MEMORIA_FF8_AUTHORED_CHOICE_PACKAGE to the editor-authored choice package.");
        string source = Path.GetFullPath(configured!);
        NativeModDescriptor descriptor = NativeModDescriptor.Read(Path.Combine(source, NativeModDescriptor.FileName));
        string game = TestResources.GameDirectory;
        string root = TestResources.ArtifactFile(Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        string package = Path.Combine(mods, "Memoria", descriptor.Id);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(package, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1\n");
        ModDirectories locations = new(mods, [mods], Path.Combine(root, "settings"), Path.Combine(root, "legacy-mods"));
        using GameResourceHost resources = new(game, applicationBaseDirectory: root, watch: false, modsDirectory: mods, resourceLanguage: "en", modLocations: locations);
        Assert.True(resources.Mods.Catalog.Packages.Where(entry => entry.Status == ModEffectiveStatus.Active).Select(entry => entry.Id).SequenceEqual([descriptor.RuntimePackageId]),
            string.Join(" | ", resources.Mods.Diagnostics.Select(item => item.Message)));
        LaunchOptions options = new() { GameDirectory = game, ModsDirectory = mods, ResourceLanguage = "en", FieldEditorFreshEntry = true, FieldEditorTargetField = 142 };
        using GameAssets original = new(game);
        FieldWalkmesh walkmesh = original.ReadFieldWalkmesh(142);
        const int pupilX = -1034;
        const int pupilY = -6754;
        const int height = 8341;
        var points = Enumerable.Range(30, 101).Select(distance => (X: pupilX + distance, Y: pupilY, Triangle: FieldPartyTraceGeometry.Resolve(walkmesh, pupilX + distance, pupilY, height)));
        var arrival = points.First(point => point.Triangle is int tri && FieldPartyTraceGeometry.ContainsPoint(walkmesh, tri, point.X, point.Y, height));
        FieldEditorTestState test = new(Story: 620, Party: [0], Bytes: new Dictionary<int, int> { [435] = 0, [1024] = 2, [1028] = 0 },
            Spawn: new(arrival.Triangle!.Value, new(arrival.X, arrival.Y, height), 192));
        GameSession session = FieldEditorStartup.CreateSession(options, test, out SceneEventState? startupScene, resources);
        using GameWorld world = new(session, game, resources: resources.Resources, modelOverrides: resources, readSceneMods: () => resources.SceneMods)
        {
            EditorInitialScene = startupScene,
            EditorInitialParty = FieldEditorStartup.FieldParty(options, test),
            EditorInitialLocalMemory = FieldEditorStartup.EnumerateMemory(test).Where(value => value.Address >= 1024).ToArray()
        };
        world.EnsureField();
        Advance(() => world.Events.IsUserControlEnabled && !world.Events.IsDialogueOpen);
        JsmProgram program = JsmProgram.Read(world.Field!.Jsm);
        int pupil = program.NativeScriptPointers[66].ObjectId;
        Assert.True(world.Events.TalkTo(pupil));
        foreach (int originalMessage in new[] { 66, 67 })
        {
            Advance(() => Dialogue()?.MessageId == originalMessage);
            Assert.True(world.Apply(new(PlayerActionKind.Confirm)).Accepted);
        }
        Advance(() => Dialogue() is { FirstChoice: not null });
        DialogueState question = Dialogue()!;
        Assert.Equal(pupil, question.ObjectId);
        Assert.Equal((0, 2, 0, 1), (question.FirstChoice, question.LastChoice, question.InitialChoice, question.CancelChoice));
        Assert.Contains("Let's follow the rules.", question.Text, StringComparison.Ordinal);
        Assert.False(world.Events.IsUserControlEnabled);
        Assert.True(world.Apply(thirdAnswer ? new(PlayerActionKind.Choose, 2) : new(PlayerActionKind.Cancel)).Accepted);
        if (thirdAnswer)
        {
            Advance(() => Dialogue() is { FirstChoice: null });
            Assert.Contains("All right. See you in class.", Dialogue()!.Text, StringComparison.Ordinal);
            Assert.True(world.Apply(new(PlayerActionKind.Confirm)).Accepted);
        }
        Advance(() => world.Events.IsUserControlEnabled && !world.Events.IsDialogueOpen);
        Assert.Equal(0, session.State.EventMemory.Read(435, 1).Values[0] & 64);

        DialogueState? Dialogue()
        {
            return world.Events.CurrentDialogue is { } dialogue && world.Events.CanReceiveDialogueInput(dialogue) ? dialogue : null;
        }

        void Advance(Func<bool> condition)
        {
            for (int step = 0; step < 700 && !condition(); step++)
            {
                world.Events.Step();
            }
            Assert.True(condition(), $"The choice boundary did not settle on field {world.Events.FieldId}, frame {world.Events.Frame}.");
        }
    }
}
