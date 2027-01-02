using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed class EditorSceneAuthoringTests
{
    [Fact]
    public void ReadsMagicRequestAndBothOriginalChoicePaths()
    {
        using GameAssets assets = InstalledClassic();
        EditorField field = new(assets, 142);
        EditorScene scene = Assert.Single(field.ReadScenes(), entry => entry.Key == "Control_66_3110");
        EditorSceneStep[] steps = field.ReadSceneSteps(scene, scene.Entry).ToArray();
        EditorSceneStep choice = Assert.Single(steps, step => step.Kind == EditorSceneStepKind.Choice);
        Assert.Equal(70, choice.Message);
        Assert.Equal(new[] { 0, 1, 0, 1 }, choice.Choice);
        EditorSceneStep parallel = Assert.Single(steps, step => step.Recipient?.Pointer.Index == 4);
        EditorSceneStep wait = Assert.Single(steps, step => step.Recipient?.Pointer.Index == 72);
        Assert.Equal(EditorRequestWait.Continue, parallel.Request);
        Assert.Equal(EditorRequestWait.Returned, wait.Request);
        Assert.Contains(wait.Operation, field.ReadChoiceOutcome(scene, choice, 0)!);
        Assert.DoesNotContain(wait.Operation, field.ReadChoiceOutcome(scene, choice, 1)!);
        Assert.Contains(scene.Exits[0], field.ReadChoiceOutcome(scene, choice, 1)!);
        Assert.Contains(field.ReadScenes(), entry => !entry.Discovered && entry.Entry.ObjectName == "dic" && entry.Entry.Slot == 1);
    }

    [Fact]
    public void SearchFindsDialogueOfTheCalledRoleAndTheLocalizedAuthoredAction()
    {
        using GameAssets assets = InstalledClassic();
        EditorField field = new(assets, 142);
        EditorDocument selected = new(field, null);
        EditorScene magic = field.ReadScenes().Single(scene => scene.Key == "Control_66_3110");
        var entry = field.ReadSceneSteps(magic, magic.Entry).Select(step => step.Message).ToHashSet();
        EditorSceneStep target = magic.Participants.SelectMany(owner => field.ReadSceneSteps(magic, owner))
            .First(step => step.Message is int id && !entry.Contains(id) && field.BankText[id].Length > 10);
        string query = field.BankText[target.Message!.Value].Replace("{End}", "", StringComparison.Ordinal).Replace("{Line}", "\n", StringComparison.Ordinal);
        query = System.Text.RegularExpressions.Regex.Replace(query, @"\{Char ([^{}]+)\}", "$1");
        EditorWindow.SceneChoice? choice = EditorWindow.MatchScene(selected, new("Magic", magic), query);
        Assert.Equal(target.Operation, choice?.Step?.Operation);
        Assert.Equal(target.Owner, choice?.Step?.Owner);
        EditorSourceMap map = EditorSourceMap.Read(selected, true, out _);
        EditorSourceTarget? role = map.Target(map.Offset(target.Operation)!.Value);
        Assert.Equal(target.Owner.Pointer.Index, role?.Script);
        Assert.Equal(target.Operation, role?.Operation);

        selected.SetDialogueBank("line", new Dictionary<string, string> { ["en"] = "Hello", ["ru"] = "Добро пожаловать!" });
        const string source = "# Greeting\nwait 4\nsay line";
        FieldScriptEdit edit = field.Insert(magic.Entry.Pointer.Index, magic.Start, EditorSceneActions.Parse(source)) with { Title = "Greeting", AuthoringSource = source };
        Assert.Equal(2, EditorWindow.MatchScene(selected, new("Greeting", magic, edit), "пожаловать")?.Line);
    }

    [Fact]
    public void ReopensSemanticActionsWithStableTextAndRewritesOnlyOneCommand()
    {
        using GameAssets assets = InstalledClassic();
        using TemporaryFolder folder = new();
        EditorField field = new(assets, 226);
        EditorMod mod = EditorMod.Create(folder.Path, "scene-workshop", "Workshop");
        EditorDocument document = new(field, mod);
        EditorHandler handler = field.Handlers.Single(item => item.Pointer.Index == 60);
        const string authored = "ask query 1 2 1 2\nbattle 61 0\ngive-card 35";
        document.SetDialogueBank("query", new Dictionary<string, string> { ["en"] = "Ready?\nYes\nLater", ["ru"] = "Готов?\nДа\nПозже" });
        document.SetEpisode(handler, 558, 0, "Meet the cadets", EditorSceneActions.Parse(authored), authoringSource: authored);
        document.Save();
        EditorDocument reopened = new(field, EditorMod.Open(mod.Directory));
        FieldScriptEdit edit = Assert.Single(reopened.ActiveEdits);
        Assert.Equal(authored, EditorSceneActions.Format(edit.Actions, edit.AuthoringSource));
        string changed = authored.Replace("give-card 35", "give-card 36", StringComparison.Ordinal);
        reopened.SetEpisode(handler, edit.Operation, edit.Expect.Count, edit.Title!, EditorSceneActions.Parse(changed), edit, changed);
        reopened.Save();
        EditorDocument final = new(field, mod);
        FieldScriptEdit newEdit = Assert.Single(final.ActiveEdits);
        Assert.Equal(changed, EditorSceneActions.Format(newEdit.Actions, newEdit.AuthoringSource));
        Assert.Contains(newEdit.Actions, action => action.Text == "query");
        Assert.Contains(newEdit.Actions, action => action.Opcode == "BATTLE");
        Assert.Equal(reopened.Patch.Dialogue["query"]["ru"], final.Patch.Dialogue["query"]["ru"]);
    }

    [Fact]
    public void PackageNpcSurvivesNativeSourceEditsAndKeepsSymbolicCalls()
    {
        using GameAssets assets = InstalledClassic();
        using TemporaryFolder folder = new();
        EditorField field = new(assets, 226);
        EditorDocument document = new(field, EditorMod.Create(folder.Path, "hall-duty", "Hall duty"));
        document.SetDialogueBank("greeting", new Dictionary<string, string> { ["en"] = "Please carry on." });
        document.SetNpc(new()
        {
            Name = "duty",
            DisplayName = "Hall monitor",
            Model = new() { ModelId = 10, IdleAnimation = 0, WalkAnimation = 1, RunAnimation = 2 },
            Placement = new() { Triangle = 186, X = 1234, Y = 76, Z = -242, Direction = 192 }
        });
        document.SetNpcHandler("duty", new() { Name = "talk", Event = FieldScriptActorEvent.Talk, Actions = EditorSceneActions.Parse("say greeting") });
        EditorHandler original = field.Handlers.Single(item => item.Pointer.Index == 60);
        string commands = "request-actor try duty talk 4";
        document.SetEpisode(original, 558, 0, "Ask the monitor", EditorSceneActions.Parse(commands), authoringSource: commands);
        document.Save();
        EditorSourceMap map = EditorSourceMap.Read(document, false, out string source);
        int start = map.ActorOffset("duty")!.Value;
        Assert.Equal("duty", map.ActorName(map.Target(start)!.Script));
        Assert.Equal("Ask the monitor", map.Target(map.Offset(558, true)!.Value)?.Edit?.Title);
        Assert.Equal(558, map.Target(map.Offset(558)!.Value)?.Operation);
        document.ReplaceCode(source);
        Assert.False(document.IsDirty);
        const string route = "MoveTo(x: Negate(231), y: Negate(27), z: Negate(242), stopDistance: 0)";
        Assert.Contains(route, source, StringComparison.Ordinal);
        document.ReplaceCode(source.Replace(route, route.Replace("231", "213", StringComparison.Ordinal), StringComparison.Ordinal));
        Assert.Contains(document.ActiveEdits.SelectMany(edit => edit.Actions), action => action.Call?.Actor == "duty" && action.Call.Handler == "talk");
        Assert.Throws<InvalidDataException>(() => document.RemoveNpc("duty"));
        Assert.Equal("duty", Assert.Single(document.Compile().Actors).Name);
        document.Save();
        EditorDocument reopened = new(field, document.Mod);
        Assert.Equal("Hall monitor", Assert.Single(reopened.Npcs).DisplayName);
        Assert.Equal("greeting", Assert.Single(Assert.Single(Assert.Single(reopened.Npcs).Handlers).Actions, action => action.Text is not null).Text);
        Assert.Contains("Negate(213)", reopened.Source(false), StringComparison.Ordinal);
        Assert.Contains(route, reopened.Source(true), StringComparison.Ordinal);
    }

    [Fact]
    public void TransfersAProvedRouteAnchorIntoTheDifferentJapaneseScriptDirectory()
    {
        string? remastered = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(remastered), "Set MEMORIA_FF8_REMASTERED_GAME_DIR to the installed six-language field resources.");
        using GameAssets classic = InstalledClassic();
        using IResourceSource source = GameDataSourceFactory.Open(remastered!, null, "ja");
        using GameAssets japanese = new(remastered!, resources: new ResourceService(source));
        using TemporaryFolder folder = new();
        EditorMod mod = EditorMod.Create(folder.Path, "reanchor", "Reanchor");
        EditorDocument english = new(new(classic, 226), mod);
        EditorSite route = english.Field.Sites.Single(site => site.Kind == EditorSiteKind.Move && site.Operation == 549);
        english.SetValues(route, [-201, -27, -242, 0]);
        english.SetDialogueBank("sharedReply", new Dictionary<string, string> { ["en"] = "Wait here.", ["ja"] = "ここで待って。" });
        EditorHandler speaker = english.Field.Handlers[route.ScriptPointer];
        english.SetEpisode(speaker, route.Operation + 1, 0, "Speak after moving", EditorSceneActions.Parse("say sharedReply"), authoringSource: "say sharedReply");
        english.Save();
        EditorDocument target = new(new(japanese, 226), mod);
        Assert.False(target.HasCurrentVariant);
        IReadOnlyList<FieldScriptEdit> transferred = target.PrepareVariant(english);
        FieldScriptEdit moved = Assert.Single(transferred, edit => edit.Expect.Count > 0);
        Assert.NotEqual(english.ActiveEdits[0].Operation, moved.Operation);
        Assert.NotEqual(english.ActiveEdits[0].ScriptPointer, moved.ScriptPointer);
        target.SetVariant(transferred);
        FieldScriptEdit reply = Assert.Single(target.ActiveEdits, edit => edit.Title == "Speak after moving");
        Assert.Equal("say sharedReply", EditorSceneActions.Format(reply.Actions, reply.AuthoringSource));
        target.SetAuthoredText("sharedReply", "ja", "そこで待っていて。");
        target.Save();
        EditorDocument retained = new(english.Field, mod);
        EditorDocument japaneseDraft = new(target.Field, mod);
        Assert.True(retained.HasCurrentVariant);
        Assert.True(japaneseDraft.HasCurrentVariant);
        Assert.Equal("Wait here.{End}", retained.Patch.Dialogue["sharedReply"]["en"]);
        Assert.Equal("そこで待っていて。{End}", japaneseDraft.Patch.Dialogue["sharedReply"]["ja"]);
    }

    private static GameAssets InstalledClassic()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") ?? Environment.GetEnvironmentVariable("FF8_GAME_DIRECTORY");
        Assert.SkipUnless(Directory.Exists(directory), "Set MEMORIA_FF8_GAME_DIR to an installed English FFVIII Classic game.");
        return new(directory!);
    }

    private sealed class TemporaryFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("memoria-scene-authoring-").FullName;

        public void Dispose() => Directory.Delete(Path, true);
    }
}
