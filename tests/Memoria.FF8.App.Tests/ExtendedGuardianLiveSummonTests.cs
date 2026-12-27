using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class ExtendedGuardianLiveSummonTests
{
    [Theory]
    [InlineData("memoria/odin")]
    [InlineData("memoria/gilgamesh")]
    [InlineData("memoria/phoenix")]
    [InlineData("memoria/boko")]
    [InlineData("memoria/minimog")]
    [InlineData("memoria/moomba")]
    [InlineData("memoria/angelo")]
    public void NamedGuardianCompletesFromBattleMenu(string key)
    {
        using ExtendedGuardianLiveFixture fixture = new();
        GameAssets assets = fixture.Assets;
        string directory = TestResources.GameDirectory;
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory, assets.ReadColdProcessNativeBattleMemory());
        GameSession session = new(field with
        {
            GlobalRandom = new(917),
            SavedBattleFlags = assets.ReadNewGameSavedBattleFlags(),
            Economy = key == "memoria/phoenix" ? field.Economy!.AddItem(31, 1, out _) : field.Economy
        });
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, resources: fixture.Host.Resources, sharedAssets: assets, modelOverrides: fixture.Host);
        int row = key == "memoria/angelo" ? 4 : 3;
        world.EnsureField();
        (int guardianId, string expectedName) = fixture.AcquireAndName(world, session, key);
        Assert.Null(world.PendingEntityName);
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            NativeCharacterVitals vitals = current.State.CharacterVitals!.DeepCopy();
            GuardianDefinition guardian = Assert.IsType<GuardianDefinition>(vitals.GetGuardianDefinition(guardianId));
            Assert.Equal(key, guardian.Id);
            Assert.True(vitals.IsGuardianAvailable(guardianId));
            Assert.True(vitals.GuardianForces[guardianId].HitPoints > 0);
            // Let the player call this GF without an opening or periodic automatic summon.
            if (guardian.PassiveAbility != 0)
            {
                vitals = vitals.SetGuardianForcePassiveAbilityEnabled(guardianId, guardian.PassiveAbility, false);
            }
            byte[] party = [0, 1, 2, checked((byte)row)];
            foreach (byte member in party)
            {
                NativeCharacterVital character = vitals.Records[member];
                vitals.Records[member] = character with { MemberFlags = (ushort)(character.MemberFlags | 1) };
            }
            vitals = vitals.WithBattleParty(party, party.Length).Rest();
            if (guardian.Unlock == GuardianUnlock.Angelo)
            {
                Assert.False(vitals.CanAssignGuardian(0, guardianId));
            }
            Assert.True(vitals.CanAssignGuardian(row, guardianId));
            int previous = Array.FindIndex(vitals.Records, member => member.Junction.GuardianForceAssignments.Contains(guardianId));
            if (previous < 0)
            {
                vitals = vitals.ToggleGuardianForceJunction(row, guardianId);
            }
            else if (previous != row)
            {
                vitals = vitals.ReassignGuardianForceJunction(row, guardianId, previous);
            }
            int command = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)3) + 20;
            Assert.True(vitals.GuardianForces[guardianId].HasLearnedAbility(command));
            vitals = vitals.SetJunctionAbility(row, 0, command, command: true);
            if (guardian.Unlock == GuardianUnlock.Phoenix)
            {
                vitals.Records[1] = vitals.Records[1] with { HitPoints = new(0, 0), Status = 1 };
            }
            if (guardian.Unlock == GuardianUnlock.MiniMog)
            {
                NativeGuardianForceVital mog = vitals.GuardianForces[guardianId];
                vitals.GuardianForces[guardianId] = mog with { HitPoints = checked((ushort)(mog.HitPoints / 2)) };
            }
            current.SetCharacterVitals(vitals);
        });

        BattleSession battle = ExpandedBattleInstalledEntry.Start(world);
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        BattleCombatant caster = Assert.Single(battle.Combatants, member => member.Id == $"party-{row}");
        Assert.Contains(guardianId, caster.EquipmentIds);
        for (int tick = 0; tick < 2400 && (!battle.CanChoosePlayerCommand(caster.Id) || battle.ActiveAction is not null); tick++)
        {
            if (battle.ActiveAction is null && process.ActiveActionToken is null && battle.QueuedActions.Count == 0)
            {
                world.ApplyBattleInput(new(BattleInputKind.AdvanceTurn));
            }
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(battle.CanChoosePlayerCommand(caster.Id));
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        BattleHudController hud = new(battle, (_, _) => Assert.Fail("Unexpected physical attack."), () => Assert.Fail("Unexpected debug command."),
            () => world.ApplyBattleInput(new(BattleInputKind.AdvanceTurn)), execute: input => world.ApplyBattleInput(input),
            guardianForceName: id => LiveMenuData.GuardianForceName(session.State, id, world.Events.Scene.Names, catalog), battleNames: world.Events.Scene.Names);
        hud.SelectParty(caster.Id);
        Assert.Equal(caster.Id, hud.SelectedActor?.Id);
        int commandIndex = hud.Commands.ToList().IndexOf(BattleAbility.GuardianForce);
        Assert.InRange(commandIndex, 0, hud.Commands.Count - 1);
        hud.Choose(commandIndex);
        Assert.True(hud.SelectingAction);
        int choice = hud.ActionChoices.ToList().FindIndex(action => action.Id == guardianId);
        Assert.InRange(choice, 0, hud.ActionChoices.Count - 1);
        Assert.Equal(expectedName, hud.ChoiceLabels[choice]);
        BattleGuardianSummon plan = Assert.IsType<BattleGuardianSummon>(hud.ActionChoices[choice].GuardianSummon);
        hud.Choose(choice);
        Assert.True(hud.SelectingTarget);
        Assert.NotEmpty(hud.Targets);
        int start = battle.Events.Count;
        hud.Navigate(MenuInput.Confirm);
        BattleGuardianForceCast charge = Assert.Single(battle.GuardianForceCasts);
        Assert.Equal(guardianId, charge.Command.ActionId);
        Assert.Equal(caster.Id, charge.ActorId);
        BattleUiTests.TestCanvas charging = new();
        hud.BuildView().Draw(charging, new UiTheme());
        Assert.Contains(expectedName, charging.Texts);

        BattleModelOwner owner = battle.ReadPresentationModelOwner(caster.Id);
        HashSet<BattleActionHeaderReference> headers = [];
        ushort? requestedEffect = null;
        bool animation = false;
        bool contact = false;
        for (int tick = 0; tick < 6000 && !battle.Events.Skip(start).Any(entry => entry.ActorId == caster.Id && entry.Kind == "ActionComplete"); tick++)
        {
            if (battle.GuardianForceCasts.Count > 0 && battle.ActiveAction is null && process.ActiveActionToken is null && battle.QueuedActions.Count == 0)
            {
                world.ApplyBattleInput(new(BattleInputKind.AdvanceTurn));
            }
            world.ApplyBattleInput(new(BattleInputKind.Tick));
            foreach (var header in process.ActionPackets.PublishedHeaders())
            {
                if (header.Slot.Command != 254 || header.Slot.Source != owner || !headers.Add(header.Reference))
                {
                    continue;
                }
                Assert.Equal(64 + guardianId, header.Slot.Action);
                Assert.Contains(plan.Attacks, attack => attack.MagicId == header.Slot.Effect && attack.SummonEffect == header.Slot.PresentationData?.SummonEffect);
                requestedEffect = header.Slot.Effect;
            }
            animation |= requestedEffect is ushort effect && process.Graphics.OriginalEffect?.RequestedEffect == effect;
            if (headers.Count > 0 && process.LastFrameServices?.ReadOrderedReceipts().OfType<NativeBattlePresentationContactReceived>().Any() == true)
            {
                contact = true;
            }
        }
        Assert.Single(headers);
        Assert.True(animation, $"{key} did not start its requested effect {requestedEffect}.");
        Assert.True(contact);
        Assert.Single(battle.Events.Skip(start), entry => entry.ActorId == caster.Id && entry.Kind == "GuardianForceReady" && entry.Amount == guardianId);
        Assert.Single(battle.Events.Skip(start), entry => entry.ActorId == caster.Id && entry.Kind == "ActionComplete");
        Assert.Empty(battle.GuardianForceCasts);
        Assert.Null(process.ActiveActionToken);
        if (key == "memoria/phoenix")
        {
            Assert.True(battle.Combatants.Single(member => member.Id == "party-1").IsAlive);
        }
        if (key == "memoria/minimog")
        {
            Assert.Contains(battle.Events.Skip(start), entry => entry.ActorId == caster.Id && entry.Kind == "GuardianForceHealing" && entry.Amount > 0);
        }
    }
}
