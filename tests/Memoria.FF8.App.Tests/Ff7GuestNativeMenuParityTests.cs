using System.Reflection;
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
public sealed class Ff7GuestNativeMenuParityTests
{
    [Theory]
    [InlineData(0x20000u, 2)]
    [InlineData(0x40000u, 3)]
    public void Attack_limit_magic_recovery_and_cast_count_follow_the_same_source_controls(uint repeatStatus, int repeatCount)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root) && Directory.Exists(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        using BattleAssets assets = new(ff8Root!);
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
        int row = origin.FindPhysicalRow(0);
        const int allyMaximumHp = 2200;
        const int allyHp = 100;
        int magicCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
        NativeCharacterVital squall = origin.Records[row];
        origin.Records[row] = squall with { HitPoints = new(1, 1), Junction = squall.Junction with { Commands = (uint)magicCommand } };
        BattleActionDefinition[] definitions = assets.ActionDefinitions.Where(action => action.Ability == BattleAbility.Magic && action.Name is "Fire" or "Cure").ToArray();
        BattleActionDefinition fire = Assert.Single(definitions, action => action.Name == "Fire");
        BattleActionDefinition cure = Assert.Single(definitions, action => action.Name == "Cure");
        foreach (BattleActionDefinition spell in definitions)
        {
            origin = origin.ChangeMagicStock(row, spell.Id, 5, MagicOperationReason.ScriptReward, out _);
        }
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(origin) };
        using Ff7Session initial = Ff7Session.NewGame(installation);
        CombinedSessionSave entry = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = initial.Capture(),
            Mappings = CharacterMappingAssociations.Assign([], 0, 0)
        }, document);

        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(400, 280);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, entry, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8Root!);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        scene.ConfigureSharedControls(new KeyboardInput { Profile = ControlsProfile.CreateDefault() }, new GameplayClock());
        scene.Continue(entry);
        scene.PrepareMappedCombatForSwitch();
        Ff7Session host = scene.Session!;
        host.Host.Execute(new(1L << 59, 0, 7, 0, new FieldPartyCommand(FieldPartyOperation.Replace, 0, 1, 255)));
        host.Host.StartEncounter(new(host.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(303)), 4);
        Ff7BattleSession beforeStatus = CrossoverGuestLifecycleMotionTests.EnterBattleScene(scene, Draw);
        CombinedSessionSave pending = scene.Capture();
        Ff7BattleSnapshot opening = beforeStatus.Capture();
        opening = opening with
        {
            Actors = opening.Actors.Select(actor => actor.Actor.Slot == 1
                ? actor with { Actor = actor.Actor with { HitPoints = allyHp, MaxHitPoints = allyMaximumHp } } : actor).ToArray(),
            GuestOriginStatuses = [new(0, repeatStatus | Ff7GuestBattleStatuses.OriginAura)]
        };
        scene.Continue(pending with { Ff7 = pending.Ff7! with { Battle = opening } });
        Ff7BattleSession battle = CrossoverGuestLifecycleMotionTests.EnterBattleScene(scene, Draw);
        for (int tick = 0; tick < 2400 && battle.ReadyPlayer != 0; tick++)
        {
            battle.Advance();
        }
        Assert.Equal(0, battle.ReadyPlayer);
        Assert.Equal(new[] { 1, repeatCount }, battle.GuestMagicCastCounts(0, checked((ushort)fire.Id)));
        Assert.NotEqual(0u, battle.GetGuestOriginBattleStatuses(0) & Ff7GuestBattleStatuses.OriginAura);
        CrossoverMixedBattle mixed = Assert.IsType<CrossoverMixedBattle>(typeof(Ff7Scene).GetField("mixedCombat", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene));
        CrossoverGuestHostActions guest = mixed.Actions;
        Assert.True(guest.LimitReady, $"Source Crisis {guest.CaptureActor().LimitSelection}, host readiness {battle.GetGuestLimitReadyAt(0)}, guest HP {battle.Actors[0].Actor.HitPoints}.");
        Draw();

        BattleNativeLimitFamilyDefinition limit = assets.ReadNativeLimitFamily(BattleLimitFamily.Renzokuken);
        BattleSession originBattle = new(new()
        {
            Combatants =
            [
                new() { Id = "squall", Name = "Squall", IsPlayer = true, CurrentHp = 1, MaximumHp = battle.GuestVitals!.MaximumHp, Magic = 30,
                    InitialAtb = BattleSession.AtbMaximum, NativeStatus1 = repeatStatus | Ff7GuestBattleStatuses.OriginAura, Abilities = [BattleAbility.Attack, BattleAbility.Magic],
                    MagicStocks = definitions.Select(spell => new BattleStock(spell.Id, 5)).ToArray(), NativeLimit = limit.Definition, NativeLimitFamilies = [limit],
                    WeaponProfile = assets.ReadWeaponProfile(squall.Weapon) },
                new() { Id = "ally", Name = "Ally", IsPlayer = true, CurrentHp = allyHp, MaximumHp = allyMaximumHp },
                new() { Id = "enemy", Name = "Enemy", CurrentHp = 100, MaximumHp = 100 }
            ],
            NativeLimitsDisabled = false,
            NativeFieldBattleRules = 0,
            NativeCommandNames = assets.ReadNativeCommandNames(),
            ActionDefinitions = definitions
        }, BattleAtbMode.TurnBased);
        List<BattleInput> submitted = [];
        BattleHudController native = new(originBattle, (_, _) => { }, () => { }, () => { }, execute: submitted.Add, readPresentationUi: BattleHudTestPresentation.Visible);
        Assert.Equal(new[] { 1, repeatCount }, originBattle.GetPlayerMagicCastCounts("squall", fire.Id));

        Press(MenuInput.Right, Keys.Right);
        Assert.Equal(BattleAbility.LimitBreak, native.SelectedCommand);
        Assert.Contains(scene.BattlePointerRows, pointer => pointer.Category?.Name == "Limit" && pointer.Argument < 0);
        Assert.DoesNotContain(scene.BattlePointerRows, pointer => pointer.Category?.Name == "Limit" && pointer.Argument is null);
        Step(Keys.Right, Keys.X);
        native.SetNativeCommandButtons(0x2000);
        native.Navigate(MenuInput.Confirm);
        Draw();
        Assert.Equal(BattleWaitInteraction.Target, native.WaitInteraction);
        Assert.Equal(native.WaitInteraction, scene.CurrentGuestBattleInteraction);
        Press(MenuInput.Cancel, Keys.C);
        Assert.Equal(BattleWaitInteraction.Commands, native.WaitInteraction);
        Assert.Equal(native.WaitInteraction, scene.CurrentGuestBattleInteraction);

        Press(MenuInput.Down, Keys.Down);
        Press(MenuInput.Confirm, Keys.X);
        AssertMagicPage(fire);
        Press(MenuInput.PageDown, Keys.PageDown);
        Assert.Equal(repeatCount, native.MagicCastCount);
        Assert.Equal(native.MagicCastCount, SelectedGuestCastCount());
        Assert.Equal(BattleWaitInteraction.MagicCastCount, native.WaitInteraction);
        Assert.Equal(native.WaitInteraction, scene.CurrentGuestBattleInteraction);
        Press(MenuInput.Confirm, Keys.X);
        Assert.Equal(native.MagicCastCount, SelectedGuestCastCount());
        Assert.Equal(BattleWaitInteraction.Target, scene.CurrentGuestBattleInteraction);
        Press(MenuInput.Cancel, Keys.C);
        AssertMagicPage(fire);
        Assert.Empty(submitted);
        Assert.DoesNotContain(battle.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>(), command => command.ActorSlot == 0);

        Press(MenuInput.PageDown, Keys.PageDown);
        Assert.Equal(1, native.MagicCastCount);
        Assert.Equal(native.MagicCastCount, SelectedGuestCastCount());
        Press(MenuInput.Right, Keys.Right);
        AssertMagicPage(cure);
        Press(MenuInput.Alternate, Keys.S);
        Assert.Equal("ally", native.SelectedTarget?.Id);
        Assert.Equal(native.WaitInteraction, scene.CurrentGuestBattleInteraction);
        Assert.Equal(1, HighlightedBattleTarget().Slot);
        Press(MenuInput.Cancel, Keys.C);
        AssertMagicPage(cure);

        Press(MenuInput.Left, Keys.Left);
        AssertMagicPage(fire);
        Press(MenuInput.Confirm, Keys.X);
        Assert.Equal(1, SelectedGuestCastCount());
        Step();
        int enemySlot = HighlightedBattleTarget().Slot;
        Assert.InRange(enemySlot, 4, 9);
        Press(MenuInput.Confirm, Keys.X);
        Assert.Single(submitted, input => input.ActionId == fire.Id && input.TargetId == "enemy" && input.MagicTargets.IsDefaultOrEmpty);
        for (int attempt = 0; attempt < 300 && scene.BattleTargetConfirmationPending; attempt++)
        {
            Thread.Sleep(10);
            Step();
        }
        Assert.Null(scene.BattleCommandRejectionReason);
        Ff7BattleSnapshot submittedBattle = battle.Capture();
        Ff7BattleQueuedCommand queued = Assert.Single(submittedBattle.Queue.Ready.OfType<Ff7BattleQueuedCommand>(), command => command.ActorSlot == 0);
        Assert.Equal((byte)Ff7BattleCommand.Magic, queued.CommandId);
        Assert.Equal((ushort)fire.Id, queued.Argument);
        Assert.Equal((ushort)(1 << enemySlot), queued.TargetMask);
        Assert.True(queued.MagicSelectionConfirmed);
        Assert.Null(queued.MagicSequenceId);
        Assert.Empty(submittedBattle.GuestMagicSequences);

        void Press(MenuInput command, Keys key)
        {
            Step();
            Step(key);
            native.SetNativeCommandButtons(key == Keys.Right ? (ushort)0x2000 : (ushort)0);
            native.Navigate(command);
            Draw();
        }

        void AssertMagicPage(BattleActionDefinition expected)
        {
            Assert.True(native.ShowingMagicList);
            Assert.Equal(expected.Id, Assert.Single(native.ActionChoices).Id);
            Assert.Equal(expected.Id, Assert.Single(scene.BattlePointerRows, pointer => pointer.Category?.Name == "Magic" && pointer.Argument >= 0 && pointer.Target is null).Argument);
        }

        int SelectedGuestCastCount() => (int)typeof(Ff7Scene).GetField("battleMagicCastCount", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene)!;

        (int Slot, int Identity) HighlightedBattleTarget() => Assert.IsType<(int Slot, int Identity)>(typeof(Ff7Scene).GetField("highlightedBattleTarget", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene));

        void Step(params Keys[] keys)
        {
            scene.Update(new(TimeSpan.Zero, TimeSpan.Zero), new KeyboardState(keys));
            Assert.Null(scene.Error);
        }

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new(0, 0, 400, 280));
            Assert.Null(scene.Error);
        }
    }
}
