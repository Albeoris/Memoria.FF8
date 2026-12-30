using System.Numerics;
using System.Text.Json;
using Memoria.AutoPlay;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class SessionTests
{
    internal static void Run(string? gameRoot)
    {
        TestInventory();
        VibrationTests.Run();
        TestDialogPages();
        TestContact();
        TestMovingFloor();
        TestOverlayMovement();
        TestScriptedCorner();
        TestScriptedFan();
        TestActorPlacement();
        TestFieldEncounters();
        TestReturnRoute();
        IReadOnlyDictionary<int, string> messages = FieldMessages.Parse("[STRT=1,1]A[STRT=2,1]B[ENDN][TXID=4][STRT=3,1]C[ENDN]"u8);
        Require(messages.Count == 3 && FieldMessages.PlainText(messages[1]) == "B" && FieldMessages.PlainText(messages[4]) == "C", "sparse message offsets");
        if (gameRoot == null)
        {
            return;
        }

        using Ff9Resources resources = new(gameRoot);
        TestSceneTransition(resources);
        FieldGazeTests.Run(resources);
        TestMapName(resources);
        TestMeshVisibility(resources);
        TestBattleGroup(resources);
        TestClearAbility(resources);
        TestScriptMenus(resources);
        TestNamePrompts(resources);
        TestPartySelection(resources);
        TestSouthGateRoute(resources);
        TestCleyraRest(resources);
        TestRevivalReserve(resources);
        TestEarthGuardianPreparation(resources);
        TestPalaceLeaders(resources);
        FieldExpressionGuard guard = resources.Catalog.ExpressionGuard;
        var scene = resources.LoadField(guard.Field);
        var program = Memoria.FF9.Events.EventProgram.Parse(scene.Script);
        Require(program.SuppressMapByteAssignment(guard.Script, guard.OperandOffset, guard.Length).Fingerprint == program.Fingerprint, "the installed expression guard binds to an intact standalone map assignment");
        BattleResources battle = resources.LoadBattle(336);
        Require(battle.Scene.Monsters.Count == 3 && battle.Scene.Monsters[0].MaxHp == 10188 && battle.Messages.ContainsKey(19), "formation, script and message bank use the same scene");
        Ff9Session game = Ff9Session.NewGame(resources);
        TestGameOver(resources, game.Capture());
        TestOpeningSkip(resources, game.Capture());
        Require(game.Progress.Party.Members.All(member => member.VictoryPose == resources.Party.Profiles[member.Slot].VictoryPose), "initial victory poses use the selected party profiles");
        Ff9Session poses = Ff9Session.Restore(resources, game.Capture());
        poses.Progress.Party.Members[4].VictoryPose = 0;
        Ff9Session restoredPoses = Ff9Session.Restore(resources, poses.Capture());
        Require(restoredPoses.Progress.Party.Members[4].VictoryPose == 0 && restoredPoses.Progress.Party.Members[0].VictoryPose == game.Progress.Party.Members[0].VictoryPose, "per-member victory pose suppression is retained across a save");
        AdvanceUntil(game, state => state.Movie is { Playing: true, Frame: > 1 }, 256);
        int movieTick = game.State.Movie!.Ticks;
        int scriptFrame = game.State.Frame;
        Ff9Session resumed = Ff9Session.Restore(resources, game.Capture());
        game.Tick();
        resumed.Tick();
        Require(resumed.Capture().AsSpan().SequenceEqual(game.Capture()), "movie and actors continued after restore");
        resumed = Ff9Session.Restore(resources, resumed.Capture());
        game.Tick();
        resumed.Tick();
        Require(game.State.Movie.Ticks == movieTick + 2 && game.State.Frame == scriptFrame + 1, "field scripts advance at 15 Hz during playback without slowing down the movie");
        Require(resumed.Capture().AsSpan().SequenceEqual(game.Capture()), "the second half of a movie field step survives restoration");
        AdvanceUntil(resumed, state => state.UserControl, 5000);
        Require(resumed.Field.Id == 50 && resumed.Machine.ControlId == 17 && resumed.Progress.Party.Slots.SequenceEqual([0, -1, -1, -1]), "script-controlled field and party");
        Ff9Session forward = Ff9Session.Restore(resources, resumed.Capture());
        VibrationTests.CheckFields(resources, resumed.Capture());
        using MemoryStream save = new(resumed.Capture());
        Require(Ff9Session.ReadSaveLanguage(save) == resources.Language, "saved event language for launch");
        save.Position = 0;
        Require(Ff9Session.Restore(resources, save.ToArray()).State.Frame == resumed.State.Frame, "preview does not change the stored session");
        Ff9Session backward = Ff9Session.Restore(resources, resumed.Capture());
        forward.Tick(new FieldInput(0, 1, 1));
        backward.Tick(new FieldInput(0, -1, -1));
        Require(forward.State.Actors[17].Direction != backward.State.Actors[17].Direction, "opposite diagonals produce different player bearings");
        var before = resumed.State.Actors[17].Position;
        Ff9Session after = Ff9Session.Restore(resources, resumed.Capture());
        TestPrompts(resources, resumed.Capture());
        TestHereIcon(resources, resumed.Capture());
        TestDialogFocus(resources, resumed.Capture());
        TestMusic(resources, resumed.Capture());
        TestFloorCommands(resources, resumed.Capture());
        TestAttachment(resources, resumed.Capture());
        TestAnimationMode(resources, resumed.Capture());
        after.Tick(new FieldInput(0, 0, 1));
        Require(after.State.Actors[17].Position.Z > before.Z && after.State.Actors[17].Triangle >= 0, "walk after field restore");
        AdvanceUntil(resumed, state => state.Naming.HasValue, 512);
        Require(resumed.State.Naming == 0, "walk into trigger and confirm dialogue");
        AdvanceUntil(resumed, _ => resumed.Battle != null, 1024);
        Require(resumed.Battle?.Resources.Id == 336, "event selected first encounter");
        int battleFrame = resumed.State.Frame;
        TestMusic(resources, resumed.Capture());
        BattleSnapshotTests.ResumeOpening(resources, resumed);
        Require(resumed.State.Frame == battleFrame && resumed.Progress.BattleResult == 1, "victory resumes the suspended field");
        Ff9Session returned = Ff9Session.Restore(resources, resumed.Capture());
        Require(returned.State.ReturningFromBattle && returned.Machine.Find(0)?.Tag == 10, "battle continuation retained by save");
        AdvanceUntil(returned, state => state.Map == 52, 1500);
        AdvanceUntil(returned, state => state.Map == 100 && state.UserControl, 5500);
        Require(returned.Machine.ControlId == 19 && returned.Progress.ItemCount(262) == 1, "briefing choice, movie, and key item before control");
        Ff9Session streets = Ff9Session.Restore(resources, returned.Capture());
        AdvanceUntil(streets, state => state.Map == 104, 2200);
        AdvanceUntil(streets, state => state.Map == 103, 1000);
        Require(streets.Progress.Cards.SequenceEqual([0, 1, 2]), "ticket booth returns to the square with three individual cards");
        Ff9Session square = Ff9Session.Restore(resources, streets.Capture());
        AdvanceUntil(square, state => state.Map == 116, 5400);
        Require(square.Progress.Cards.SequenceEqual(streets.Progress.Cards), "alley, belfry and ladder keep the ticket booth reward");
        Ff9Session roofs = Ff9Session.Restore(resources, square.Capture());
        AdvanceUntil(roofs, state => state.Map == 61, 3000);
        AdvanceUntil(roofs, _ => roofs.Battle?.Resources.Id == 338, 6000);
        AdvanceUntil(roofs, state => state.Map == 64, 3000);
        Require(roofs.Progress.BattleResult == 1, "roof crossings and stage battle transition to the duel");
        Ff9Session duel = Ff9Session.Restore(resources, roofs.Capture());
        int purse = duel.Progress.Gil;
        AdvanceUntil(duel, state => state.Map == 150, 5000);
        Require(duel.Progress.Gil == purse + 10000, "duel reward from reacting to the displayed button prompts");
        AdvanceUntil(duel, state => state.Map == 153 && state.UserControl && duel.Machine.ControlId == 32, 14000);
        AdvanceUntil(duel, state => state.Map == 154 && state.UserControl, 2200);
        Ff9Session stairs = Ff9Session.Restore(resources, duel.Capture());
        AdvanceUntil(stairs, state => state.Map == 158, 1800);
        AdvanceUntil(stairs, state => state.Map == 164 && state.Contact.Timer > 0, 2500);
        Ff9Session tower = Ff9Session.Restore(resources, stairs.Capture());
        Require(tower.State.Contact == stairs.State.Contact, "pressure against a character survives saving on the stairs");
        AdvanceUntil(tower, state => state.Map == 165, 1100);
        AdvanceUntil(tower, state => state.Map == 56, 11000);
        AdvanceUntil(tower, state => state.Map == 57 && state.UserControl, 650);
        Require(tower.State.Actors[tower.Machine.ControlId].Position.Y == -545, "the stage entrance places Zidane on the upper walkway above the lower interaction");
        AdvanceUntil(tower, state => state.Map == 66, 4350);
        AdvanceUntil(tower, state => state.Actors.TryGetValue(2, out FieldActor? actor) && actor.Animation is { Automatic: true, Frame: > 0 and < 13 }, 256);
        Ff9Session stage = Ff9Session.Restore(resources, tower.Capture());
        Require(stage.State.Actors[2].Animation.Frame == tower.State.Actors[2].Animation.Frame, "idle playback is part of script state");
        AdvanceUntil(stage, state => state.Map == 68, 2500);
        AdvanceUntil(stage, _ => stage.Battle?.Resources.Id == 335, 2500);
        Require(stage.Progress.Party.Find(2)?.AbilityPoints.Count(ap => ap > 0) == 5, "the field granted five mastered abilities to the party member");
        AdvanceUntil(stage, state => state.Map == 206 && state.Dialogs.Values.Any(dialog => dialog.PromptButton == Ff9Session.SelectButton), 16000);
        Ff9Session forest = Ff9Session.Restore(resources, stage.Capture());
        AdvanceUntil(forest, state => state.Map == 251, 300);
        AdvanceUntil(forest, state => state.Map == 250, 1400);
        AdvanceUntil(forest, state => state.Encounters.Rate > 0, 100);
        Require(forest.State.Encounters.Scenes.First == 67, "field script supplies the random encounter group after the Active Time Event");
        AdvanceUntil(forest, state => state.Map == 205, 9500);
        Ff9Session corridor = Ff9Session.Restore(resources, forest.Capture());
        AdvanceUntil(corridor, state => state.Map == 208, 1000);
        Require(corridor.Progress.LastBattle == 301 && corridor.Progress.BattleResult == 1, "the party returned from the forest and completed the hallway turn");
    }

    private static void TestSouthGateRoute(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        game.Progress.Party.Slots = [3, -1, -1, -1];
        game.Machine.BindParty(game.Progress.Party.Slots);
        // South Gate after obtaining the pass, with the station exit available.
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(game.Machine.Globals, 3760);
        game.Machine.Globals[2] = 2;
        game.Machine.Globals[0x100] = 0xBE;
        game.Machine.Globals[0x105] = 0x11;
        game.ChangeField(801);
        AdvanceUntil(game, field => field.Map != 801, 2200);
        Require(game.State.Map == 802, "the route continues to the station after a bounded search stops short of its exit");
    }

    private static void TestCleyraRest(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        game.Progress.Party.Slots = [0, 1, 4, 5];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(game.Machine.Globals, 4980);
        game.ChangeField(1109);
        AdvanceUntil(game, field => field.UserControl, 500);
        PartyMember[] members = PartyMenu.Members(game.Progress);
        game.Progress.Inventory.Clear();
        game.Progress.AddItem(236, 15);
        members[0].Hp = members[0].MaxHp * 3 / 4;
        members[1].Hp = members[1].MaxHp * 3 / 4;
        Require(Ff9AutoPlayRoute.Objective(game, 4980, Vector3.Zero) == "22/2", "without a Tent the party can still leave Cleyra");
        game.Progress.AddItem(253, 5);
        members[1].Hp = members[1].MaxHp;
        Require(Ff9AutoPlayRoute.Objective(game, 4980, Vector3.Zero) == "22/2", "one injury does not warrant a Tent");
        members[1].Hp = members[1].MaxHp * 3 / 4;
        AdvanceUntil(game, field => field.Map != 1109, 1500);
        Require(game.State.Map == 1108 && game.Progress.ItemCount(253) == 4 && game.Progress.ItemCount(236) == 15, "the party uses one Tent at Cleyra before spending Potions");
        Require(PartyMenu.Members(game.Progress).All(member => member.Hp == member.MaxHp), "the moogle restores the party before evacuation");
    }

    private static void TestRevivalReserve(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        game.Progress.Party.Slots = [0, 1, 2, 5];
        game.Progress.Inventory.Clear();
        game.Progress.AddItem(236, 10);
        game.Progress.AddItem(240, 1);
        game.StartFieldBattle(89, 0, random: true);
        Ff9Battle battle = game.Battle!;
        foreach (BattleUnit unit in battle.Units.Where(unit => unit.IsPlayer))
        {
            unit.Hp = unit.MaxHp = 500;
        }
        const int run = 0xc00;
        Require(Ff9AutoPlayRoute.BattleInput(game, battle).Buttons == run, "retreat from three optional opponents before the last revival is spent");
        game.Progress.AddItem(240, 2);
        Require((Ff9AutoPlayRoute.BattleInput(game, battle).Buttons & run) == 0, "fight when the party can cover each opponent");
        game.Progress.RemoveItem(240, 2);
        battle.Units[0].Hp = battle.Units[1].Hp = 0;
        battle.Units[2].Atb = battle.Units[2].MaxAtb;
        for (int tick = 0; tick < 300 && (battle.ReadySlot != 2 || (battle.Frame & 1) != 0); tick++)
        {
            battle.Tick();
        }
        FieldInput rescue = Ff9AutoPlayRoute.BattleInput(game, battle);
        Require(battle.ReadySlot == 2 && (rescue.Buttons & run) == run && rescue.Z < 0, "a second runner attempts a revival while both shoulders stay held");

        Ff9Session desert = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        desert.Progress.Party.Slots = [0, 1, 2, 5];
        desert.Progress.AddItem(240, 12);
        desert.StartFieldBattle(70, 0, random: true);
        Ff9Battle optional = desert.Battle!;
        foreach (BattleUnit unit in optional.Units.Where(unit => unit.IsPlayer))
        {
            unit.Hp = unit.MaxHp = 700;
        }
        Require((Ff9AutoPlayRoute.BattleInput(desert, optional).Buttons & run) == 0, "an unseen counter does not trigger a retreat");
        while (optional.Frame < 3000 && !optional.Finished && !optional.Actions.Any(action => action.Kind == BattleActionKind.Counter && action.Damage == 1000))
        {
            optional.Tick(optional.AutoPlayInput(allowTent: false));
        }
        Require(optional.Actions.Any(action => action.Kind == BattleActionKind.Counter && action.Damage == 1000), "the counter is resolved before reassessing the fight");
        Require((Ff9AutoPlayRoute.BattleInput(desert, optional).Buttons & run) == run, "retreat when even a healthy party member cannot survive a fixed counter");
    }

    private static void TestEarthGuardianPreparation(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(game.Machine.Globals, 11700);
        game.ChangeField(2916);
        PartyState party = game.Progress.Party;
        party.Slots = [0, 6, 3, 1];
        party.Members[0].Level = 35;
        PartyMember freya = party.Members[4];
        freya.Available = true;
        freya.Abilities = [resources.Party.Abilities.Length + (int)SupportAbility.AutoFloat];
        freya.Level = 15;
        game.Progress.Inventory.Clear();
        Require(Ff9AutoPlayRoute.PromptTarget(game, 11700) == null, "keep the healer when LV5 Death can bypass Float");
        freya.Level++;
        Require(Ff9AutoPlayRoute.PromptTarget(game, 11700).HasValue, "use the party switch for a safe Float user");

        game.Progress.AddItem(253, 2);
        game.Progress.AddItem(240, 30);
        game.StartFieldBattle(950, 0, random: true);
        const int run = 0xc00;
        Require((Ff9AutoPlayRoute.BattleInput(game, game.Battle!).Buttons & run) == 0, "take a training opportunity when the Earth survivor is vulnerable to LV5 Death");
        party.Members[0].Level++;
        Require((Ff9AutoPlayRoute.BattleInput(game, game.Battle!).Buttons & run) == run, "conserve supplies after moving out of danger");
        party.Members[0].Equipment[3] = 161;
        party.Members[6].Available = true;
        party.Members[6].Mp = 40;
        Require(Ff9AutoPlayRoute.PromptTarget(game, 11700) == null, "preserve healing magic if the party has Earth absorption but no potions");
        game.Progress.AddItem(237, 10);
        Require(Ff9AutoPlayRoute.PromptTarget(game, 11700).HasValue, "the party can afford a second Earth survivor with healing supplies");
    }

    private static void TestReturnRoute()
    {
        Ff9AutoPlayController.VisitTracker visits = new();
        AutoPlayPlanner<IAutoPlayParticipantPolicyDeferral> planner = new();
        FieldState first = new() { Map = 5 };
        FieldState second = new() { Map = 5 };
        const string exit = "4/2";
        string unplanned = visits.Key(first, 9, 7, 1, 0, null);
        string key = visits.Key(first, 9, 7, 1, 0, exit);
        AutoPlayEvent[] exits = [new(exit, AutoPlayEventKind.Interaction)];
        planner.Observe(new AutoPlayVisit(key, "hall"), exits);
        planner.BeginEvent(key, exit);
        planner.Completed(key, exit, "outside", observedStoryChanged: true);
        first.Frame++;
        Require(key == visits.Key(first, 9, 7, 1, 0, exit) && planner.Plan(key) == null, "stepping within one visit keeps its completed interactions");
        string returned = visits.Key(second, 9, 7, 1, 0, exit);
        planner.Observe(new AutoPlayVisit(returned, "hall"), exits);
        Require(planner.Plan(returned)?.Event.Id == exit, "a second trip can take the same scripted exit after restocking");
        Require(unplanned == visits.Key(second, 9, 7, 1, 0, null), "exploration without an objective retains its visit history");
    }

    private static void TestFieldEncounters()
    {
        FieldEncounterState encounter = new();
        GameplayRandom random = new();
        Require(!encounter.Advance(5000, random) && random.State == 0, "disabled encounters do not advance the distance counter or random stream");
        encounter.SetRate(255);
        Require(!encounter.Advance(2400, random) && random.State == 0, "first encounter check requires movement beyond the grace distance");
        Require(!encounter.Advance(1, random) && encounter.Danger == 255, "a failed field encounter roll increases danger");
        ulong state = random.State;
        Require(!encounter.Advance(960, random) && random.State == state, "subsequent encounter checks use the ordinary travel interval");
        bool triggered = false;
        for (int i = 0; i < 8 && !triggered; i++)
        {
            triggered = encounter.Advance(961, random);
        }
        Require(triggered && encounter.Danger == 0, "a successful roll consumes the accumulated danger");
        encounter.Danger = 17;
        encounter.Reset();
        Require(encounter.Rate == 255 && encounter.Distance == -1440 && encounter.Danger == 0, "battle return restores the scripted encounter rate and starts a fresh grace distance");
        state = random.State;
        Require(!encounter.Advance(2400, random) && random.State == state, "no encounter roll during post-battle grace");
        encounter.Advance(1, random);
        Require(random.State != state, "the next encounter roll does not require the script to repeat the frequency command");
        encounter.SetRate(0);
        encounter.Reset();
        Require(encounter.Rate == 0, "battle return retains a disabled encounter table");
    }

    private static void TestOverlayMovement()
    {
        FieldAnimation source = new(0, 17, 384, 128, 9, [new(0, 3), new(1, 4)]);
        OverlayAnimation animation = OverlayAnimation.Create(source);
        Require(animation is { Cursor: 0, Rate: 256, Counter: 0, Flags: 1 } && animation.Wait.SequenceEqual([3, 4]), "background initialization ignores the authored preview cursor and keeps the frame durations");

        FieldOverlay overlay = new(0, 2, 512, 240, 0, 0, 0, 0, 0, 0, []);
        OverlayWindow window = new(20, 10, 200, 150, -128, 0);
        OverlayMotion motion = new(5, -384, 0, 10);
        Vector2 offset = motion.Offset(overlay, new Vector2(30, 8), 20, window);
        Require(offset == new Vector2(20, 10), "a screen-anchored loop combines signed speed and fractional camera compensation");
        OverlayMotion diagonal = OverlayMotion.Initial(overlay).WithOffsetScroll(true, 128, 128, false, 4);
        Require(diagonal.Offset(overlay, Vector2.Zero, 68) == new Vector2(32, 0), "the perpendicular displacement is not a second speed");
        Vector2 wrapped = diagonal.WrapTile(overlay, new Vector2(32, 100), new Vector2(480, 32), Vector2.Zero, window);
        Require(wrapped == new Vector2(20, 12), "a horizontal strip crossing the seam moves vertically by one displacement");
        diagonal = diagonal.WithOffsetScroll(true, -256, -60, true, 10);
        Require(diagonal.Offset(overlay, Vector2.Zero, 30) == new Vector2(0, -20), "vertical offset scroll accepts negative speeds");
        wrapped = diagonal.WrapTile(overlay, new Vector2(75, -20), Vector2.Zero, Vector2.Zero, window);
        Require(wrapped == new Vector2(20, 230), "reverse vertical wrapping includes the signed horizontal displacement");
        Require(diagonal.WithOffsetScroll(false, 128, 2, true, 12).Offset(overlay, Vector2.Zero, 15) == Vector2.Zero, "disabling diagonal motion stops the scroll");
        Vector4 clip = window.Clip(new Vector2(10, -5), 2, new Vector4(0, 0, 320, 224));
        Require(clip == new Vector4(50, 15, 320, 224), "scroll window is clipped to the rendered viewport");
    }

    internal static void TestFrogCount(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        MovementTests.Commands(game, [0xe0, 0x26, 1, 0x7a, 16, 0x7f, 4]).Tick();
        Require(game.Progress.FrogCount == 1 && game.State.Actors[0].Speed == 1, "catching a frog takes no operands and updates the next system expression");
        game = Ff9Session.Restore(resources, game.Capture());
        Require(((IEventHost)game).ReadSystem(16) == 1, "the frog count is part of saved progress");
        game.Progress.FrogCount = short.MaxValue - 1;
        MovementTests.Commands(game, [0xe0, 0xe0, 4]).Tick();
        Require(game.Progress.FrogCount == short.MaxValue, "the frog counter saturates at the signed 16-bit limit");
    }

    private static void TestClearAbility(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        PartyMember member = game.Progress.Party.Find(2)!;
        var entries = resources.Party.Learnable[member.MenuType];
        int index = Array.FindIndex(entries, entry => entry.Id > 0 && entry.MaxAp > 0 && !member.Abilities.Contains(entry.Id));
        byte ability = checked((byte)entries[index].Id);
        MovementTests.Commands(game, [0xf4, 0, 2, ability, 4]).Tick();
        Require(member.AbilityPoints[index] == entries[index].MaxAp && member.Abilities.Contains(ability), "the master command grants the selected unequipped ability");
        game = Ff9Session.Restore(resources, game.Capture());
        MovementTests.Commands(game, [0xf3, 2, 2, 0x7d, ability, 0, 0x7f, 0x26, 0, 21, 4]).Tick();
        game = Ff9Session.Restore(resources, game.Capture());
        member = game.Progress.Party.Find(2)!;
        Require(member.AbilityPoints[index] == 0 && !member.Abilities.Contains(ability) && game.State.Actors[0].Speed == 21, "clear AP resolves the same ability by ID and continues after the expression");
    }

    private static void TestMapName(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        string original = game.MapName;
        Require(original.Length != 0 && original == resources.LocationNames[game.State.Map], "the default field name comes from the selected language");
        int message = game.Field.Messages.First(pair => FieldMessages.PlainText(pair.Value).Length > 0).Key;
        byte low = (byte)message;
        byte high = (byte)(message >> 8);
        MovementTests.Commands(game, [0xb0, 0, low, high, 0x26, 0, 11, 4]).Tick();
        game = Ff9Session.Restore(resources, game.Capture());
        Require(game.MapName == FieldMessages.PlainText(game.Field.Messages[message]) && game.State.Actors[0].Speed == 11, "field name and following command survive a save");
        MovementTests.Commands(game, [0xb1, 0x26, 0, 12, 4]).Tick();
        Require(game.MapName == original && game.State.Actors[0].Speed == 12, "resetting the field name consumes no operand flags");
        MovementTests.Commands(game, [0xb0, 1, 0x7d, low, high, 0x7f, 0x26, 0, 13, 4]).Tick();
        Require(game.State.MapNameMessage == message && game.State.Actors[0].Speed == 13, "field name accepts an expression and stops after its terminator");
    }

    private static void TestMeshVisibility(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources, false);
        FieldActor owner = game.State.Actors[0];
        MovementTests.Commands(game, [0x39, 0, 23, 7, 0x3a, 2, 23, 0x7d, 15, 0, 0x7f, 0x26, 0, 21, 4]).Tick();
        Require(owner.Speed == 21 && owner.HiddenMeshes.Count == 0 && !game.State.Actors.ContainsKey(23), "missing mesh targets consume the index including an expression and leave the caller untouched");

        MovementTests.Commands(game, [0x3a, 0, 0, 15, 0x3a, 0, 0, 16, 0x3a, 0, 0, 32, 0x3a, 0, 0, 255, 4]).Tick();
        Require(owner.HiddenMeshes.SetEquals([0, 15]), "hide applies the five-bit shift count before truncating to a sixteen-bit mask");
        MovementTests.Commands(game, [0x39, 0, 0, 32, 0x39, 0, 0, 255, 4]).Tick();
        Require(owner.HiddenMeshes.SetEquals([15]), "show index 32 restores mesh zero and 255 leaves mesh fifteen hidden");
    }

    private static void TestBattleGroup(Ff9Resources resources)
    {
        Ff9Session game = Ff9Session.NewGame(resources);
        game.State.Encounters.Danger = 36;
        int speed = game.State.Actors[0].Speed;
        MovementTests.Commands(game, [0x8c, 2, 3, 0x7d, 7, 0, 0x7f, 0x2a, 0x81, 0x26, 0, 23, 4]).Tick();
        Require(game.Battle is { PatternIndex: 7, Resources.Id: 298 } && !game.RandomEncounter, "the extended encounter accepts an expression for the requested group");
        Require(game.Progress.BattleFlags == 0x8000 && game.Progress.BattleOptions == 3 && game.State.Encounters.Danger == 0 && game.State.Actors[0].Speed == speed, "scripted battle preserves the encounter flag, clears danger and suspends the caller");
        game.Tick();
        Require(game.Battle is { PatternIndex: 7 }, "the first battle update uses the requested formation");
    }

    private static void TestSceneTransition(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        MovementTests.Commands(session, [0xd8, 0, 7, 42, 0x26, 0, 12, 4]).Tick();
        Require(session.State.Rain == new FieldRain(7, 42, 0) && session.Progress.RainStrength == 7 && session.State.Actors[0].Speed == 12, "field rain consumes both byte operands and continues");
        session = Ff9Session.Restore(resources, session.Capture());
        Require(session.State.Rain == new FieldRain(7, 42, 0) && session.Progress.RainStrength == 7, "the current rain and encounter strength survive restoration");

        var change = MovementTests.Commands(session, [0xac, 0, 50, 0xc0, 0x26, 0, 33, 4]);
        change.Tick();
        Require(session.Progress.DiscIndex == 3 && session.State.Actors[0].Speed == 12, "disc request extracts the high bits and yields its event");
        session.Tick();
        Require(session.State.Map == 50 && session.State.Frame == 0 && session.State.Rain == null, "the disc change loads the low fourteen-bit field at the end of the tick");
        Ff9Session restored = Ff9Session.Restore(resources, session.Capture());
        restored.Tick();
        Require(restored.Progress.DiscIndex == 3 && restored.State.Map == 50 && restored.State.Frame == 1, "the first tick in the destination runs after restoring a disc change");

        MovementTests.Commands(restored, [0xe4, 0, 0, 1, 0x80, 0xff, 0x35, 0, 1, 0x26, 0, 27, 4]).Tick();
        restored = Ff9Session.Restore(resources, restored.Capture());
        Require(restored.State.OverlayMotions[0] is { DeltaX: 53, DeltaY: -128, OffsetAlongX: true, StartFrame: 1 } && restored.State.Actors[0].Speed == 27, "a signed vertical scroll and horizontal offset survive restoration");
    }

    private static void TestActorPlacement()
    {
        Vector3[] vertices = [new(0, -30, 0), new(128, -30, 0), new(0, -30, 128), new(0, -10, 0), new(128, -100, 0), new(0, -100, 128)];
        FieldTriangle[] triangles =
        [
            new(1, 0, 0, -1, new(0, 1, 2), default, new(-1, -1, -1), default, 0),
            new(1, 0, 1, -1, new(3, 4, 5), default, new(-1, -1, -1), default, 0)
        ];
        FieldWalkmesh mesh = new(default, default, vertices, triangles, [new FieldFloor(1, default, [0]), new FieldFloor(1, default, [1])], [], [], []);
        Require(mesh.TryLocate(8, 8, out FieldLocation location, -30) && location.FloorIndex == 0, "ordinary queries preserve their requested elevation");
        Require(mesh.TryPlace(8, 8, out FieldLocation placed) && placed.FloorIndex == 1 && placed.Position.Y == -21.25f, "a scripted placement selects the highest triangle center and then interpolates the feet");
        triangles[1] = triangles[1] with { Flags = 0 };
        Require(mesh.TryPlace(8, 8, out placed) && placed.FloorIndex == 0, "a disabled upper triangle cannot receive a scripted actor");
    }

    private static void TestScriptedFan()
    {
        Vector3[] vertices = [new(0, 0, 0), new(80, 0, 40), new(0, 0, 100), new(-100, 0, 0), new(-100, 0, -80), new(0, 0, -100), new(80, 0, -40)];
        FieldTriangle[] faces = new FieldTriangle[6];
        for (int i = 0; i < 5; i++)
        {
            faces[i] = new FieldTriangle(1, 0, 0, -1, new(0, i + 1, i + 2), default, new(i < 4 ? i + 1 : -1, i - 1, -1), default, 0);
        }
        faces[5] = faces[4] with { Flags = 0, FloorIndex = 1, Neighbors = new(-1, -1, -1) };
        FieldWalkmesh mesh = new(default, default, vertices, faces, [new FieldFloor(1, default, [0, 1, 2, 3, 4]), new FieldFloor(1, new(0, 120, 0), [5])], [], [], []);
        FieldLocation from = new(0, 0, new(18, 0, 30));
        Vector2 step = new(0, -60);
        Require(!MovementGeometry.TryMove(mesh, from, step, 4, out _), "manual input respects the edge between the tips of a fan");
        Require(MovementGeometry.TryMove(mesh, from, step, 4, out FieldLocation land, scripted: true) && land.TriangleIndex == 4, "a unique scripted landing can lie more than three edges around the same vertex");
        faces[5] = faces[5] with { Flags = 1 };
        Require(!MovementGeometry.TryMove(mesh, from, step, 4, out _, scripted: true), "overlapping landing candidates still require a nearby connected triangle");
    }

    private static void TestScriptedCorner()
    {
        Vector3[] vertices = [new(0, 0, 0), new(-128, 0, 0), new(48, 0, 128), new(48, 0, -128)];
        FieldTriangle[] triangles =
        [
            new(1, 0, 0, -1, new(0, 1, 2), default, new(-1, 1, -1), default, 0),
            new(1, 0, 0, -1, new(1, 0, 3), default, new(-1, 0, -1), default, 0)
        ];
        FieldWalkmesh mesh = new(default, default, vertices, triangles, [new FieldFloor(1, default, [0, 1])], [], [], []);
        FieldLocation from = new(0, 0, new(4, 0, 32));
        Vector2 step = new(0, -64);
        Require(!MovementGeometry.TryMove(mesh, from, step, 4, out _), "manual input cannot walk across the indentation");
        Require(MovementGeometry.TryMove(mesh, from, step, 4, out FieldLocation land, player: false, scripted: true) && land.TriangleIndex == 1 && land.Position == new Vector3(4, 0, -32), "a scripted step can land on the adjoining triangle across a corner");
        Require(MovementGeometry.TryMove(mesh, from, new Vector2(6, -64), 4, out FieldLocation corrected, player: false, scripted: true) && corrected.TriangleIndex == 1 && corrected.Position.X < 10, "clearance is checked from the scripted landing");
        Require(MovementGeometry.TryMove(mesh, from, new Vector2(9, 0), 4, out FieldLocation deflected, player: false, scripted: true) && deflected.Position.X is > 4 and < 12 && deflected.Position.Z > 32, "a scripted stride slightly beyond a wall is corrected against that wall");
        Require(!MovementGeometry.TryMove(mesh, from, new Vector2(32, -64), 4, out _, player: false, scripted: true), "scripted motion cannot finish outside the walkmesh");
        triangles[1] = triangles[1] with { Flags = 0 };
        Require(!MovementGeometry.TryMove(mesh, from, step, 4, out _, player: false, scripted: true), "scripted motion cannot finish on a disabled floor");
    }

    private static void TestAnimationMode(Ff9Resources resources, byte[] ready)
    {
        Ff9Session game = Ff9Session.Restore(resources, ready);
        FieldActor actor = game.State.Actors[0];
        FieldActor player = game.State.Actors[game.Machine.ControlId];
        actor.Model = player.Model;
        actor.Idle = player.Idle;
        MovementTests.Commands(game, [0x3d, 0, 1, 1, 0x3f, 0, 1, 0, 0x40, 0, (byte)player.Walk, (byte)(player.Walk >> 8), 4]).Tick();
        game.Tick();
        Require(actor.Animation is { Executing: false, Automatic: false, Frame: 1 } && actor.Animation.Clip == player.Walk, "hold freezes the end of an explicit motion");
        game = Ff9Session.Restore(resources, game.Capture());
        actor = game.State.Actors[0];
        MovementTests.Commands(game, [0x3d, 0, 0, 255, 0x3f, 0, 0, 0, 4]).Tick();
        game.Tick();
        Require(actor.Animation is { Automatic: true, Frame: 0 } && actor.Animation.Clip == actor.Idle, "changing animation mode releases a held motion to idle");
        MovementTests.Commands(game, [0x40, 0, (byte)player.Walk, (byte)(player.Walk >> 8), 0x3f, 1, 0x7d, 0x87, 0, 0x7f, 2, 0x41, 0x26, 0, 15, 4]).Tick();
        Require(actor.Animation is { Mode: 7, Repeats: 2, Executing: false } && actor.Speed == 15, "setting mode replaces execution flags and consumes both operands");
    }

    private static void TestAttachment(Ff9Resources resources, byte[] ready)
    {
        Ff9Session game = Ff9Session.Restore(resources, ready);
        FieldActor prop = game.State.Actors[0];
        prop.Model = 223;
        MovementTests.Commands(game, [0x4c, 0, 0, 255, 13, 0x26, 0, 21, 4]).Tick();
        Require(prop.ParentId == null && prop.Speed == 21, "a missing carrier bone cannot create a self-reference");
        game.State.Actors[1] = new FieldActor { Model = 98 };
        MovementTests.Commands(game, [0x4c, 0, 0, 1, 13, 0x4c, 0, 0, 1, 254, 4]).Tick();
        Require(prop is { ParentId: 1, ParentBone: 13 }, "a missing attachment point preserves an existing valid parent");
        MovementTests.Commands(game, [0x4d, 0, 0, 4]).Tick();
        Require(prop.ParentId == null, "detach releases the prop");
    }

    private static void TestFloorCommands(Ff9Resources resources, byte[] ready)
    {
        Ff9Session game = Ff9Session.Restore(resources, ready);
        MovementTests.Commands(game, [
            0xff, 3, 0, 0, 255,
            0xff, 4, 0, 0, 0,
            0xff, 5, 2, 0, 0x7d, 0, 2, 0x7f,
            0xff, 6, 0, 0, 1,
            0xff, 7, 0, 0, 0xfe, 0xff, 6, 0,
            0xff, 8, 0, 0, 1,
            0xff, 2, 0, 0, 1,
            0x26, 0, 17, 4]).Tick();
        FieldFloorMotion motion = game.State.FloorSimulation!.Tracks[0];
        Require(motion is { Flags: 31, Axis: 1, Rate: 512, Phase: 512, Minimum: -2, Maximum: 6, Current: 2 } && game.State.Actors[0].Speed == 17, "extended floor commands read expression flags and signed ranges and sample the cosine on activation");
        game.Tick();
        game = Ff9Session.Restore(resources, game.Capture());
        Require(game.State.FloorSimulation!.Tracks[0] is { Phase: 1024, Current: 6, Previous: 2 }, "floor simulation advances once after script execution and survives restoration");
    }

    private static void TestMovingFloor()
    {
        FieldTriangle[] triangles =
        [
            new(1, 0, 0, -1, new(0, 1, 2), new(0, -1, -1), new(1, -1, -1), default, 0),
            new(1, 0, 1, -1, new(0, 1, 2), new(-1, 1, -1), new(-1, 0, -1), default, 0),
            new(0, 0, 2, -1, new(0, 2, 1), new(-1, -1, 2), new(-1, -1, 0), default, 0)
        ];
        FieldFloor[] floors = [new(1, default, [0]), new(1, default, [1]), new(1, new Vector3(12, 40, 16), [2])];
        FieldFloorAnimation animation = new(0, 0, 0, 0, [new(0, 0, [1]), new(0, 0, [2])]);
        FieldWalkmesh source = new(default, default, [default, new(128, 0, 0), new(0, 0, 128)], triangles, floors, [new(0, 1), new(0, 0), new(0, 0)], [], [animation]);
        FieldState state = new();
        FieldActor passenger = state.Actors[0];
        passenger.Position = new Vector3(32, 0, 64);
        passenger.Triangle = 1;
        passenger.Floor = 1;
        FieldWalkmeshController controller = new(source, state);
        controller.SetFrame(0, 1);
        Require(passenger.Position == new Vector3(76, 40, 48) && passenger.Triangle == 2 && passenger.Floor == 2, "a moving platform carries the actor at the same barycentric position");
        Require(!controller.Mesh.Triangles[1].IsWalkable() && controller.Mesh.Triangles[2].IsWalkable(), "only the selected frame is active");
        Require(triangles[1].IsWalkable() && !triangles[2].IsWalkable() && triangles[0].Neighbors.A == 1, "the shared mesh is unchanged");

        JsonSerializerOptions options = new() { IncludeFields = true, IgnoreReadOnlyProperties = true };
        byte[] snapshot = JsonSerializer.SerializeToUtf8Bytes(state, options);
        FieldState restored = JsonSerializer.Deserialize<FieldState>(snapshot, options)!;
        FieldWalkmeshController resumed = new(source, restored);
        Require(resumed.Mesh.Triangles[0].Neighbors.A == 2 && resumed.Mesh.Edges[0].CloneIndex == 2, "reverse links to the moving floor survive a save");
        resumed.SetFrame(0, 0);
        Require(restored.Actors[0].Position == new Vector3(32, 0, 64) && resumed.Mesh.Triangles[0].Neighbors.A == 1, "the next platform step restores the original position and link");

        FieldFloorMotion motion = resumed.Motion(2);
        motion.Floor = 1;
        motion.Axis = 1;
        motion.Maximum = 4;
        motion.Rate = 512;
        motion.SetMode(24);
        motion.SetActive(true);
        resumed.AdvanceFloors();
        Require(resumed.Mesh.Floors[1].Position.Y == -2 && restored.Actors[0].Position.Y == -2 && source.Floors[1].Position.Y == 0, "a simulated floor and its occupant apply the first sample together");
        snapshot = JsonSerializer.SerializeToUtf8Bytes(restored, options);
        restored = JsonSerializer.Deserialize<FieldState>(snapshot, options)!;
        resumed = new FieldWalkmeshController(source, restored);
        motion = resumed.Motion(2);
        Require(resumed.Mesh.GetTriangle(1).A.Y == -2 && motion.Current == 4 && motion.Previous == 2, "restore the applied geometry separately from the next displacement");
        resumed.AdvanceFloors();
        Require(restored.Actors[0].Position.Y == -4 && motion.Rate == -512, "a reversing track changes direction at its upper bound");
        resumed.AdvanceFloors();
        resumed.AdvanceFloors();
        Require(restored.Actors[0].Position.Y == -1, "the loop continues in the opposite direction");
        motion.SetActive(false);
        resumed.AdvanceFloors();
        Require(restored.Actors[0].Position.Y == -1, "stopping a track preserves its last displayed sample");
    }

    private static void TestContact()
    {
        PlayerContact contact = default;
        for (int step = 0; step < 25; step++)
        {
            contact = contact.Advance(true);
            Require(contact.Timer == step + 1, "initial contact remains solid");
        }
        contact = contact.Advance(true);
        Require(contact.Timer == -25, "holding against a character opens the crossing window");
        for (int step = 0; step < 25; step++)
        {
            contact = contact.Advance(false);
        }
        Require(contact == default, "the crossing window expires");
        contact = contact.Advance(true).Advance(false);
        Require(contact.Timer == 2 && contact.Advance(false) == default, "releasing pressure resets contact after one grace step");
    }

    private static void TestPalaceLeaders(Ff9Resources resources)
    {
        foreach (int leader in new[] { 1, 4 })
        {
            Ff9Session session = Ff9Session.NewGame(resources, false);
            session.Progress.Party.Slots = [leader, -1, -1, -1];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, 9825);
            session.Machine.Globals[2] = 71;
            session.ChangeField(2215);
            Ff9AutoPlayController driver = new(session);
            for (int tick = 0; tick < 800 && session.State.Map == 2215; tick++)
            {
                session.Tick(driver.NextInput());
            }
            Require(session.State.Map == 2217 && (session.Machine.Globals[0xdfb / 8] & 0x38) == 0x38, $"leader {leader} lights all three candles before the first crossing");
            session.Machine.Globals[2] = 73;
            session.ChangeField(2216);
            for (int tick = 0; tick < 600 && session.State.Map == 2216 && (session.Machine.Globals[0xde5 / 8] & 0x20) == 0; tick++)
            {
                session.Tick(driver.NextInput());
            }
            Require((session.Machine.Globals[0xde5 / 8] & 0x20) != 0, $"leader {leader} reaches the bloodstone after the candle");
        }
    }

    internal static void TestPartySelection(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        PartyState party = session.Progress.Party;
        party.Slots = [0, -1, -1, -1];
        party.SetReserve(15);
        party.Members[0].Hp = 0;
        session.State.Selection = PartySelection.Open(party, 4, 1);
        session.State.InputMasks[0] = 0xffff;
        List<int> cues = [];
        session.Sound += sound => cues.Add(sound.Id);
        session.Tick(new FieldInput(Ff9Session.CancelButton));
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        session.Tick(new FieldInput(0x20));
        Require(session.State.Selection is { Picked: 0, Cursor: 0 } && session.State.Selection.Slots[0] == 0, "reserve positions are disabled while holding a locked member");
        session.Tick(new FieldInput(0x40));
        Require(cues.SequenceEqual([102, 103, 103]), "invalid completion, pick and move play their menu sounds once");
        session = Ff9Session.Restore(resources, session.Capture());
        Require(session.State.Selection is { Picked: 0, Cursor: 1 }, "party selection retains the held party member");
        session.Tick(new FieldInput(Ff9Session.CancelButton));
        Require(session.State.Selection is { Picked: null, Cursor: 0 }, "cancel returns to the original selection");
        Press(0x10, 0);
        Press(0x20, 4);
        Press(0x20, 5);
        Press(0x40, 9);
        Press(0x40, 9);
        Press(0x80, 8);
        Press(0x80, 3);
        Press(0x20, 8);
        Press(0x10, 4);
        Press(Ff9Session.ConfirmButton, 4);
        Press(0x80, 2);
        Press(0x10, 1);
        Press(0x10, 0);
        Press(Ff9Session.ConfirmButton, 0);
        Require(session.State.Selection is { Picked: 4 } draft && draft.Slots[0] == 0 && draft.Slots[4] == 1, "a reserve member cannot replace a fixed party member");
        Press(Ff9Session.SelectButton, 0);
        session = Ff9Session.Restore(resources, session.Capture());
        Require(session.State.Selection is { Picked: 4, Cursor: 0, HelpVisible: true }, "reserve source and help survive a round trip");
        Press(Ff9Session.CancelButton, 4);
        Press(Ff9Session.SelectButton, 4);
        Ff9AutoPlayController driver = new(session);
        for (int i = 0; i < 80 && session.State.Selection != null; i++)
        {
            session.Tick(driver.NextInput());
        }
        party = session.Progress.Party;
        Require(session.State.Selection == null && party.Slots[0] == 0 && party.Slots.Order().SequenceEqual(new[] { 0, 1, 2, 3 }), "complete a party through unmasked menu commands");
        foreach (int slot in party.Slots)
        {
            party.Members[slot].Status = 2;
        }
        Require(!PartySelection.Open(party, 4, 1).CanAccept(party), "a full party still needs a fit member");

        void Press(int button, int expected)
        {
            session.Tick(new FieldInput(button));
            session.Tick();
            Require(session.State.Selection?.Cursor == expected, $"party cursor after button {button:X} should be {expected}");
        }
    }

    internal static void TestNamePrompts(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        Require(resources.Party.NamingEntries.Length == 12, "event name table");
        session.OpenNamePrompt(10);
        Require(session.State.Naming == 6 && session.State.NamingCharacter == 9, "guest name maps to a shared slot");
        session.AcceptName("Guest");
        session.OpenNamePrompt(6);
        string expected = resources.Catalog.CharacterNames[6];
        Require(session.State.NameDraft == expected && expected != "Guest", "first introduction replaces the previous occupant's name");
        session = Ff9Session.Restore(resources, session.Capture());
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(session.Progress.Names[6] == expected && session.State.NamingCharacter == null, "default accepted by the field input route");
        session.OpenNamePrompt(18);
        session.AcceptName("Mira");
        session.OpenNamePrompt(18);
        session = Ff9Session.Restore(resources, session.Capture());
        Require(session.State.Naming == 6 && session.State.NameDraft == "Mira", "rename retains a custom name across restoration");
    }

    internal static void TestScriptMenus(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        session.State.Naming = 0;
        session.State.NameDraft = "Mira";
        session = Ff9Session.Restore(resources, session.Capture());
        Require(session.State.NameDraft == "Mira" && !Ff9Session.ValidNameDraft("123456789"), "name prompt retains the draft and the scene input limit");
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(session.State.Naming == null && session.Progress.CharacterName(resources, session.Progress.Party.Members[0]) == "Mira", "accepted name on the party member");
        session.State.SavePrompt = true;
        byte[]? saved = null;
        session.SaveRequested += () => saved = session.Capture();
        int frame = session.State.Frame;
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(session.State.SavePrompt && saved == null, "held confirm cannot accept a new save prompt");
        session.Tick();
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(saved != null && !session.State.SavePrompt && session.State.Frame == frame, "save after closing the prompt on a completed tick");
        Ff9Session resumed = Ff9Session.Restore(resources, saved!);
        Require(!resumed.State.SavePrompt && resumed.Progress.Names[0] == "Mira", "restoring the save does not reopen the prompt");
        resumed.Tick();
        Require(resumed.State.Frame == frame + 1, "scripts continue after saving");
        resumed.State.SavePrompt = true;
        resumed.SaveRequested += () => throw new InvalidOperationException("Automatic play must not overwrite player saves.");
        Ff9AutoPlayController driver = new(resumed);
        resumed.Tick(driver.NextInput());
        Require(!resumed.State.SavePrompt, "automatic cancellation of a script save");
    }

    private static void TestInventory()
    {
        DialogState choices = new() { ChoiceCount = 5, ChoiceMask = 0b10101 };
        Require(choices.NextChoice(0, 1) == 2 && choices.NextChoice(0, -1) == 4 && choices.NextChoice(4, 1) == 0, "masked choice indices and wrapping");
        GameProgress progress = new();
        progress.AddItem(6, 105);
        progress.AddItem(262, 1);
        progress.AddItem(518, 2);
        Require(progress.ItemCount(6) == 99 && progress.ItemCount(262) == 1 && progress.ItemCount(518) == 2, "independent item categories");
        progress.RemoveItem(6, 200);
        progress.RemoveItem(262, 1);
        progress.RemoveItem(518, 1);
        Require(progress.ItemCount(6) == 0 && progress.ItemCount(262) == 0 && progress.ItemCount(518) == 2, "field removal excludes cards");
        progress.ChangeGil(10000000);
        Require(progress.Gil == 9999999, "currency limit");
        progress.ChangeGil(-10000000);
        Require(progress.Gil == 0, "insufficient funds");
    }

    private static void TestGameOver(Ff9Resources resources, byte[] snapshot)
    {
        Ff9Session session = Ff9Session.Restore(resources, snapshot);
        session.Progress.BattleResult = 6;
        byte[] defeat = session.Capture();
        Ff9Session terminal = Ff9Session.Restore(resources, defeat);
        Ff9AutoPlayController driver = new(terminal);
        Require(terminal.GameOver && driver.Advance(100) == 0, "terminal defeat stops scheduled playback");
        terminal.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(terminal.Capture().AsSpan().SequenceEqual(defeat), "terminal defeat cannot restart field events");
        session.Progress.BattleResult = 3;
        Require(!session.GameOver && new Ff9AutoPlayController(session).Advance(1) == 1, "scripted defeat continues the field clock");
    }

    private static void TestDialogPages()
    {
        DialogPage[] pages = DialogPage.Parse("[TAIL=UPLF][OFFT=5,10,15][NFOC]A[WAIT=30][SIGL=1]B[WAIT=25][INCS][TIME=-1][PAGE][MPOS=4,10][PCHM=3,1]");
        DialogPage first = pages[0];
        Require(pages.Length == 2 && first.Steps.Length == 3 && !first.TakesFocus && first.Timer == -1, "timed non-modal message");
        Require(first is { Tail: DialogTail.UpperLeft, ForceTail: true } && first.Offset == new Vector3(5, -10, 15), "dialog tail and eye offset");
        Require(first.Steps[0] is { Wait: 30, Signals: [] } && first.Steps[1] is { Wait: 25, Signals: [{ Seconds: 0, Value: 1 }] } && first.Steps[2] is { Wait: 0, Signals: [{ Seconds: 0, Value: null }] }, "defer script signals until the corresponding wait expires");
        Require(first.Source[first.Steps[0].VisibleLength - 1] == 'A' && first.Source[first.Steps[1].VisibleLength - 1] == 'B', "visible text at each delay");
        Require(pages[1] is { Choices: 3, Masked: true, Cancel: 1, TakesFocus: true } && pages[1].Position == (4, 10), "choice and layout are scoped to one page");

        DialogPage timed = DialogPage.Parse("[SIGL=0][SPED=2]AB[INCS][SPED=-1]C[SIGL=3]")[0];
        Require(timed.Steps[0].Signals is [{ Seconds: 0, Value: 0 }, { Seconds: 0.5, Value: null }, { Seconds: 0.53125, Value: 3 }], "each signal follows the elapsed text at the active speed");
        DialogPage immediate = DialogPage.Parse("[IMME][SIGL=0]AB[SIGL=1]")[0];
        Require(immediate.Steps[0].Signals is [{ Seconds: 0, Value: 0 }, { Seconds: 0, Value: 1 }], "immediate text signals fire in order at opening");
        Require(immediate.Steps[0].VisibleCharacters(0) == int.MaxValue, "immediate text is fully visible");
        Require(timed.Steps[0].VisibleCharacters(0) == 1 && timed.Steps[0].VisibleCharacters(0.25) == 2 && timed.Steps[0].VisibleCharacters(0.5) == 3, "the current speed controls glyphs and signals");
        DialogPage name = DialogPage.Parse("[SPED=2][ZDNE]A\u0301\n[ICON=27][INCS][WAIT=4]BCD")[0];
        DialogStep[] measured = name.ResolveTiming(_ => 5);
        Require(measured[0].Signals.Single().Seconds == 1.75 && measured[0].VisibleCharacters(1.5) == 7, "name length, combining mark and icon count before a signal");
        Require(measured[1].VisibleCharacters(0.25) == 9 && measured[1].Duration == 0.75, "speed persists across waits and the final run is included");
    }

    private static void TestMusic(Ff9Resources resources, byte[] ready)
    {
        Ff9Session session = Ff9Session.Restore(resources, ready);
        MovementTests.Commands(session, [
            0xc5, 0, 0, 0, 7, 0,
            0xc6, 0, 1, 0x42, 7, 0, 64, 0, 0,
            0xc5, 0, 0, 8, 7, 0,
            0xc5, 0, 0, 0, 0, 0, 4
        ]).Tick();
        Ff9Session restored = Ff9Session.Restore(resources, session.Capture());
        Require(restored.Progress.Music == new FieldMusicState(new FieldTrack(0), new FieldTrack(7, 64, Held: true)), "a silent host preserves the current and suspended tracks");
        if (restored.Battle is { } battle)
        {
            Require(restored.BattleMusic == restored.Progress.Music.Current?.Id, "the encounter reuses track zero");
            List<FieldSound> sounds = [];
            battle.Sound += sounds.Add;
            MovementTests.Commands(battle, [0x4a, 0, 40, 0, 0, 4]).Tick();
            Ff9Session faded = Ff9Session.Restore(resources, restored.Capture());
            Require(faded.Battle is { MusicFaded: true } && sounds is [{ Command: 0x8601, Parameter: 30, Value: 0 }], "battle music remains faded on load");
            faded.Battle!.Sound += sounds.Add;
            faded.Tick();
            Require(sounds.Count(sound => sound.Command == 0x8601) == 1, "loading a faded battle does not reissue the fade");
        }
        MovementTests.Commands(restored, [0xc5, 0, 0, 9, 0xff, 0xff, 4]).Tick();
        Require(restored.Progress.Music == new FieldMusicState(new FieldTrack(7, 64), null), "the first music command after restore can resume the saved track");
        MovementTests.Commands(restored, [0xc5, 0, 0, 1, 7, 0, 4]).Tick();
        Require(Ff9Session.Restore(resources, restored.Capture()).Progress.Music == default, "saves without a field track remain silent");
    }

    private static void TestDialogFocus(Ff9Resources resources, byte[] ready)
    {
        Ff9Session game = Ff9Session.Restore(resources, ready);
        const int window = 3;
        game.State.Dialogs[window] = new DialogState { TextId = 130, Timer = 10 };
        game.State.DialogWaits.Add(new DialogWait(0, 0, window));
        game.State.MenuEnabled = true;
        byte[] visible = game.Capture();
        Vector3 start = game.State.Actors[game.Machine.ControlId].Position;
        game.Tick(new FieldInput(0, 0, 1));
        Require(game.State.Actors[game.Machine.ControlId].Position != start && game.State.DialogWaits.Count == 1, "non-modal text permits movement while its caller waits");
        game = Ff9Session.Restore(resources, visible);
        game.Tick(new FieldInput(Ff9Session.MenuButton));
        Require(game.State.Menu != null && game.State.Dialogs.ContainsKey(window), "open menu with non-modal text");

        game = Ff9Session.Restore(resources, ready);
        game.State.Signal = 5;
        MovementTests.Commands(game, [0x20, 0, window, 128, 105, 0, 0x26, 1, 0x7a, 8, 0x7f, 4]).Tick();
        Require(game.State.Actors[0].Speed == 5 && game.State.Signal == 5, "opening a scripted message does not emit a trailing increment");
        game.Tick();
        int shown = game.VisibleCharacters(game.State.Dialogs[window], game.Field.Page(105, 0));
        game = Ff9Session.Restore(resources, game.Capture());
        Require(shown > 0 && shown == game.VisibleCharacters(game.State.Dialogs[window], game.Field.Page(105, 0)), "restoring a half-printed message keeps the visible prefix");
        for (int tick = 0; tick < Ff9Session.FieldTicksPerSecond && game.State.Signal == 5; tick++)
        {
            game.Tick();
        }
        Require(game.State.Signal == 6 && game.State.Dialogs.ContainsKey(window), "pending increment completes after restoration and leaves the message open");
        game = Ff9Session.Restore(resources, game.Capture());
        game.Tick();
        Require(game.State.Signal == 6, "a completed increment does not replay");

        game = Ff9Session.Restore(resources, ready);
        game.State.Dialogs[window] = new DialogState { TextId = 130, Timer = -1, Flags = 8, ChoiceCount = 4, ChoiceMask = 0b1101 };
        game.Tick(new FieldInput(0x40));
        Require(game.State.Dialogs[window].Selection == 2 && ((IEventHost)game).ReadSystem(9) == 2, "a script-controlled question changes the live choice and skips unavailable rows");
        game = Ff9Session.Restore(resources, game.Capture());
        game.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(game.State.Dialogs.ContainsKey(window), "the question stays open until the script closes it");
        MovementTests.Commands(game, [0x21, 0, window, 0x26, 1, 0x7a, 9, 0x7f, 4]).Tick();
        Require(!game.State.Dialogs.ContainsKey(window) && game.State.Actors[0].Speed == 2, "the script reads the selected row after close and save restoration");

        game = Ff9Session.Restore(resources, ready);
        game.State.MenuEnabled = true;
        game.State.Dialogs[window] = new DialogState { TextId = 67, Step = 0, WaitTicks = 2 };
        game.State.Signal = 0;
        MovementTests.Commands(game, [0x8e, 0x26, 0, 23, 4]).Tick();
        Require(game.State.Dialogs.TryGetValue(window, out var raised) && raised.WaitTicks == 2 && game.State.Actors[0].Speed == 23, "raise windows consumes no arguments, preserves the wait and continues");
        game.State.DialogWaits.Add(new DialogWait(0, 0, window));
        game.State.Dialogs[0] = new DialogState { TextId = 130, Timer = 10 };
        game.State.Dialogs[9] = new DialogState { TextId = 130, Timer = 10 };
        game = Ff9Session.Restore(resources, game.Capture());
        Require(game.State.DialogsInDrawOrder().SequenceEqual([game.State.Dialogs[0], game.State.Dialogs[window], game.State.Dialogs[9]]), "raised text draws over new field windows and under the interface after loading");
        game.Tick(new FieldInput(Ff9Session.MenuButton, 0, 1));
        Require(game.State.Menu == null && game.State.Actors[game.Machine.ControlId].Position == start && game.State.Signal == 0, "modal wait blocks movement and menu on restore");
        game.Tick();
        Require(game.State.Signal == 1 && game.State.Dialogs[window].Step == 1, "signal emitted on final wait tick");
        game.State.Signal = 7;
        game = Ff9Session.Restore(resources, game.Capture());
        game.Tick();
        Require(game.State.Signal == 7, "completed dialog signal cannot replay");

        // A pre-typewriter save has the current WAIT, but no print clock or frozen name lengths.
        game = Ff9Session.Restore(resources, ready);
        game.State.Dialogs[window] = new DialogState { TextId = 154, Step = 0, WaitTicks = 1 };
        game = Ff9Session.Restore(resources, game.Capture());
        DialogState waiting = game.State.Dialogs[window];
        Require(waiting.SubstitutionLengths is { Length: > 0 } && waiting.WaitTicks == 1, "loading a pending wait resolves its timeline without spending the final tick");
        game.Tick();
        DialogPage resumedPage = game.Field.Page(154, 0);
        string prefix = resumedPage.Source[..resumedPage.Steps[0].VisibleLength];
        int previousLength = game.Progress.MessageParts(resources, game.Field, prefix, game.State.MessageValues).Sum(part => DialogPage.CharacterCount(part.Text));
        Require(waiting is { Step: 1, WaitTicks: 0, SignalFrame: 0 } && game.VisibleCharacters(waiting, resumedPage) == previousLength + 1, "the first tick after the wait starts the next printed segment");
    }

    internal static void TestHereIcon(Ff9Resources resources, byte[]? ready = null)
    {
        Ff9Session session;
        if (ready == null)
        {
            session = Ff9Session.NewGame(resources);
            session.SkipMovie();
            AdvanceUntil(session, state => state.UserControl, 5000);
        }
        else
        {
            session = Ff9Session.Restore(resources, ready);
        }
        Require(session.State.HereIcon == 59 && session.CurrentPrompt() == null, "control returns before the marker clock advances on the same field tick");
        session.Configuration.Settings = new PartySettings { HideHereIcon = true };
        MovementTests.Commands(session, [0x2d, 0x2e, 0xef, 0, 2, 4]).Tick();
        Require(session.State.UserControl && session.State.HereIcon == 0, "disabling the marker also suppresses a scripted mode 2 request");
        session.Tick(new FieldInput(Ff9Session.SelectButton));
        session.Tick();
        session.Tick();
        Require(session.CurrentPrompt() == InteractionPrompt.Here, "Select still locates the controlled actor with automatic markers disabled");
        MovementTests.Commands(session, [0x2d, 0xef, 0, 3, 4]).Tick();
        Require(!session.State.UserControl && session.State.HereIcon == 60, "forced scripted marker bypasses control and preferences");
        session.Tick();
        session.Tick();
        session.Tick();
        Require(session.CurrentPrompt() == InteractionPrompt.Here, "forced marker is visible without user control");

        session.Configuration.Settings = new PartySettings();
        MovementTests.Commands(session, [0x2d, 0x2e, 4]).Tick();
        Require(session.State.HereIcon == 0, "brief control handoff without activity has no marker");
        MovementTests.Commands(session, [0xef, 0, 2, 4]).Tick();
        Require(session.State.HereIcon == 60, "mode 2 needs no dialogue or animation");
        MovementTests.Commands(session, [0x2d, 0x20, 0, 9, 0, 105, 0, 0x20, 0, 9, 0, 105, 0, 0x2e, 4]).Tick();
        Require(session.State.HereIcon == 0, "two messages are below the automatic marker threshold");
        session = Ff9Session.Restore(resources, session.Capture());
        MovementTests.Commands(session, [0x20, 0, 9, 0, 105, 0, 0x21, 0, 9, 0x2e, 4]).Tick();
        Require(session.State.HereIcon == 60, "the third message after a restore qualifies a control handoff");
        MovementTests.Commands(session, [0x20, 0, 9, 0, 105, 0, 0x21, 0, 9, 4]).Tick();
        Require(session.State.HereIcon == 0, "opening dialogue clears the marker");
        byte player = checked((byte)session.Machine.ControlId);
        int idle = session.State.Actors[player].Idle;
        MovementTests.Commands(session, [0x2d, 0xbd, 0, player, (byte)idle, (byte)(idle >> 8), 0x2e, 4]).Tick();
        Require(session.State.HereIcon == 60, "scripted animation of the controlled actor qualifies a handoff without dialogue");
        session.Configuration.Settings = new PartySettings { HideHereIcon = true };
        MovementTests.Commands(session, [0xef, 0, 0, 0x2e, 4]).Tick();
        Require(session.State.HereIcon == 0, "disabled automatic markers stay hidden after a qualifying handoff");
    }

    private static void TestPrompts(Ff9Resources resources, byte[] ready)
    {
        Ff9Session session = Ff9Session.Restore(resources, ready);
        session.State.Bubble = 0;
        session = Ff9Session.Restore(resources, session.Capture());
        Require(session.CurrentPrompt() == InteractionPrompt.Question, "question icon code zero survives a save");
        session.Tick(new FieldInput(Ff9Session.SelectButton));
        Require(!session.State.Bubble.HasValue && session.State.HereIcon == 59, "script poll expires and select requests a marker");
        session.Tick();
        session.Tick();
        Require(session.CurrentPrompt() == InteractionPrompt.Here, "player marker follows the input delay");
        session.State.ActiveTimeEventIcon = 1;
        Require(session.ActiveTimeEventVisible, "event prompt during control");
        session.State.UserControl = false;
        Require(!session.ActiveTimeEventVisible, "event prompt suspended while control is disabled");
        session.State.ActiveTimeEventIcon |= 4;
        Require(session.ActiveTimeEventVisible, "scripted event prompt while control is disabled");
    }

    private static void TestOpeningSkip(Ff9Resources resources, byte[] start)
    {
        Ff9Session opening = Ff9Session.Restore(resources, start);
        for (int tick = 0; tick <= 3; tick++)
        {
            Ff9Session skipped = Ff9Session.Restore(resources, opening.Capture());
            Require(skipped.CanSkipMovie, "opening is skippable before playback and during the first image");
            skipped.SkipMovie();
            Ff9Session resumed = Ff9Session.Restore(resources, skipped.Capture());
            for (int i = 0; i < 50 && resumed.Field.Id == opening.Field.Id; i++)
            {
                skipped.Tick();
                resumed.Tick();
            }
            Require(resumed.Field.Id == 50 && !resumed.CanSkipMovie && !resumed.State.OpeningSkipRequested && resumed.Capture().AsSpan().SequenceEqual(skipped.Capture()), $"a skip at startup tick {tick} reaches the cargo hold with or without a restore");
            opening.Tick();
        }
    }

    private static void AdvanceUntil(Ff9Session game, Func<FieldState, bool> condition, int limit)
    {
        Ff9AutoPlayController controller = new(game);
        for (int i = 0; i < limit; i++)
        {
            if (condition(game.State))
            {
                return;
            }
            game.Tick(controller.NextInput());
        }
        throw new InvalidOperationException($"Expected event did not occur on map {game.State.Map} at frame {game.State.Frame}.");
    }

    private static void Require(bool value, string contract)
    {
        if (!value)
        {
            throw new InvalidOperationException(contract);
        }
    }
}
