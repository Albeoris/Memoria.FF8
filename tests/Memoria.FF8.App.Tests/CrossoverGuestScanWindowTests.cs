using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverGuestScanWindowTests
{
    [Theory]
    [InlineData(false, Keys.X)]
    [InlineData(true, Keys.C)]
    public void Scan_cast_draws_native_effect_and_viewer_and_preserves_legacy_windows(bool multipleGuests, Keys dismiss)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        using BattleAssets assets = new(ff8Root!);
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
        int row = origin.FindPhysicalRow(0);
        int magicCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
        int drawCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)6) + 20;
        NativeCharacterVital squall = origin.Records[row];
        origin.Records[row] = squall with { Junction = squall.Junction with { Commands = (uint)(magicCommand | drawCommand << 8) } };
        origin = origin.ChangeMagicStock(row, CrossoverGuestHostActions.ScanMagicId, 1, MagicOperationReason.ScriptReward, out _);
        GameplaySaveComponentDocument sourceDocument = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(origin) };
        using Ff7Session initial = Ff7Session.NewGame(installation);
        CharacterAppearanceMapping[] mappings = CharacterMappingAssociations.Assign([], 0, 0);
        if (multipleGuests)
        {
            mappings = CharacterMappingAssociations.Assign(mappings, 1, 1);
        }
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = initial.Capture(),
            Mappings = mappings
        }, sourceDocument);

        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(320, 240);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, source, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8Root!);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        scene.ConfigureSharedControls(new KeyboardInput { Profile = ControlsProfile.CreateDefault() }, new GameplayClock());
        Ff7BattleSession battle = EnterReadyBattle(source);
        BattleActionDefinition nativeScan = assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == CrossoverGuestHostActions.ScanMagicId);
        BattleSession originBattle = new(new()
        {
            Name = "Scan command input",
            NativeScannedModels = new(NativeInputConfiguration.OriginalInitHash, [0, 0, 0, 0, 0]),
            Combatants =
            [
                new() { Id = "guest", Name = "Squall", IsPlayer = true, CurrentHp = 100, MaximumHp = 100, InitialAtb = BattleSession.AtbMaximum,
                    Abilities = [BattleAbility.Attack, BattleAbility.Magic, BattleAbility.Draw], MagicStocks = [new(CrossoverGuestHostActions.ScanMagicId, 1)] },
                new() { Id = "foe", Name = "Foe", ModelId = 1, CurrentHp = 100, MaximumHp = 100 }
            ],
            ActionDefinitions = [nativeScan]
        }, BattleAtbMode.Normal);
        List<BattleInput> originSubmitted = [];
        BattleHudController originHud = new(originBattle, (_, _) => { }, () => { }, () => { }, execute: originSubmitted.Add, readPresentationUi: BattleHudTestPresentation.Visible);
        Step(0, Keys.Left);
        originHud.Navigate(MenuInput.Left);
        Assert.True(originHud.ShowingScanCommandPage);
        Assert.Equal(originHud.WaitInteraction, scene.CurrentGuestBattleInteraction);
        Draw();
        var scan = Assert.Single(scene.BattlePointerRows, row => row.Category?.Name == "Scan" && row.Argument == CrossoverGuestHostActions.ScanMagicId);
        Click(scan.Bounds);
        BattleCombatant originActor = originBattle.Combatants.Single(actor => actor.IsPlayer);
        BattleCombatant originEnemy = originBattle.Combatants.Single(actor => !actor.IsPlayer);
        Assert.True(originHud.ScanCommandAvailable, $"Installed Scan {nativeScan.NativeAction}; admitted {originBattle.SupportsExpandedAction(nativeScan)}, stock {originBattle.GetAvailableMagicCasts(originActor.Id, nativeScan.Id)}, reveal {originBattle.CanRecordPartyScan(originEnemy)}, target {BattleSession.IsValidSelectedActionTarget(originActor, nativeScan, originEnemy)}.");
        originHud.Navigate(MenuInput.Confirm);
        Assert.Equal(BattleWaitInteraction.Target, originHud.WaitInteraction);
        Assert.Equal(originHud.WaitInteraction, scene.CurrentGuestBattleInteraction);
        originHud.Navigate(MenuInput.Confirm);
        Assert.False(originHud.ShowingScanCommandPage);
        Draw();
        var targetRow = scene.BattlePointerRows.First(row => row.Category?.Name == "Scan" && row.Target is not null);
        int selected = targetRow.Target!.Value.Slot;
        Step(0);
        Click(targetRow.Bounds);
        Ff7BattleQueuedCommand queued = Assert.Single(battle.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>(), command => command.ActorSlot == 0);
        BattleInput nativeQueued = Assert.Single(originSubmitted);
        Assert.Equal(BattleAbility.Magic, nativeQueued.Ability);
        Assert.Equal("foe", nativeQueued.TargetId);
        Assert.Equal(nativeQueued.ActionId, queued.GuestAbility);
        Assert.Equal((ushort)(1 << selected), queued.TargetMask);
        var mixedField = typeof(Ff7Scene).GetField("mixedCombat", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        CrossoverGuestHostActions guest = ((CrossoverMixedBattle)mixedField.GetValue(scene)!).GuestAt(0)!;
        uint initialHp = battle.ReadTargetScan(selected, "Scan").Hp;
        bool drewOpening = false;
        for (int tick = 0; tick < 600 && guest.VisibleScan is null; tick++)
        {
            Step(1d / 30);
            Assert.Null(scene.BattleCommandRejectionReason);
            if (guest.EffectVisual is { Ordering: { } ordering, HideArena: false } && ordering.Packets.Any(packet => packet.PilotGeometry?.Identity.Effect == 40))
            {
                Draw();
                drewOpening = true;
            }
        }
        Assert.True(drewOpening);
        Ff7TargetScan result = Assert.IsType<Ff7TargetScan>(guest.VisibleScan);
        Assert.Equal(selected, result.Slot);
        Assert.Equal(battle.Name(selected), result.Name);
        Assert.True(scene.Session!.IsEnemyScanned(result.EnemyId));
        Assert.False(scene.CanSaveMemoria);
        Assert.Throws<InvalidOperationException>(() => scene.CapturePlayerSave(5));
        Assert.True(guest.EffectVisual?.HideArena);
        Draw();
        uint[] viewerPixels = GpuTestDevice.Read(target).Select(pixel => pixel.PackedValue).ToArray();
        Assert.True(viewerPixels.Distinct().Count() > 16);
        Step(0.35);
        Draw();
        var sceneBuffer = (GpuTriangleRenderer)typeof(Ff7Scene).GetField("triangles", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scene)!;
        Color[] scenePixels = GpuTestDevice.Read(sceneBuffer.Target);
        Color[] modelArea = Enumerable.Range(36, 124).SelectMany(y => scenePixels.Skip(y * sceneBuffer.Target.Width + 10).Take(130)).ToArray();
        Assert.Contains(modelArea, pixel => pixel.B > 12 && pixel.R < 5 && pixel.G < 5);
        Assert.Contains(modelArea, pixel => pixel.R > 15 && pixel.G > 25);
        Step(0.10, Keys.Right);
        Draw();
        Assert.False(viewerPixels.SequenceEqual(GpuTestDevice.Read(target).Select(pixel => pixel.PackedValue)));
        Step(0);
        Step(0, dismiss);
        for (int tick = 0; tick < 300 && guest.ScanOwnsPresentation; tick++)
        {
            Step(1d / 30);
        }
        Assert.False(guest.ScanOwnsPresentation);
        Assert.Null(guest.LeasedCamera);
        Assert.Equal(initialHp, battle.ReadTargetScan(selected, "Scan").Hp);

        CombinedSessionSave finished = scene.Capture();
        CrossoverGuestScanWindow published = Assert.IsType<CrossoverGuestScanWindow>(ReadScan(finished));
        Assert.Equal(CrossoverGuestScanPhase.Dismissed, published.Phase);
        Assert.Equal(JsonSerializer.Serialize(result), JsonSerializer.Serialize(published.Target));
        JsonObject legacyPending = JsonNode.Parse(finished.MixedBattlePayload!)!.AsObject();
        legacyPending["GuestScan"] = JsonSerializer.SerializeToNode(published with { Phase = CrossoverGuestScanPhase.Pending });
        CombinedSessionSave pending = finished with { MixedBattlePayload = JsonSerializer.SerializeToUtf8Bytes(legacyPending) };

        ColdContinue(pending);
        Assert.Equal(CrossoverGuestScanPhase.Pending, ReadScan(scene.Capture())!.Phase);
        long heldTick = scene.Session!.Battle!.Tick;
        Step(0);
        Assert.Equal(CrossoverGuestScanPhase.Opened, ReadScan(scene.Capture())!.Phase);
        Step(0);
        Step(0.06, Keys.Right, Keys.Up);
        Step(0.10);
        CombinedSessionSave opened = scene.Capture();
        CrossoverGuestScanWindow moved = Assert.IsType<CrossoverGuestScanWindow>(ReadScan(opened));
        Assert.NotEqual(0, moved.Yaw);
        Assert.NotEqual(0, moved.Pitch);
        Assert.InRange(moved.IdleDelay, 0.001, CrossoverGuestScanWindow.ManualRotationDelay);
        Assert.Equal(heldTick, scene.Session.Battle.Tick);
        Draw();
        uint[] pixels = GpuTestDevice.Read(target).Select(pixel => pixel.PackedValue).ToArray();
        Assert.True(pixels.Distinct().Count() > 16);

        ColdContinue(opened);
        Draw();
        Assert.True(GpuTestDevice.Read(target).Select(pixel => pixel.PackedValue).Distinct().Count() > 16);
        CrossoverGuestScanWindow restored = Assert.IsType<CrossoverGuestScanWindow>(ReadScan(scene.Capture()));
        Assert.Equal(JsonSerializer.Serialize(moved), JsonSerializer.Serialize(restored));
        Step(0.10);
        CrossoverGuestScanWindow cooling = Assert.IsType<CrossoverGuestScanWindow>(ReadScan(scene.Capture()));
        Assert.Equal(moved.Yaw, cooling.Yaw);
        Assert.Equal(moved.Pitch, cooling.Pitch);
        Assert.True(cooling.IdleDelay < moved.IdleDelay);
        Assert.Equal(heldTick, scene.Session!.Battle!.Tick);

        Step(0, dismiss);
        CombinedSessionSave dismissed = scene.Capture();
        Assert.Equal(CrossoverGuestScanPhase.Dismissed, ReadScan(dismissed)!.Phase);
        ColdContinue(dismissed);
        Step(0);
        Assert.Equal(CrossoverGuestScanPhase.Dismissed, ReadScan(scene.Capture())!.Phase);
        Draw();
        Assert.False(pixels.SequenceEqual(GpuTestDevice.Read(target).Select(pixel => pixel.PackedValue)));

        JsonObject legacy = JsonNode.Parse(dismissed.MixedBattlePayload!)!.AsObject();
        Assert.True(legacy.Remove("GuestScan"));
        ColdContinue(dismissed with { MixedBattlePayload = JsonSerializer.SerializeToUtf8Bytes(legacy) });
        Step(0);
        CombinedSessionSave afterLegacy = scene.Capture();
        Assert.Null(ReadScan(afterLegacy));
        Assert.True(scene.Session!.IsEnemyScanned(published.Target.EnemyId));

        foreach (CombinedSessionSave state in new[] { pending, opened, dismissed, afterLegacy })
        {
            Assert.Equal(published.Target.EnemyId, Assert.Single(state.Ff7!.ScannedEnemies!));
            Assert.Equal(JsonSerializer.Serialize(pending.Ff7!.Battle!.Random), JsonSerializer.Serialize(state.Ff7.Battle!.Random));
            CrossoverGuestEncounterSnapshot actions = ReadActions(state);
            CrossoverGuestCommittedSpell debit = Assert.Single(actions.CommittedSpells!.Value);
            Assert.Equal(CrossoverGuestHostActions.ScanMagicId, debit.Spell);
            Assert.Equal(0, debit.DrawQuantity);
        }

        NativeCharacterVitals unstocked = origin.ChangeMagicStock(row, CrossoverGuestHostActions.ScanMagicId, -1, MagicOperationReason.ScriptRemoval, out _);
        CombinedSessionSave noStock = CrossoverSaveAdapter.WithFf8(source, sourceDocument with { Characters = GameplaySaveCharacters.Capture(unstocked) });
        Ff7BattleSession knownBattle = EnterReadyBattle(noStock, formation: 303);
        Step(0);
        Step(0, Keys.Left);
        Step(0, Keys.X);
        Draw();
        Assert.Contains(scene.BattlePointerRows, row => row.Category?.Name == "Scan" && row.Argument == CrossoverGuestHostActions.ScanMagicId && row.Target is null);
        Assert.DoesNotContain(scene.BattlePointerRows, row => row.Target is not null);
        Step(0, Keys.Right);
        Draw();
        Assert.Contains(scene.BattlePointerRows, row => row.Category?.Command == Ff7BattleCommand.Attack);

        Ff7BattleActorState[] enemies = knownBattle.Actors.Where(actor => actor.Actor.Slot >= 4).ToArray();
        Assert.Equal(2, enemies.Select(enemy => enemy.Identity).Distinct().Count());
        Ff7BattleActorState knownEnemy = enemies[^1];
        scene.Session!.RecordTargetScan(knownBattle.ReadTargetScan(knownEnemy.Actor.Slot, published.Target.Title));
        Step(0);
        Click(Assert.Single(scene.BattlePointerRows, row => row.Category?.Name == "Scan" && row.Argument < 0).Bounds);
        Step(0, Keys.X);
        Draw();
        var knownTarget = scene.BattlePointerRows.First(row => row.Target is not null).Target!.Value;
        Assert.Equal(knownEnemy.Identity, knownTarget.Identity);
        long reviewTick = knownBattle.Tick;
        string beforeReview = JsonSerializer.Serialize(knownBattle.Capture());
        Step(0);
        Step(0.10, Keys.X);
        Draw();
        Assert.Empty(scene.BattlePointerRows);
        Step(0.10);
        Assert.Equal(reviewTick, knownBattle.Tick);
        Step(0, Keys.Right);
        Draw();
        Assert.Contains(scene.BattlePointerRows, row => row.Target == knownTarget);
        Assert.Equal(beforeReview, JsonSerializer.Serialize(knownBattle.Capture()));
        Assert.Empty(ReadActions(scene.Capture()).CommittedSpells!.Value);
        Assert.Null(ReadScan(scene.Capture()));

        Step(0);
        Step(0, Keys.C);
        Step(0);
        Step(0, Keys.Right);
        Draw();
        var draw = Assert.Single(scene.BattlePointerRows, row => row.Category?.Name == "Draw" && row.Argument is null);
        Step(0);
        Click(draw.Bounds);
        originHud.Choose(originHud.Commands.ToList().IndexOf(BattleAbility.Draw));
        Assert.False(originHud.ShowingDrawList);
        Assert.Equal(BattleWaitInteraction.Commands, originHud.WaitInteraction);
        Assert.Equal(originHud.WaitInteraction, scene.CurrentGuestBattleInteraction);
        Assert.Equal("No drawable entries remain.", scene.BattleCommandRejectionReason);

        Ff7BattleSession EnterReadyBattle(CombinedSessionSave save, ushort formation = 300)
        {
            scene.Continue(save);
            scene.PrepareMappedCombatForSwitch();
            Ff7Session session = scene.Session!;
            if (multipleGuests)
            {
                session.Host.Execute(new(1L << 59, 0, 7, 0, new FieldPartyCommand(FieldPartyOperation.Replace, 0, 1, 255)));
            }
            session.Host.StartEncounter(new(session.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(formation)), 0);
            Ff7BattleSession readyBattle = CrossoverGuestLifecycleMotionTests.EnterBattleScene(scene, Draw);
            for (int tick = 0; tick < 2400 && readyBattle.ReadyPlayer != 0; tick++)
            {
                readyBattle.Advance();
            }
            Assert.Equal(0, readyBattle.ReadyPlayer);
            return readyBattle;
        }

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new(0, 0, 320, 240));
            Assert.Null(scene.Error);
        }

        void ColdContinue(CombinedSessionSave save)
        {
            using MemoryStream standalone = new();
            CombinedSessionCodec.Write(standalone, save);
            standalone.Position = 0;
            scene.Continue(CombinedSessionCodec.Read(standalone));
            Draw();
        }

        void Step(double elapsed, params Keys[] keys)
        {
            scene.Update(new(TimeSpan.Zero, TimeSpan.FromSeconds(elapsed)), new KeyboardState(keys));
            Assert.Null(scene.Error);
        }

        void Click(UiRect bounds)
        {
            MouseState mouse = new((int)(bounds.X + bounds.Width / 2), (int)(bounds.Y + bounds.Height / 2), 0, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
            scene.Update(new(TimeSpan.Zero, TimeSpan.Zero), default, mouse: mouse);
            Assert.Null(scene.Error);
        }

        CrossoverGuestScanWindow? ReadScan(CombinedSessionSave save)
        {
            return multipleGuests ? JsonSerializer.Deserialize<CrossoverMixedBattlePartySnapshot>(save.MixedBattlePayload!)!.GuestScan : JsonSerializer.Deserialize<CrossoverMixedBattleSnapshot>(save.MixedBattlePayload!)!.GuestScan;
        }

        CrossoverGuestEncounterSnapshot ReadActions(CombinedSessionSave save)
        {
            return multipleGuests ? JsonSerializer.Deserialize<CrossoverMixedBattlePartySnapshot>(save.MixedBattlePayload!)!.SharedActions : JsonSerializer.Deserialize<CrossoverMixedBattleSnapshot>(save.MixedBattlePayload!)!.Actions!.EncounterState();
        }
    }
}
