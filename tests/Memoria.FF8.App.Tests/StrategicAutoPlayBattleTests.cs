using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicAutoPlayBattleTests
{
    [Fact]
    public void EachCharacterCanUseTheSameHealingItemOnce()
    {
        const int potion = 1;
        string directory = TestResources.GameDirectory;
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        using GameWorld world = new(session, directory);
        DiagnosticCharacterPreparation first = new(0, 0, [], [0]) { HitPoints = 50, Commands = [new(0, 23)] };
        DiagnosticCharacterPreparation second = new(1, 1, [], [1]) { HitPoints = 50, Commands = [new(0, 23)] };
        BattleSession battle = world.StartDiagnosticBattle(new(89, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            AtbMode = BattleAtbMode.Normal,
            Fixture = new([new(0, true), new(1, true)], [first, second], true) { CombatParty = [0, 1, 255], Items = [new(potion, 3)] }
        });
        string firstCaster = UsePotion();
        Assert.Equal(firstCaster == "party-0" ? "party-1" : "party-0", UsePotion());
        BattleSession restored = battle.ForkForContinuation();

        Assert.False(restored.CanUseStrategicResource("party-0", BattleAbility.Item, potion));
        Assert.False(restored.CanUseStrategicResource("party-1", BattleAbility.Item, potion));
        Assert.Contains(new BattleStock(potion, 1), restored.Items);

        string UsePotion()
        {
            for (int tick = 0; tick < 900; tick++)
            {
                BattleInput input = battle.PlanStrategicAutoPlayInput(null);
                if (input is { Kind: BattleInputKind.Action, Ability: BattleAbility.Item, ActionId: potion, ActorId: { } caster })
                {
                    world.ApplyBattleInput(input);
                    Assert.False(battle.CanUseStrategicResource(caster, BattleAbility.Item, potion));
                    for (int drain = 0; drain < 900 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0 || battle.ObserveDiagnosticDrainBlockers().Count != 0); drain++)
                    {
                        battle.Tick();
                    }
                    Assert.Empty(battle.ObserveDiagnosticDrainBlockers());
                    Assert.Contains(new BattleStrategicActionUse(caster, BattleAbility.Item, potion), battle.Capture().StrategicActionUses!);
                    return caster;
                }
                Assert.True(input.Kind is BattleInputKind.Tick or BattleInputKind.AdvanceTurn, $"Expected an available heal, got {input}.");
                world.ApplyBattleInput(input);
            }
            string actors = string.Join(", ", battle.Combatants.Select(actor => $"{actor.Id} HP {actor.CurrentHp}, ATB {actor.Atb}, busy {actor.IsBusy}, ready {actor.IsReady}"));
            throw new InvalidOperationException($"No strategic healing command became ready at frame {battle.Frame}, entry {battle.NativeEntryReady}, paused {battle.Presentation?.UiState.Paused}. {actors}");
        }
    }

    [Fact]
    public void FieldPreparationUsesNativeStockOnlyWithFieldControl()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicAutoPlayBattleTests.1");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(manifest));
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, document.RootElement.GetProperty("Snapshot").GetString()!);
        GameState state = GameSession.Load(snapshot);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-field-recovery");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        int originalHp = state.CharacterVitals!.Records[0].HitPoints.Minimum;
        int originalStock = state.Economy!.Items.Single(stock => stock.ItemId == 1).Count;

        JsonObject unavailableEvent = JsonNode.Parse(state.EventState!.Value.GetRawText())!.AsObject();
        unavailableEvent["UserControlEnabled"] = false;
        GameSession unavailable = new(state with { EventState = JsonSerializer.SerializeToElement(unavailableEvent) });
        using (GameWorld world = new(unavailable, directory, resources: resources.Resources))
        {
            world.EnsureField();
            Assert.False(world.Events.CanOpenFieldMenu);
            Assert.False(world.TryApplyStrategicFieldRecovery());
            Assert.False(world.TryTransferStrategicRecoveryMagic());
            Assert.Equal(originalStock, unavailable.State.Economy!.Items.Single(stock => stock.ItemId == 1).Count);
        }

        GameSession available = new(state);
        using (GameWorld world = new(available, directory, resources: resources.Resources))
        {
            world.EnsureField();
            Assert.True(world.Events.CanOpenFieldMenu);
            Assert.True(world.TryApplyStrategicFieldRecovery());
            Assert.True(available.State.CharacterVitals!.Records[0].HitPoints.Minimum > originalHp);
            Assert.Equal(originalStock - 1, available.State.Economy!.Items.Single(stock => stock.ItemId == 1).Count);
            Assert.True(world.TryTransferStrategicRecoveryMagic());
            Assert.True(world.TryTransferStrategicRecoveryMagic());
            Assert.False(world.TryTransferStrategicRecoveryMagic());
            NativeCharacterVitals after = available.State.CharacterVitals!;
            Assert.Equal(1, after.GetMagicCount(2, 24));
            Assert.Equal(1, after.GetMagicCount(2, 21));
            foreach (int spell in new[] { 24, 21 })
            {
                int donor = Assert.Single(Enumerable.Range(0, after.Records.Length), row => row != 2 && after.GetMagicCount(row, spell) != state.CharacterVitals.GetMagicCount(row, spell));
                Assert.DoesNotContain((byte)donor, state.CharacterVitals.GetBattlePartyRows(3));
                Assert.Equal(state.CharacterVitals.GetMagicCount(donor, spell) - 1, after.GetMagicCount(donor, spell));
                Assert.True(after.GetMagicCount(donor, spell) > 0);
                Assert.Equal(state.CharacterVitals.Records[donor].Junction.MagicJunctions, after.Records[donor].Junction.MagicJunctions);
            }
            Assert.Equal(state.AppliedBattleResultIds, available.State.AppliedBattleResultIds);
        }
    }

    [Fact]
    public void DisablingStatusDoesNotLetOptionalStockOutlastTheParty()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicAutoPlayBattleTests.1");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(manifest));
        JsonElement configuration = document.RootElement;
        // The fixture supplies the native starting state and strategic settings without importing exploration history.
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, configuration.GetProperty("Snapshot").GetString()!);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-survival");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(GameSession.Load(snapshot));
        GameWorld? world = null;
        GameWorld OpenWorld() => world ??= new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        void Restore(GameState state)
        {
            world?.Dispose();
            world = null;
            session.Restore(state);
        }

        try
        {
            AutoPlayController controller = new(session, OpenWorld, Restore, output, deadlineTime: new AutoPlayFullBattleTests.PausedInspectionClock())
            {
                StrategicCombat = configuration.GetProperty("StrategicCombat").GetBoolean(),
                ForwardOnlyDialogue = configuration.GetProperty("ForwardOnlyDialogue").GetBoolean(),
                RequestedStrategicBattleAtbMode = Enum.Parse<BattleAtbMode>(configuration.GetProperty("StrategicBattleAtbMode").GetString()!),
                RequestedStrategicBattleSpeedMultiplier = configuration.GetProperty("StrategicBattleSpeedMultiplier").GetInt32(),
                CaptureBudgetMiB = 64
            };
            controller.StartFromCurrentState();
            controller.State.StrategicScanSeeded = configuration.GetProperty("StrategicScanSeeded").GetBoolean();
            controller.State.StrategicCombatActions = configuration.GetProperty("StrategicCombatActions").EnumerateArray().Select(value => value.GetInt32()).ToHashSet();
            var previousResults = session.State.AppliedBattleResultIds;
            Assert.Equal(0, session.State.CharacterVitals!.GuardianForces[6].Flags & 1);
            GameWorld field = OpenWorld();
            field.EnsureField();
            Assert.True(field.PrepareStrategicAutoPlayParty(seedScan: false, controller.State.StrategicCombatActions));
            for (int preparation = 0; field.TryApplyStrategicFieldRecovery() || field.TryTransferStrategicRecoveryMagic(); preparation++)
            {
                Assert.InRange(preparation, 0, 15);
            }
            // Keep this combat regression on the original field passage even when fresh exploration elects the neighboring route.
            AutoPlayTarget[] approaches = AutoPlayController.OrderAutoPlayWalkingVariants(field.DiscoverAutoPlayTargets().Where(target => target is { Kind: AutoPlayTargetKind.Gateway, DestinationField: 767 }), null);
            foreach (AutoPlayTarget approach in approaches)
            {
                AutoPlayWalkResult walk = field.WalkAutoPlayApproach(approach, () => { });
                if (walk.Arrived && !walk.Interrupted)
                {
                    field.WalkAutoPlayContact(approach, () => { });
                }
                if (session.State.FieldId == 767)
                {
                    break;
                }
            }
            Assert.Equal(767, session.State.FieldId);
            for (int step = 0; step < 64 && world?.Battle is null; step++)
            {
                controller.Advance(1);
                Assert.Null(controller.Error);
            }
            BattleSession battle = Assert.IsType<BattleSession>(world?.Battle);
            Assert.Equal(147, battle.EncounterId);
            for (int step = 0; step < 22_000 && ReferenceEquals(world?.Battle, battle); step++)
            {
                controller.Advance(1);
                Assert.True(controller.Error is null, controller.Error);
            }
            string finalActors = string.Join(", ", battle.Combatants.Select(actor => $"{actor.Id} HP {actor.CurrentHp}, status {actor.NativeStatus0:X}/{actor.NativeStatus1:X}"));
            HashSet<string> players = battle.Combatants.Where(actor => actor.IsPlayer).Select(actor => actor.Id).ToHashSet(StringComparer.Ordinal);
            string contactSummary = string.Join(", ", battle.Events.Where(entry => entry.Kind == "EffectContact" && entry.ActorId is { } actor && players.Contains(actor) &&
                entry.TargetId is { } target && !players.Contains(target) && entry.Amount > 0).GroupBy(entry => entry.Ability)
                .Select(group => $"{group.Key} {group.Count()} contacts/{group.Sum(entry => entry.Amount)} HP"));
            string actionSummary = string.Join(", ", battle.Events.Where(entry => entry.Kind == "Queued" && entry.ActorId is { } actor && players.Contains(actor))
                .GroupBy(entry => entry.Message).Select(group => $"{group.Key} ×{group.Count()}"));
            Assert.True(battle.Outcome == BattleOutcome.Victory, $"Expected a native victory at frame {battle.Frame}, got {battle.Outcome}. {finalActors}. {battle.ReadStrategicAutoPlayProgress()}. Contacts: {contactSummary}. Queue: {actionSummary}.");
            Assert.Equal(previousResults.Length + 1, session.State.AppliedBattleResultIds.Length);
            Assert.All(previousResults, id => Assert.Contains(id, session.State.AppliedBattleResultIds));
            Assert.Equal(1, session.State.CharacterVitals!.GuardianForces[6].Flags & 1);
            Assert.True(session.State.ScannedModels!.Contains(93));
            Assert.Contains(battle.Events, entry => entry.Kind == "Draw" && entry.Amount > 0);
        }
        finally
        {
            world?.Dispose();
        }
    }

    [Fact]
    public void AStockedSoloFighterCanFinishTheNativeEncounter()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicAutoPlayBattleTests.2");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(manifest));
        JsonElement configuration = document.RootElement;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, configuration.GetProperty("Snapshot").GetString()!);
        int presentationSpeed = configuration.GetProperty("StrategicBattleSpeedMultiplier").GetInt32();
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-solo");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(session.State.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameWorld? world = null;
        GameWorld OpenWorld() => world ??= new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        void Restore(GameState state)
        {
            world?.Dispose();
            world = null;
            session.Restore(state);
        }

        try
        {
            AutoPlayController controller = new(session, OpenWorld, Restore, output, deadlineTime: new AutoPlayFullBattleTests.PausedInspectionClock())
            {
                StrategicCombat = true,
                ForwardOnlyDialogue = true,
                RequestedStrategicBattleAtbMode = Enum.Parse<BattleAtbMode>(configuration.GetProperty("StrategicBattleAtbMode").GetString()!),
                RequestedStrategicBattleSpeedMultiplier = presentationSpeed,
                CaptureBudgetMiB = 192
            };
            controller.StartFromCurrentState();
            controller.State.StrategicScanSeeded = configuration.GetProperty("StrategicScanSeeded").GetBoolean();
            controller.State.StrategicCombatActions = configuration.GetProperty("StrategicCombatActions").EnumerateArray().Select(value => value.GetInt32()).ToHashSet();
            controller.State.DialogueSelections = configuration.GetProperty("DialogueSelections").Deserialize<Dictionary<string, int>>()!;
            var previousResults = session.State.AppliedBattleResultIds;
            Assert.Single(session.State.CharacterVitals!.GetBattlePartyRows(3));
            for (int step = 0; step < 1024 && world?.Battle is null; step++)
            {
                controller.Advance(1);
                Assert.True(controller.Error is null, controller.Error);
            }
            BattleSession battle = Assert.IsType<BattleSession>(world?.Battle);
            Assert.Equal(195, battle.EncounterId);
            for (int step = 0; step < 12_000 && ReferenceEquals(world?.Battle, battle); step++)
            {
                controller.Advance(1, active =>
                {
                    active.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * presentationSpeed);
                    world!.SynchronizeBattlePresentation();
                });
                Assert.True(controller.Error is null, controller.Error);
            }

            string finalActors = string.Join(", ", battle.Combatants.Select(actor => $"{actor.Id} HP {actor.CurrentHp}, status {actor.NativeStatus0:X}/{actor.NativeStatus1:X}"));
            string actions = string.Join("\n", battle.Events.Where(entry => entry.Kind is "Queued" or "EffectContact" or "Damage" or "Healing" or "Draw").Select(entry => $"{entry.Frame} {entry.Kind} {entry.ActorId}>{entry.TargetId} {entry.Ability} {entry.Amount} {entry.Message}"));
            Assert.True(battle.Outcome == BattleOutcome.Victory, $"Expected native victory at frame {battle.Frame}, got {battle.Outcome}. {finalActors}. {battle.ReadStrategicAutoPlayProgress()}.\n{actions}");
            Assert.Equal(previousResults.Length + 1, session.State.AppliedBattleResultIds.Length);
            Assert.All(previousResults, id => Assert.Contains(id, session.State.AppliedBattleResultIds));
            Assert.True(session.State.ScannedModels!.Contains(85));
            BattleOriginalStockDrawOperation[] stocked = battle.Capture().OriginalStockDrawOperations!.Where(operation => operation.Result is { Failed: false, Added: > 0 }).ToArray();
            // The original case needed only one stock of Fira. Additional turns gathering it exposed the sole fighter to physical attacks.
            Assert.Single(stocked, operation => operation.Result.Selection == 2);
            Assert.All(stocked.GroupBy(operation => (operation.SourceId, operation.Result.Selection)), row => Assert.Single(row));
            Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native victory at battle frame {battle.Frame}, HP {battle.Combatants.Single(actor => actor.IsPlayer).CurrentHp}, stocked rows {stocked.Length}.");
        }
        finally
        {
            world?.Dispose();
        }
    }

    [Fact]
    public void AStockedWoundedSoloFighterHealsBeforeTheNativeEncounter()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicAutoPlayBattleTests.3");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-field-magic-recovery");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        int row = Assert.Single(original.CharacterVitals.GetBattlePartyRows(3));
        int startingHp = original.CharacterVitals.Records[row].HitPoints.Minimum;
        int startingCure = original.CharacterVitals.GetMagicCount(row, 21);
        Assert.Equal(157, startingHp);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);

        NativeInputConfiguration availableCommands = original.InputConfiguration!;
        NativeInputConfiguration sealedMagic = availableCommands with { Options = availableCommands.Options | ((uint)NativeCommandSeal.Magic << 24) };
        GameSession blocked = new(original);
        using (GameWorld blockedWorld = new(blocked, directory, resources: resources.Resources))
        {
            blockedWorld.EnsureField();
            blocked.SetInputConfiguration(sealedMagic);
            Assert.True(blockedWorld.Events.CanOpenFieldMenu);
            Assert.False(blockedWorld.TryApplyStrategicFieldRecovery());
            Assert.Equal(startingHp, blocked.State.CharacterVitals!.Records[row].HitPoints.Minimum);
            Assert.Equal(startingCure, blocked.State.CharacterVitals.GetMagicCount(row, 21));
        }

        GameSession session = new(original);
        GameWorld? world = null;
        GameWorld OpenWorld() => world ??= new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods) { AutoPlayFastMovement = true };
        void Restore(GameState state)
        {
            world?.Dispose();
            world = null;
            session.Restore(state);
        }

        try
        {
            using AutoPlayController controller = new(session, OpenWorld, Restore, output, deadlineTime: new AutoPlayFullBattleTests.PausedInspectionClock())
            {
                StrategicCombat = true,
                ForwardOnlyDialogue = true,
                RequestedStrategicBattleAtbMode = saved.StrategicBattleAtbMode,
                RequestedStrategicBattleSpeedMultiplier = saved.StrategicBattleSpeedMultiplier,
                CaptureBudgetMiB = 192
            };
            controller.StartFromCurrentState();
            controller.State.StrategicScanSeeded = saved.StrategicScanSeeded;
            controller.State.StrategicCombatActions = saved.StrategicCombatActions;
            controller.State.DialogueSelections = saved.DialogueSelections;
            controller.Advance(1);
            Assert.Null(controller.Error);
            Assert.True(world!.Events.CanOpenFieldMenu);
            NativeCharacterVitals healed = session.State.CharacterVitals!;
            Assert.True(healed.Records[row].HitPoints.Minimum > startingHp);
            Assert.Equal(startingCure - 1, healed.GetMagicCount(row, 21));
            Assert.Equal(original.Economy!.Items, session.State.Economy!.Items);
            Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
            Assert.Null(world.Battle);
            for (int step = 0; step < 384 && world?.Battle is null; step++)
            {
                controller.Advance(1);
                Assert.True(controller.Error is null, controller.Error);
            }
            BattleSession battle = Assert.IsType<BattleSession>(world?.Battle);
            Assert.Equal(122, battle.EncounterId);
            int entryHp = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.IsActive).CurrentHp;
            Assert.True(entryHp > startingHp);
            for (int step = 0; step < 6_000 && ReferenceEquals(world?.Battle, battle); step++)
            {
                controller.Advance(1, active =>
                {
                    active.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value);
                    world!.SynchronizeBattlePresentation();
                });
                Assert.True(controller.Error is null, controller.Error);
            }

            BattleCombatant fighter = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.IsActive);
            Assert.True(battle.Outcome == BattleOutcome.Victory, $"Native battle outcome {battle.Outcome}, frame {battle.Frame}, HP {fighter.CurrentHp}, status {fighter.NativeStatus0:X}/{fighter.NativeStatus1:X}, entry HP {entryHp}.");
            Assert.Equal(original.AppliedBattleResultIds.Length + 1, session.State.AppliedBattleResultIds.Length);
            Assert.All(original.AppliedBattleResultIds, id => Assert.Contains(id, session.State.AppliedBattleResultIds));
            Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native victory from {entryHp} entry HP to {fighter.CurrentHp} HP at battle frame {battle.Frame}.");
        }
        finally
        {
            world?.Dispose();
        }
    }

    [Fact]
    public void AThreatenedSoloFighterWithdrawsFromAnOptionalNativeEncounter()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicAutoPlayBattleTests.4");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-solo-winhill-diagnostic");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameWorld? world = null;
        GameWorld OpenWorld() => world ??= new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods) { AutoPlayFastMovement = true };
        void Restore(GameState state)
        {
            world?.Dispose();
            world = null;
            session.Restore(state);
        }
        try
        {
            var originalResults = session.State.AppliedBattleResultIds;
            using AutoPlayController controller = new(session, OpenWorld, Restore, output, deadlineTime: new AutoPlayFullBattleTests.PausedInspectionClock())
            {
                StrategicCombat = true,
                ForwardOnlyDialogue = true,
                RequestedStrategicBattleAtbMode = saved.StrategicBattleAtbMode,
                RequestedStrategicBattleSpeedMultiplier = saved.StrategicBattleSpeedMultiplier,
                CaptureBudgetMiB = 192
            };
            controller.StartFromCurrentState();
            controller.State.StrategicScanSeeded = saved.StrategicScanSeeded;
            controller.State.StrategicCombatActions = saved.StrategicCombatActions;
            controller.State.DialogueSelections = saved.DialogueSelections;
            for (int step = 0; step < 512 && world?.Battle is null; step++)
            {
                controller.Advance(1);
                Assert.True(controller.Error is null, controller.Error);
            }
            BattleSession battle = Assert.IsType<BattleSession>(world?.Battle);
            Assert.Equal(1015, battle.EncounterId);
            Assert.False(battle.EscapeDisabled);
            Assert.Null(session.State.PendingBattleEncounter!.ScriptedOwner);
            Assert.Equal(session.State.RandomEncounters!.Pending, world!.Events.Scene.NativeRandomFieldBattle!.Request);
            BattleCombatant fighter = Assert.Single(battle.Combatants, actor => actor.IsPlayer && actor.IsActive);
            (long Frame, short Timer, int HitPoints)? withdrawal = null;
            for (int step = 0; step < 2_800 && ReferenceEquals(world?.Battle, battle); step++)
            {
                controller.Advance(1, active =>
                {
                    active.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value);
                    world!.SynchronizeBattlePresentation();
                });
                Assert.True(controller.Error is null, controller.Error);
                if (withdrawal is null && battle.Escape.Held)
                {
                    Assert.NotEqual(0u, fighter.NativeStatus1 & 0x1000u);
                    withdrawal = (battle.Frame, fighter.NativeStatusTimers[12], fighter.CurrentHp);
                }
            }
            Assert.True(withdrawal is not null, "Expected a native withdrawal from an applied countdown.");
            Assert.True(withdrawal.Value.Timer > 0);
            Assert.Equal(BattleOutcome.Escaped, battle.Outcome);
            Assert.Equal(669, session.State.FieldId);
            Assert.True(fighter.CurrentHp > 0);
            Assert.DoesNotContain(battle.Events, entry => entry.Kind == "Draw");
            Assert.All(originalResults, id => Assert.Contains(id, session.State.AppliedBattleResultIds));
            Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native withdrawal from countdown {withdrawal.Value.Timer} at frame {withdrawal.Value.Frame}, HP {withdrawal.Value.HitPoints}, escaped at {battle.Frame} with HP {fighter.CurrentHp}.");
        }
        finally
        {
            world?.Dispose();
        }
    }

    [Fact]
    public void APartyWithoutItsStartingGuardianForcesStopsBeforeCombat()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Select Remastered resources for the installed strategic encounter check.");
        using GameAssets assets = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, assets.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: assets);
        ExpandedBattleInstalledEntry.Prepare(world, session, _ => { }, formation: 89, allies: 3, additionalEnemies: 0);
        AutoPlayController controller = new(session, () => world, _ => throw new InvalidOperationException("The encounter should remain pending."), TestResources.ArtifactFile("strategic-gf-admission"))
        {
            StrategicCombat = true
        };
        controller.StartFromCurrentState();
        controller.Advance(1);

        Assert.Contains("requires an acquired Guardian Force", controller.Error);
        Assert.NotNull(session.State.RandomEncounters?.Pending);
        Assert.Null(world.Battle);
    }

    [Fact]
    public void ScansOneOfTwoIdenticalOpponentsAndKeepsTypeKnowledgeAcrossStandaloneResume()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Select Remastered resources for the installed strategic encounter check.");
        using GameAssets assets = new(directory);
        // The cavern countdown makes strategic play flee optional battles. Use the untimed starting field for both formations.
        GameSession session = GameSession.CreateColdProcess(assets.ReadColdProcessNativeBattleMemory());
        session.StartNewGame();
        int appliedBattles = session.State.AppliedBattleResultIds.Length;
        using GameWorld world = new(session, directory, sharedAssets: assets);
        ExpandedBattleInstalledEntry.Prepare(world, session, game =>
        {
            NativeCharacterVitals vitals = game.State.CharacterVitals!.AcquireGuardianForce(0).AcquireGuardianForce(1);
            game.SetCharacterVitals(vitals, updateFieldCheckpoints: true);
        }, formation: 89, allies: 3, additionalEnemies: 0);
        Assert.True(world.PrepareStrategicAutoPlayParty(seedScan: true));
        string output = TestResources.ArtifactFile("strategic-combat");
        AutoPlayController controller = new(session, () => world, _ => throw new InvalidOperationException("This battle requires no exploration rollback."), output, deadlineTime: new AutoPlayFullBattleTests.PausedInspectionClock())
        {
            StrategicCombat = true
        };
        controller.StartFromCurrentState();
        controller.Advance(1);
        Assert.True(controller.Error is null, controller.Error);
        Assert.True(controller.State.StrategicScanSeeded);
        Assert.True(session.State.FullBattlePlaythrough);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant[] opponents = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive).ToArray();
        Assert.Equal(2, opponents.Length);
        Assert.Equal(opponents[0].ModelId, opponents[1].ModelId);
        int discoveredModel = opponents[0].ModelId;
        int originalScanStock = TotalScanStock(session.State.CharacterVitals!);
        Assert.False(session.State.ScannedModels!.Contains(discoveredModel));

        BattleCombatant[] drawers = battle.Combatants.Where(actor => actor.IsPlayer && actor.Abilities.Contains(BattleAbility.Draw)).ToArray();
        Assert.NotEmpty(drawers);
        foreach (int spell in opponents.SelectMany(actor => actor.NativeDrawSlots.Select(slot => (int)slot.Id)).Distinct().Where(spell => spell is > 0 and <= 56 && spell != StrategicAutoPlayParty.ScanSpell))
        {
            foreach (BattleCombatant drawer in drawers)
            {
                int count = drawer.MagicStocks.FirstOrDefault(stock => stock.Id == spell)?.Count ?? 0;
                drawer.AddMagic(spell, 99 - count);
            }
        }

        bool fighting = false;
        bool checkedScanStock = false;
        int repeatedQuezacotlPhase = 0;
        ushort? previousQuezacotlPhase = null;
        for (int step = 0; step < 400 && ReferenceEquals(world.Battle, battle); step++)
        {
            controller.Advance(1);
            Assert.True(controller.Error is null, $"Battle frame {battle.Frame}, Quezacotl phase {battle.StrategicAutoPlayQuezacotlPhase}. {controller.Error}");
            Assert.Null(battle.DebugOutcome);
            if (!checkedScanStock && battle.ScanKnowledge.Observations.Any(observation => observation.Observer == BattleObserverSide.Party))
            {
                Assert.Equal(originalScanStock - 1, TotalScanStock(battle.MagicVitals!));
                checkedScanStock = true;
            }
            ushort? quezacotlPhase = battle.StrategicAutoPlayQuezacotlPhase;
            repeatedQuezacotlPhase = quezacotlPhase is not null && quezacotlPhase == previousQuezacotlPhase ? repeatedQuezacotlPhase + 1 : 0;
            previousQuezacotlPhase = quezacotlPhase;
            Assert.True(repeatedQuezacotlPhase < 4, $"Quezacotl phase {quezacotlPhase} is unchanged across four controller advances at frame {battle.Frame}. {DescribeQuezacotlIo(battle)}");
            if (fighting)
            {
                continue;
            }
            fighting = battle.QueuedActions.Concat(battle.GuardianForceCasts.Select(cast => cast.Command)).Any(action => battle.Combatants.Any(actor => actor.Id == action.ActorId && actor.IsPlayer) &&
                (action.Ability != BattleAbility.Draw || action.DrawCast) && (action.Ability != BattleAbility.Magic || action.ActionId != StrategicAutoPlayParty.ScanSpell) &&
                opponents.Any(opponent => opponent.Id == (action.DrawCastTargetId ?? action.TargetId)));
            if (fighting)
            {
                BattleStrategicAutoPlayProgress progress = battle.ReadStrategicAutoPlayProgress();
                Assert.Equal(0, progress.EligibleUnscanned);
                Assert.Equal(0, progress.EligibleUnstocked);
                BattleScanObservation observation = Assert.Single(battle.ScanKnowledge.Observations, observation => observation.Observer == BattleObserverSide.Party);
                Assert.Contains(opponents, opponent => opponent.Id == observation.TargetId);
                Assert.Equal(1, progress.EncounteredScanTypes);
                Assert.Equal(0, progress.AlreadyKnownScanTypes);
                Assert.Equal(1, progress.NewlyScannedTypes);
                Assert.Equal(0, progress.UncoveredScanTypes);
                Assert.Contains(battle.Events, entry => entry.Kind == "Draw" && entry.Amount > 0);
            }
        }
        Assert.True(fighting, $"No offensive command observed by frame {battle.Frame}. Outcome {battle.Outcome}, starting Scan stock {originalScanStock}, scanned {checkedScanStock}.");
        Assert.True(checkedScanStock);
        Assert.True(battle.Outcome == BattleOutcome.Victory, $"Expected Victory at frame {battle.Frame}. Outcome {battle.Outcome}, Quezacotl phase {battle.StrategicAutoPlayQuezacotlPhase}, active action {battle.ActiveAction?.Ability}/{battle.ActiveAction?.ActionId}, ready {string.Join(", ", battle.ReadyPlayerCommandOrder.Select(actor => actor.Id))}, actors {string.Join(", ", battle.Combatants.Select(actor => $"{actor.Id} HP {actor.CurrentHp} ATB {actor.Atb} busy {actor.IsBusy}"))}, last event {battle.Events.LastOrDefault()?.Kind}.");
        Assert.Null(world.Battle);
        Assert.Equal(appliedBattles + 1, session.State.AppliedBattleResultIds.Length);
        Assert.NotEmpty(controller.State.StrategicCombatActions!);
        Assert.True(session.State.ScannedModels!.Contains(discoveredModel));
        int settledScanStock = TotalScanStock(session.State.CharacterVitals!);

        string manifest = Assert.Single(Directory.EnumerateFiles(output, "battle-return-*.run.json", SearchOption.AllDirectories));
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllText(manifest), AutoPlayController.JsonOptions)!;
        GameSession resumedSession = new(GameSession.Load(Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!)));
        using GameWorld resumedWorld = new(resumedSession, directory, sharedAssets: assets);
        AutoPlayController resumed = new(resumedSession, () => resumedWorld, resumedSession.Restore, TestResources.ArtifactFile("strategic-combat-resumed"), deadlineTime: new AutoPlayFullBattleTests.PausedInspectionClock());
        resumed.ResumeFrom(manifest);
        Assert.True(resumed.State.StrategicScanSeeded);
        Assert.True(resumedSession.State.ScannedModels!.Contains(discoveredModel));
        Assert.Equal(settledScanStock, TotalScanStock(resumedSession.State.CharacterVitals!));

        ExpandedBattleInstalledEntry.Prepare(resumedWorld, resumedSession, _ => { }, formation: 90, allies: 3, additionalEnemies: 0);
        resumed.Advance(1);
        Assert.True(resumed.Error is null, resumed.Error);
        BattleSession later = Assert.IsType<BattleSession>(resumedWorld.Battle);
        BattleCombatant[] laterEnemies = later.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive).ToArray();
        Assert.Equal(2, laterEnemies.Count(enemy => enemy.ModelId == discoveredModel));
        BattleCombatant newType = Assert.Single(laterEnemies, enemy => enemy.ModelId != discoveredModel);
        for (int step = 0; step < 100 && !later.ScanKnowledge.Observations.Any(observation => observation.Observer == BattleObserverSide.Party); step++)
        {
            resumed.Advance(1);
            Assert.True(resumed.Error is null, resumed.Error);
        }
        BattleScanObservation newObservation = Assert.Single(later.ScanKnowledge.Observations, observation => observation.Observer == BattleObserverSide.Party);
        Assert.Equal(newType.Id, newObservation.TargetId);
        Assert.Equal(settledScanStock - 1, TotalScanStock(later.MagicVitals!));
        BattleStrategicAutoPlayProgress laterProgress = later.ReadStrategicAutoPlayProgress();
        Assert.Equal(2, laterProgress.EncounteredScanTypes);
        Assert.Equal(1, laterProgress.AlreadyKnownScanTypes);
        Assert.Equal(1, laterProgress.NewlyScannedTypes);
        Assert.Equal(0, laterProgress.UncoveredScanTypes);
    }

    private static int TotalScanStock(NativeCharacterVitals vitals)
    {
        return Enumerable.Range(0, vitals.Records.Length).Sum(row => vitals.GetMagicCount(row, StrategicAutoPlayParty.ScanSpell));
    }

    private static string DescribeQuezacotlIo(BattleSession battle)
    {
        BattlePresentationProcess? presentation = battle.Presentation;
        NativeBattleEffectMemory? memory = presentation?.NativeEffectMemory;
        if (memory?.Arena is not { } arena || memory.EffectIo?.BaseOffset is not int offset)
        {
            return "The effect I/O controller is absent.";
        }
        NativeBattleFileIoState? scheduler = presentation!.NativeFileIo;
        return $"Effect I/O {offset:X}: {Convert.ToHexString(arena.Read(offset, 32))}, scheduler count {scheduler?.ActiveCount}, slot {scheduler?.CurrentSlot}, callback frames {battle.Frame}.";
    }
}
