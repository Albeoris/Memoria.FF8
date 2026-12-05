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
    public void Converted_card_reaches_the_live_guest_collection_and_refines_into_its_shipped_item()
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
        const short guardHound = 17;
        const ushort venomFang = 148;
        CrossoverCardKey key = new(guardHound);
        Ff7EnemyCollectibleCard card = new("Guard Hound", 2, 2, 5, 2, 2, "none", new("ff8", venomFang, 2, 1));
        GameplaySaveProgression progress = document.Progression!;
        Assert.True(progress.Rules.Preferences.CardModOnce);
        NativeCardInventory cards = progress.Collections.Cards!;
        Assert.Equal(-1, cards.CrossoverCardCount(key));
        cards = cards.AcquireCrossoverCard(key, new(card.Name, card.Level, card.Top, card.Right, card.Bottom, card.Left, TripleTriadElement.None, new(false, venomFang, 2, 1)), out int baselineGrant);
        Assert.Equal(0, baselineGrant);
        NativeEconomy economy = document.Economy.Restore(game.ReadNewGameEconomy());
        int currentFangs = economy.Items.FirstOrDefault(item => item.ItemId == venomFang)?.Count ?? 0;
        if (currentFangs != 99)
        {
            economy = economy.AddItem(venomFang, 99 - currentFangs, out int added);
            Assert.Equal(0, added);
        }
        document = document with
        {
            Characters = GameplaySaveCharacters.Capture(vitals),
            Economy = GameplaySaveEconomy.Capture(economy),
            Progression = progress with { Collections = progress.Collections with { Cards = cards } }
        };
        source = CrossoverSaveAdapter.WithFf8(source, document) with { EnemyIntegration = new(Ff7EnemyIntegrationPreference.Automatic, EnteredFromFf8: true) };

        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(640, 480);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException("This fixture does not play field movies."), source, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8Root!);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, TestResources.ArtifactDirectory);
        scene.Continue(source);
        int settlements = 0;
        scene.MixedCombatSettled += _ => settlements++;
        Ff7Session session = scene.Session!;
        session.SetFullCombatEnabled(true);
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
        Assert.Equal(0, settlements);
        for (int tick = 0; tick < 6000 && !battle.ResultReady; tick++)
        {
            session.AdvanceTick(advanceClock: false, escapeBattleHeld: true);
        }
        Assert.Equal(Ff7BattleOutcome.Escaped, battle.Outcome);
        Assert.True(battle.ResultReady);
        Press(Keys.Enter);
        Assert.Null(session.Battle);
        Assert.Equal(1, settlements);
        Press(Keys.Enter);
        Assert.Equal(1, settlements);
        Assert.Equal(2, CrossoverSaveAdapter.ReadFf8(scene.Capture()).Progression!.Collections.Cards!.CrossoverCardCount(key));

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
        Assert.Equal(2, displayed.Quantity);
        Assert.Equal("Venom Fang (FFVIII)", displayed.RefinementItemName);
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
        Ff7InventorySlot[] ff7Before = session.Progress.Inventory.ToArray();
        guests.Navigate(MenuInput.Confirm);
        Assert.DoesNotContain(guests.Entries, entry => entry.Id == recipe);
        AssertOutputAndHistory();
        guests.Execute(new("native-refine", $"115:{key.MatchId}", "0", "1"));
        AssertOutputAndHistory();
        Assert.Equal(sourceBytes, File.ReadAllBytes(fixture));

        void AssertOutputAndHistory()
        {
            GameplaySaveComponentDocument refined = CrossoverSaveAdapter.ReadFf8(scene.Capture());
            CrossoverCardStock stock = refined.Progression!.Collections.Cards!.CrossoverCards![guardHound];
            Assert.Equal(2, stock.Count);
            Assert.True(stock.Refined);
            Assert.Equal(100, refined.Economy.Restore(game.ReadNewGameEconomy()).Items.Single(item => item.ItemId == venomFang).Count);
            Assert.Equal(ff7Before, session.Progress.Inventory);
        }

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
