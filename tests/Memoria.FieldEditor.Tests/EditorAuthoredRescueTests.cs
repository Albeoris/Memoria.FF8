using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor.Tests;

public sealed partial class EditorAuthoredRescueTests
{
    [Fact]
    public void AuthorsAndReopensBothRescueFieldsAcrossInstalledResources()
    {
        string? localized = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR") ?? Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_DIR");
        Assert.SkipUnless(Directory.Exists(localized), "Set MEMORIA_FF8_REMASTERED_GAME_DIR to the installed six-language field resources.");
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_EDITOR_AUTHORED_MODS_DIR");
        DirectoryInfo? temporary = output is null ? Directory.CreateTempSubdirectory("memoria-authored-rescue-") : null;
        try
        {
            EditorMod mod = EditorMod.Create(output ?? temporary!.FullName, "authored-rescue", "Training Center Rescue workshop");
            Assert.Empty(Directory.GetDirectories(mod.Directory));
            string[] resourceLanguages = ["en", "de", "fr", "es", "it", "ja"];
            foreach (string language in resourceLanguages)
            {
                using IResourceSource source = GameDataSourceFactory.Open(localized!, null, language);
                using GameAssets assets = new(localized!, resources: new ResourceService(source));
                BuildCorridor(new EditorDocument(new(assets, 226), mod));
                BuildClearing(new EditorDocument(new(assets, 219), mod));
            }
            foreach (string language in resourceLanguages)
            {
                using IResourceSource source = GameDataSourceFactory.Open(localized!, null, language);
                using GameAssets assets = new(localized!, resources: new ResourceService(source));
                foreach (int id in new[] { 226, 219 })
                {
                    EditorDocument saved = new(new(assets, id), EditorMod.Open(mod.Directory));
                    Assert.True(saved.HasCurrentVariant);
                    Assert.Contains(saved.Patch.Dialogue.Values, translations => translations.Count == 7);
                    Assert.NotEmpty(saved.ActiveEdits);
                    Assert.Contains(saved.Compile().Bindings!.Bindings, binding => binding.Name == "rescueStage" && binding.Scope == FieldScriptVariableScope.Global);
                    Assert.All(saved.ActiveEdits, edit => Assert.Equal(edit.AuthoringSource, EditorSceneActions.Format(edit.Actions, edit.AuthoringSource)));
                }
            }
            if (output is not null)
            {
                File.WriteAllText(Path.Combine(mod.Directory, "mod.ini"), "enabled = 1\n");
            }
        }
        finally
        {
            temporary?.Delete(recursive: true);
        }
    }

    private static void BuildCorridor(EditorDocument document, bool save = true)
    {
        EditorField field = document.Field;
        DeclareStage(document);
        document.Declare(new("escortArrived", FieldScriptVariableScope.Field));
        Text(document, "plea", "A T-Rexaur has my friend cornered. Please help!", "Ein Archeodinos hat meinen Freund in die Enge getrieben. Hilf uns!", "Un T-Rex a coincé mon camarade. Aide-nous !", "Un T-Rex ha acorralado a mi compañero. ¡Ayúdanos!", "Un T-Rex ha messo alle strette un mio compagno. Aiutaci!", "仲間がアルケオダイノスに追い詰められた。助けて！", "Моего товарища зажал тиранозавр. Помоги!");
        Text(document, "choice", "Will you help us?\nI'll come with you\nNo", "Hilfst du uns?\nIch komme mit\nNein", "Tu nous aides ?\nJe viens avec toi\nNon", "¿Nos ayudarás?\nVoy contigo\nNo", "Ci aiuti?\nVengo con te\nNo", "助けてくれる？\n一緒に行く\nいいえ", "Поможешь нам?\nПойду с тобой\nНет");
        Text(document, "follow", "This way!", "Hier entlang!", "Par ici !", "¡Por aquí!", "Di qua!", "こっちだ！", "Сюда!");
        Text(document, "decline", "I will tell an instructor.", "Ich sage einem Lehrer Bescheid.", "Je vais prévenir un professeur.", "Avisaré a un profesor.", "Avviserò un istruttore.", "先生を呼んでくる。", "Я позову инструктора.");
        RewardText(document);

        IReadOnlyList<FieldScriptInstruction> instructions = FieldScriptCompiler.ReadInstructions(field.Program);
        EditorSite route = Assert.Single(field.Sites, site => site.Kind == EditorSiteKind.Move && site.Arguments[0].Value == -231 && site.Arguments[1].Value == -27);
        EditorSite secondRoute = Assert.Single(field.Sites, site => site.Kind == EditorSiteKind.Move && site.Arguments[0].Value == -231 && site.Arguments[1].Value == 162);
        EditorHandler main = field.Handlers[route.ScriptPointer];
        EditorHandler initialize = field.Handlers.Single(handler => handler.ObjectId == main.ObjectId && handler.Slot == 0);
        EditorHandler talk = field.Handlers.Single(handler => handler.ObjectId == main.ObjectId && handler.Slot == 2);
        EditorHandler initializeSecond = field.Handlers.Single(handler => handler.ObjectId == secondRoute.ObjectId && handler.Slot == 0);
        EditorHandler runner = field.Handlers.Single(handler => handler.ObjectId == 0 && handler.Slot == 3);
        int talkOn = instructions.First(item => item.ScriptPointer == main.Pointer.Index && item.Operation > route.Operation && item.Opcode == "TALKON").Operation;
        EditorSite turn = Assert.Single(field.Sites, site => site.ScriptPointer == main.Pointer.Index && site.Kind == EditorSiteKind.Turn && site.Operation > route.Operation && site.Operation < talkOn);

        Compose(runner, instructions.First(item => item.ScriptPointer == runner.Pointer.Index && item.Opcode == "RET").Operation, 0, "Escort player", """
            if-variable global rescueStage eq 2 PlayerDone
            speed 6800
            move -3450 100 -242
            set field escortArrived 1
            label PlayerDone
            """);
        Compose(initialize, AfterBaseAnimation(initialize, instructions), 0, "Hide the student after refusal", """
            if-memory word 256 le 145 KeepStudent
            if-variable global rescueStage eq 1 KeepStudent
            disable
            return
            label KeepStudent
            """);
        Compose(main, route.Start, 1, "Stop closer before asking", """
            if-memory word 256 le 145 StockStart
            if-variable global rescueStage eq 0 StockStart
            push 200
            jump ContinueApproach
            label StockStart
            push 231
            label ContinueApproach
            """);
        Compose(main, turn.Start, turn.Operation - turn.Start + 1, "Face the arriving player", $"""
            if-memory word 256 le 145 StockTurn
            if-variable global rescueStage eq 0 StockTurn
            face-player 12
            jump ContinueTurn
            label StockTurn
            push {turn.Arguments[0].Value}
            push {turn.Arguments[1].Value}
            native {instructions[turn.Operation].Opcode}
            label ContinueTurn
            """);
        Compose(main, talkOn, 0, "Ask for help and escort the player", """
            if-memory word 256 le 145 StockTalkOn
            if-variable global rescueStage eq 0 StockTalkOn
            lock-input
            say plea
            ask choice 1 2 1 2
            if-result eq 0 FindTeacher
            set global rescueStage 2
            say follow
            set field escortArrived 0
            request try 0 3 3
            speed 6600
            move -3500 -27 -242
            label CheckPlayer
            if-variable field escortArrived eq 1 WaitForPlayer
            transfer 219 98 -197 -1445 0 64
            stop
            return
            label WaitForPlayer
            wait 1
            jump CheckPlayer
            label FindTeacher
            set global rescueStage 1
            say decline
            restore-input
            native THROUGHON
            speed 6600
            move 1420 -30 -242
            hide
            stop
            return
            label StockTalkOn
            """);
        Compose(talk, talk.Script.Start + 1, 0, "Offer a pending card when spoken to", """
            if-variable global rescueStage eq 3 StockStudentTalk
            lock-input
            give-card 35
            if-result eq 0 StillFull
            set global rescueStage 4
            say reward
            jump CloseRetry
            label StillFull
            say collectionFull
            label CloseRetry
            restore-input
            return
            label StockStudentTalk
            """);
        Compose(initializeSecond, AfterBaseAnimation(initializeSecond, instructions), 0, "Keep the first new encounter solitary", """
            if-memory word 256 le 145 StockSecond
            if-variable global rescueStage lt 3 StockSecond
            if-variable global rescueStage eq 0 HideSecond
            if-memory byte 434 bit-clear 8 StockSecond
            label HideSecond
            disable
            return
            label StockSecond
            """);
        if (save)
        {
            document.Save();
        }

        void Compose(EditorHandler handler, int pc, int replaces, string title, string source) => document.SetEpisode(handler, pc, replaces, title, EditorSceneActions.Parse(source), authoringSource: source);
    }

    private static void BuildClearing(EditorDocument document, bool save = true)
    {
        EditorField field = document.Field;
        DeclareStage(document);
        Text(document, "trapped", "Look out!", "Pass auf!", "Attention !", "¡Cuidado!", "Attento!", "危ない！", "Осторожно!");
        Text(document, "retreat", "Let's get out of here.", "Weg von hier!", "On s'en va !", "¡Vámonos!", "Andiamo via!", "ここから出よう。", "Уходим отсюда.");
        RewardText(document);
        IReadOnlyList<FieldScriptInstruction> instructions = FieldScriptCompiler.ReadInstructions(field.Program);
        foreach (int pointer in new[] { 9, 15, 25, 33 })
        {
            EditorHandler member = field.Handlers[pointer];
            Compose(member, AfterBaseAnimation(member, instructions), "Retain the original cast outside the rescue", $"""
                if-variable global rescueStage eq 2 StockCast{pointer}
                disable
                return
                label StockCast{pointer}
                """);
        }
        foreach (var (pointer, triangle, x, y, angle) in new[] { (40, 99, -76, -1050, 128), (62, 98, -290, -1372, 32), (72, 101, 11, -1370, 224) })
        {
            EditorHandler member = field.Handlers[pointer];
            Compose(member, AfterBaseAnimation(member, instructions), "Place a rescue participant", $"""
                if-variable global rescueStage eq 2 StockPlacement{pointer}
                place {triangle} {x} {y} 0
                direction {angle}
                disable-talk
                native THROUGHON
                return
                label StockPlacement{pointer}
                """);
        }
        EditorHandler enemyDefault = field.Handlers[41];
        EditorHandler enemyTalk = field.Handlers[42];
        Compose(enemyDefault, enemyDefault.Script.Start + 1, "Hold the monster for this encounter", """
            if-variable global rescueStage eq 2 StockEnemy
            stop
            return
            label StockEnemy
            """);
        Compose(enemyTalk, instructions.First(item => item.ScriptPointer == enemyTalk.Pointer.Index && item.Opcode == "RET").Operation, "Hide the defeated enemy", """
            if-variable global rescueStage eq 2 StockEnemyTalk
            hide
            label StockEnemyTalk
            """);
        EditorHandler director = field.Handlers[48];
        Compose(director, director.Script.Start + 1, "Rescue battle and card delivery", $"""
            if-variable global rescueStage eq 2 OriginalClearing
            lock-input
            say trapped
            push 5
            native SETBATTLEMUSIC
            battle 61 0
            native BATTLERESULT
            if-result eq 4 EscapeClearing
            request returned {enemyTalk.ObjectId} {enemyTalk.Slot} 3
            give-card 35
            if-result eq 0 FullClearing
            say reward
            set global rescueStage 4
            jump ExitClearing
            label FullClearing
            say collectionFull
            set global rescueStage 3
            jump ExitClearing
            label EscapeClearing
            say retreat
            set global rescueStage 5
            label ExitClearing
            transfer 226 69 -2272 20 -242 64
            stop
            return
            label OriginalClearing
            """);
        FieldActorVariableCondition stage = new() { Name = "rescueStage", EqualsValue = 2 };
        document.SetPresentation(5, new() { ObjectId = 5, Model = new() { FieldId = 219, ModelId = 4 }, BattleEnemyId = 51, Scale = 1, AnimationId = 0, WhenVariable = stage });
        document.SetPresentation(9, new() { ObjectId = 9, Model = new() { FieldId = 226, ModelId = 10 }, AnimationId = 0, WhenVariable = stage });
        document.SetPresentation(10, new() { ObjectId = 10, Model = new() { FieldId = 226, ModelId = 11 }, AnimationId = 0, WhenVariable = stage });
        if (save)
        {
            document.Save();
        }

        void Compose(EditorHandler handler, int pc, string title, string source) => document.SetEpisode(handler, pc, 0, title, EditorSceneActions.Parse(source), authoringSource: source);
    }

    private static int AfterBaseAnimation(EditorHandler handler, IReadOnlyList<FieldScriptInstruction> instructions) => instructions.First(item => item.ScriptPointer == handler.Pointer.Index && item.Opcode == "BASEANIME").Operation + 1;

    private static void DeclareStage(EditorDocument document) => document.Declare(new("rescueStage", FieldScriptVariableScope.Global));

    private static void RewardText(EditorDocument document)
    {
        Text(document, "reward", "Take this card. It's a T-Rexaur. I can't stand looking at it.", "Nimm die Archeodinos-Karte. Ich kann sie nicht mehr sehen.", "Prends cette carte. Je ne supporte plus de la voir.", "Quédate con esta carta. No soporto verla.", "Prendi questa carta. Non sopporto più di vederla.", "このカード、もらってくれ。もう見たくもないんだ。", "Возьми карту тиранозавра. Видеть её не могу.");
        Text(document, "collectionFull", "Your card stack is full.", "Du hast schon zu viele davon.", "Tu as déjà trop de ces cartes.", "Ya tienes demasiadas de estas cartas.", "Hai già troppe carte così.", "このカードはもういっぱいだ。", "У тебя уже слишком много таких карт.");
    }

    private static void Text(EditorDocument document, string key, string en, string de, string fr, string es, string it, string ja, string ru) => document.SetDialogueBank(key, new Dictionary<string, string> { ["en"] = en, ["de"] = de, ["fr"] = fr, ["es"] = es, ["it"] = it, ["ja"] = ja, ["ru"] = ru });
}
