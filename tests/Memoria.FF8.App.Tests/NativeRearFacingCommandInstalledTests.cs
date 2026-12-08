using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class NativeRearFacingCommandInstalledTests
{
    private const byte Command = 34;
    private const ushort Action = 7;
    private const string Caster = "party-0";

    [Theory]
    [InlineData(100, true)]
    [InlineData(200, false)]
    public void InstalledHudCommandUsesAuthoredResistanceAndRetainsFreeze(int resistance, bool landed)
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_REAR_FACING_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure a verified installed rear-facing command profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        ModDirectories locations = new(mods, [], mods, mods);
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.Combine(profile!, "Official"));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(0);
        if ((vitals.Records[0].Junction.GuardianForces & 1) == 0)
        {
            vitals = vitals.ToggleGuardianForceJunction(0, 0);
        }
        NativeGuardianForceAbilityExtension extension = Assert.Single(vitals.Definitions.AbilityExtensions, ability => ability.Kind == NativeGuardianForceAbilityKind.Command && ability.Parameter == Command);
        vitals = vitals.TeachGuardianForceAbility(0, extension.Ability).SetJunctionAbility(0, 0, extension.Ability, true);

        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        world.EnsureField();
        session.SetCharacterVitals(vitals with { CombatParty = [0, 3, 255] });
        BattleSession battle = world.PrepareBattleEntry(89, 0, 0, BattleAtbMode.Normal).Battle;
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: !landed);
        foreach (BattleCombatant enemy in battle.Combatants.Where(actor => !actor.IsPlayer))
        {
            enemy.NativeAtb = enemy.NativeAtb! with { Current = 0 };
        }
        TickUntil(battle, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null, "complete installed enemy initialization");
        foreach (BattleCombatant player in battle.Combatants.Where(actor => actor.IsPlayer))
        {
            player.NativeAtb = player.NativeAtb! with { Current = player.NativeAtb!.Maximum };
        }
        Assert.Contains(battle.ReadDefinition().NativeCommandVariants!, row => row.Command == Command && row.ActionId == Action && row.RearFacing is not null);
        TickUntil(battle, () => battle.CanChoosePlayerCommand(Caster), "caster ready");

        BattleInput? submitted = null;
        BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { }, execute: input =>
        {
            submitted = input;
            battle.QueueAction(input.ActorId!, input.TargetId!, input.Ability, input.ActionId);
        }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.SelectParty(Caster);
        int index = hud.ChoiceLabels.ToList().IndexOf("Distract");
        Assert.True(index >= 0, string.Join(", ", hud.ChoiceLabels));
        hud.Choose(index);
        if (hud.SelectingAction)
        {
            hud.Choose(0);
        }
        Assert.True(hud.SelectingTarget);
        BattleCombatant target = Assert.IsType<BattleCombatant>(hud.SelectedTarget);
        target.MutableNativeStatusResistances[22] = checked((byte)resistance);
        int hp = target.CurrentHp;
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal((Command << 16) | Action, submitted?.ActionId);
        BattleAttackCommand queued = Assert.Single(battle.QueuedActions, packet => packet.ActorId == Caster);
        Assert.Equal(Command, queued.NativeQueuedCommand);
        Assert.Equal(Action, queued.NativeAction?.ActionId);

        if (landed)
        {
            // Make the installed enemy reach a full gauge while the chosen player action owns the lane.
            target.NativeAtb = target.NativeAtb! with { Current = target.NativeAtb!.Maximum };
        }
        TickUntil(battle, () => target.LastNativeAction?.Command == Command, "authored contact");
        Assert.Equal(hp, target.CurrentHp);
        Assert.Equal(landed, (target.NativeStatus1 & 0x800000) != 0);
        if (!landed)
        {
            Assert.Null(target.NativeRearFacingFreeze);
            return;
        }
        NativeRearFacingFreeze freeze = Assert.IsType<NativeRearFacingFreeze>(target.NativeRearFacingFreeze);
        Assert.True(freeze.DelayReadyTurn);
        Assert.Equal(target.NativeAtb!.Maximum, freeze.Remaining);
        BattleAttackCommand heldTurn = Assert.Single(battle.QueuedActions, packet => packet.ExpandedAiCallback is { Stage: 1 } callback && callback.Actor.ActorId == target.Id);
        uint direction = assets.ReadNativeBattleGraphicsRules().Project(0, 0x800000);
        Assert.NotEqual(0u, direction);
        TickUntil(battle, () => (ReadModelStatus(battle, target.Id) & direction) != 0 && battle.ActiveAction is null, "installed effect mirrors the rear-facing status into the model");
        freeze = Assert.IsType<NativeRearFacingFreeze>(target.NativeRearFacingFreeze);

        // Seed an ordinary reaction request in a separate diagnostic snapshot of the real held turn.
        BattleAttackCommand reaction = heldTurn with { ExpandedAiCallback = heldTurn.ExpandedAiCallback! with { Stage = 2 } };
        BattleSnapshot checkpoint = battle.CaptureForContinuation();
        BattleSnapshot reactionCheckpoint = checkpoint with { QueuedActions = [.. checkpoint.QueuedActions, reaction] };
        BattleSession reacting = BattleSession.Restore(reactionCheckpoint);
        reacting.AttachRestoredPresentation(checkpoint.PresentationContinuation!.Resources, reactionCheckpoint);
        TickUntil(reacting, () => !reacting.QueuedActions.Contains(reaction), "target reaction bypasses the held ordinary turn");
        Assert.Contains(heldTurn, reacting.QueuedActions);
        Assert.Equal(direction, ReadModelStatus(reacting, target.Id) & direction);
        BattleSession restored = battle.ForkForContinuation();
        BattleCombatant restoredTarget = Assert.Single(restored.Combatants, actor => actor.Id == target.Id);
        Assert.Equal(freeze, restoredTarget.NativeRearFacingFreeze);
        BattleSession interrupted = battle.ForkForContinuation();
        BattleCombatant interruptedTarget = Assert.Single(interrupted.Combatants, actor => actor.Id == target.Id);
        const string attacker = "party-3";
        TickUntil(interrupted, () => interrupted.CanChoosePlayerCommand(attacker), "other player ready before the held turn");
        Assert.NotNull(interruptedTarget.NativeRearFacingFreeze);
        interrupted.QueueAttack(attacker, target.Id);
        TickUntil(interrupted, () => interruptedTarget.LastNativeAction?.Command == 1, "physical contact interrupts the hold");
        Assert.Equal(0u, interruptedTarget.NativeStatus1 & 0x800000);
        Assert.Null(interruptedTarget.NativeRearFacingFreeze);
        TickUntil(interrupted, () => !interrupted.QueuedActions.Contains(heldTurn), "interrupted held turn released");

        for (int tick = 0; tick < 2400 && target.NativeRearFacingFreeze is not null; tick++)
        {
            Assert.Contains(heldTurn, battle.QueuedActions);
            Assert.Equal(target.NativeAtb!.Maximum, target.NativeAtb.Current);
            battle.Tick();
            restored.Tick();
        }
        Assert.Null(target.NativeRearFacingFreeze);
        Assert.Null(restoredTarget.NativeRearFacingFreeze);
        TickUntil(battle, () => (target.NativeStatus1 & 0x800000) == 0, "original ready turn resets direction");
        TickUntil(restored, () => (restoredTarget.NativeStatus1 & 0x800000) == 0, "forked ready turn resets direction");
        Assert.DoesNotContain(heldTurn, battle.QueuedActions);
        Assert.Equal(battle.Frame, restored.Frame);
        Assert.Equal(target.NativeAtb, restoredTarget.NativeAtb);
        TickUntil(battle, () => (ReadModelStatus(battle, target.Id) & direction) == 0, "native forward-direction descriptor");
        TickUntil(restored, () => (ReadModelStatus(restored, target.Id) & direction) == 0, "forked forward-direction descriptor");
        Assert.Equal(battle.Frame, restored.Frame);
    }

    private static uint ReadModelStatus(BattleSession battle, string targetId)
    {
        return Assert.Single(battle.Presentation!.Graphics.ActorModels.Enemies.Entries, entry => entry.Owner is BattleEnemyActorModel model && model.Actor.ActorId == targetId).State.Flags8!.Value;
    }

    private static void TickUntil(BattleSession battle, Func<bool> complete, string boundary)
    {
        for (int tick = 0; tick < 2400 && !complete(); tick++)
        {
            battle.Tick();
        }
        Assert.True(complete(), $"Battle did not reach {boundary}. Recent events: {string.Join(", ", battle.Events.TakeLast(8))}");
    }
}
