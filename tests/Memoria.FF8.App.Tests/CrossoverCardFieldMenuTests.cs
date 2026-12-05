using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverCardFieldMenuTests
{
    [Fact]
    public void Converted_card_reaches_the_live_guest_collection_and_refines_once_into_ff7_stock()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root) && Directory.Exists(ff8Root), "Select both original game installations.");
        string fixture = TestResources.FixturePath("App.Tests.CrossoverGuestLifecycleMotion.Party");
        byte[] sourceBytes = File.ReadAllBytes(fixture);
        using MemoryStream sourceStream = new(sourceBytes);
        CombinedSessionSave source = CombinedSessionCodec.Read(sourceStream);
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        using BattleAssets battleAssets = new(ff8Root!);
        GameplaySaveComponentDocument document = CrossoverSaveAdapter.ReadFf8(source);
        NativeCharacterVitals vitals = document.RestoreCharacterVitals(game.ReadNewGameCharacterVitals());
        int row = vitals.FindPhysicalRow(0);
        int selection = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)29) + 20;
        Assert.InRange(selection, 20, 255);
        vitals.Records[row] = vitals.Records[row] with { Junction = vitals.Records[row].Junction with { Commands = (uint)selection } };
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Flags = 1, LearnedBank = new(0, 1UL << 51) };
        GameplaySaveProgression progress = document.Progression!;
        document = document with
        {
            Characters = GameplaySaveCharacters.Capture(vitals),
            Progression = progress with { Rules = progress.Rules with { Preferences = progress.Rules.Preferences with { CardModOnce = true } } }
        };
        source = CrossoverSaveAdapter.WithFf8(source, document);
        const short guardHound = 17;
        CrossoverCardKey key = new(guardHound);
        Assert.Equal(-1, document.Progression!.Collections.Cards!.CrossoverCardCount(key));
        Ff7EnemyCollectibleCard card = new("Guard Hound", 2, 2, 5, 2, 2, "none", new("ff7", 0, 1, 1));
        Ff7EnemyExtensionCatalog catalog = new([new(1, "test.card-field-menu", [new() { EnemyId = guardHound, Card = card, Removal = new("ordinary") }])]);

        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(640, 480);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException("This fixture does not play field movies."), source, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8Root!);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, TestResources.ArtifactDirectory);
        scene.Continue(source);
        Ff7Session session = scene.Session!;
        session.SetFullCombatEnabled(true);
        session.ConfigureEnemyExtensions(catalog, enabled: true);
        session.Host.StartEncounter(new(session.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(303)), 0);
        CombinedSessionSave opening = scene.Capture();
        Ff7BattleSnapshot openingBattle = opening.Ff7!.Battle!;
        Assert.Single(openingBattle.Actors, actor => actor.Actor.Slot >= 4 && actor.Identity == guardHound);
        openingBattle = openingBattle with { Actors = openingBattle.Actors.Select(actor => actor.Identity == guardHound && actor.Actor.Slot >= 4 ? actor with { Actor = actor.Actor with { HitPoints = 1 } } : actor).ToArray() };
        scene.Continue(opening with { Ff7 = opening.Ff7 with { Battle = openingBattle } });
        session = scene.Session!;
        Ff7BattleSession battle = CrossoverGuestLifecycleMotionTests.EnterBattleScene(scene, Draw);
        int enemy = Assert.Single(battle.Actors, actor => actor.Actor.Slot >= 4 && actor.Identity == guardHound).Actor.Slot;
        int owner = Assert.Single(battle.GuestVitalsBindings, guest => guest.OriginCharacter == 0).HostSlot;
        ushort ability = CrossoverGuestAbilityCatalog.Key(29, battleAssets.ReadNativeCommand(29).ActionId);
        for (int tick = 0; tick < 2400 && battle.GuestMonsterDefeats.Count == 0; tick++)
        {
            if (battle.ReadyPlayer is int ready)
            {
                if (ready == owner && battle.Commands(owner).Any(option => option.Argument == ability && option.UnsupportedReason is null && (option.ValidTargets & (1 << enemy)) != 0))
                {
                    Assert.True(battle.SubmitGuestMagic(owner, enemy, ability));
                }
                else if (battle.Commands(ready).FirstOrDefault(option => option.Command == Ff7BattleCommand.Defend && option.UnsupportedReason is null) is { } defend)
                {
                    Assert.True(battle.Submit(ready, defend.Command, defend.Argument, (ushort)(1 << ready)));
                }
            }
            session.AdvanceTick(advanceClock: false, turnBasedBattle: true);
        }
        Assert.Equal(card, Assert.Single(battle.GuestMonsterDefeats).Card);
        Assert.Null(scene.ReadGuestCardArtwork(key.MatchId));
        for (int tick = 0; tick < 6000 && !battle.ResultReady; tick++)
        {
            session.AdvanceTick(advanceClock: false, escapeBattleHeld: true);
        }
        Assert.Equal(Ff7BattleOutcome.Escaped, battle.Outcome);
        Assert.True(battle.ResultReady);
        int settlements = 0;
        scene.MixedCombatSettled += _ => settlements++;
        Press(Keys.Enter);
        Assert.Null(session.Battle);
        Assert.Equal(1, settlements);
        Press(Keys.Enter);
        Assert.Equal(1, settlements);
        Assert.Equal(1, CrossoverSaveAdapter.ReadFf8(scene.Capture()).Progression!.Collections.Cards!.CrossoverCardCount(key));

        for (int tick = 0; tick < 300 && !session.CanUsePlayerMenu; tick++)
        {
            foreach (Ff7Dialogue dialogue in session.Host.Process.Dialogues.Where(dialogue => !dialogue.Completed))
            {
                session.Host.CompleteDialogue(dialogue.RequestId, dialogue.FirstChoice ?? 0);
            }
            session.AdvanceTick();
        }
        Assert.True(session.CanUsePlayerMenu);
        Press(Keys.V);
        MenuController residents = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        residents.SelectEntry("main", "switch-party-menu");
        residents.Navigate(MenuInput.Confirm);
        MenuController guests = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        guests.SelectEntry("main", "card");
        guests.Navigate(MenuInput.Confirm);
        string menuCard = $"card-{key.MatchId}";
        guests.SelectEntry("card", menuCard);
        MenuCard displayed = Assert.Single(guests.Data.Cards, entry => entry.Id == menuCard);
        Assert.Equal(card.Name, displayed.Name);
        Assert.Equal(1, displayed.Quantity);
        Assert.Equal("Potion (FFVII)", displayed.RefinementItemName);
        Assert.Equal("2 / 5 / 2 / 2", displayed.Ranks);
        Assert.True(scene.ReadGuestCardArtwork(key.MatchId) is { Front: { } front } && front.Pixels.Any(pixel => pixel.A > 0));
        Draw();

        guests.Navigate(MenuInput.Cancel);
        guests.SelectEntry("main", "ability");
        guests.Navigate(MenuInput.Confirm);
        guests.SelectEntry("ability", "native-refinement-115");
        guests.Navigate(MenuInput.Confirm);
        string recipe = $"native-refine-115-{key.MatchId}";
        guests.SelectEntry("ability-recipes", recipe);
        int potionBefore = Ff7NativeInventory.Quantity(session.Progress.Inventory, 0);
        guests.Navigate(MenuInput.Confirm);
        Assert.DoesNotContain(guests.Entries, entry => entry.Id == recipe);
        Assert.Equal(potionBefore + 1, Ff7NativeInventory.Quantity(session.Progress.Inventory, 0));
        Assert.Equal(1, CrossoverSaveAdapter.ReadFf8(scene.Capture()).Progression!.Collections.Cards!.CrossoverCardCount(key));
        guests.Execute(new("native-refine", $"115:{key.MatchId}", "0", "1"));
        Assert.Equal(potionBefore + 1, Ff7NativeInventory.Quantity(session.Progress.Inventory, 0));
        Assert.Equal(sourceBytes, File.ReadAllBytes(fixture));

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new Rectangle(0, 0, target.Width, target.Height));
            Assert.Null(scene.Error);
        }

        void Press(Keys key)
        {
            scene.Update(new GameTime(), default);
            scene.Update(new GameTime(), new KeyboardState(key));
            Assert.Null(scene.Error);
        }
    }
}
