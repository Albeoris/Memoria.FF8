using System.Reflection;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class LocalizedNamePromptTests
{
    [Fact]
    public void Native_and_item_prompts_use_localized_defaults_and_keep_saved_names_and_drafts()
    {
        string game = TestResources.GameDirectory;
        using GameAssets assets = new(game);
        GameSession session = new(new GameState
        {
            Scene = SceneKind.Field,
            FieldId = 106,
            InputConfiguration = assets.ReadNewGameInputConfiguration(),
            FieldButtonInput = NativeFieldButtonInput.FromColdProcess()
        });
        using GameWorld world = new(session, game, sharedAssets: assets);
        ResourceService resources = world.ValidationAssets.Resources;
        string original = world.ReadNameDefault(0);
        string key = $"${resources.Source.Language}_mngrp_slot002_table005_";
        resources.PrepareLocalization(new LocalizationCatalog(new Dictionary<string, LocalizationValue>
        {
            [key + "0016"] = new("Скволл", "fixture", "fixture"),
            [key + "0018"] = new("Риноа", "fixture", "fixture"),
            [key + "0020"] = new("Анджело", "fixture", "fixture"),
            [key + "0044"] = new("Рокомотив", "fixture", "fixture"),
            [key + "0106"] = new("Боко", "fixture", "fixture"),
            [key + "0108"] = new("Гривер", "fixture", "fixture")
        })).Commit();
        Assert.Equal("Риноа", world.ReadNameDefault(1));
        Assert.Equal("Рокомотив", world.ReadNameDefault(GameNames.GuardianForceSubject(11)));
        Assert.Equal("Боко", world.ReadNameDefault(GameNames.BokoSubject));
        Assert.Equal("Гривер", world.ReadNameDefault(GameNames.GrieverSubject));

        byte[] script = GameplaySaveFieldScriptsTests.Encode([1], [[(Jsm.Opcode.LBL, 0), (Jsm.Opcode.RET, 8)], [(Jsm.Opcode.LBL, 1), (Jsm.Opcode.PSHN_L, 0), (Jsm.Opcode.MENUNAME, 0), (Jsm.Opcode.HALT, 0), (Jsm.Opcode.RET, 8)]]);
        EventEngine events = world.Events;
        events.LoadField(session.State.FieldId, script, []);
        events.Scene.Names[1] = "Выбранное имя";
        events.Step();
        events.Step();
        Assert.Equal("Скволл", events.PendingNameDefault);

        MenuController nativeMenu = OpenPrompt(session, world);
        Assert.Equal("Скволл", nativeMenu.NameDraft);
        nativeMenu.Execute(new MenuAction("name-clear"));
        nativeMenu.Execute(new MenuAction("name-default"));
        Assert.Equal("Скволл", nativeMenu.NameDraft);
        Assert.True(events.Apply(new PlayerAction(PlayerActionKind.EnterName)).Accepted);
        Assert.Equal("Скволл", events.Scene.Names[0]);
        Assert.Equal("Выбранное имя", events.Scene.Names[1]);

        PendingEntityName rename = new(2, "Текущее имя", "item:107") { Draft = "Черновик" };
        session.EnqueueEntityNames([rename]);
        MenuController itemMenu = OpenPrompt(session, world);
        Assert.Equal("Черновик", itemMenu.NameDraft);
        itemMenu.Execute(new MenuAction("name-default"));
        Assert.Equal("Анджело", itemMenu.NameDraft);
        Assert.Equal(rename, world.PendingEntityName);

        resources.PrepareLocalization(LocalizationCatalog.Empty).Commit();
        Assert.Equal(original, world.ReadNameDefault(0));
        Assert.Equal("Скволл", events.Scene.Names[0]);
        Assert.Equal("Выбранное имя", events.Scene.Names[1]);
    }

    private static MenuController OpenPrompt(GameSession session, GameWorld world)
    {
        MenuController menus = new();
        RecreateGame host = (RecreateGame)RuntimeHelpers.GetUninitializedObject(typeof(RecreateGame));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(RecreateGame).GetField("session", flags)!.SetValue(host, session);
        typeof(RecreateGame).GetField("world", flags)!.SetValue(host, world);
        typeof(RecreateGame).GetField("gameMenus", flags)!.SetValue(host, menus);
        Assert.True((bool)typeof(RecreateGame).GetMethod("SynchronizeNativeNamePrompt", flags)!.Invoke(host, null)!);
        return menus;
    }
}
