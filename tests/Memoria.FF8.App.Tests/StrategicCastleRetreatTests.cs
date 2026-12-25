using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicCastleRetreatTests
{
    [Fact]
    public void OriginalUpperCastleLandingContinuesItsApproachAfterAnEntryWait()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicCastleRetreatTests.13");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(569, original.FieldId);
        Assert.Equal(52, original.FieldArrival?.Triangle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-castle-native-gallery-gate");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods)
        {
            AutoPlayFastMovement = true
        };
        world.EnsureField();
        Assert.Equal(52, world.ReadAutoPlayGatewayLanding());
        AutoPlayTarget[] approaches = world.DiscoverAutoPlayTargets().Where(target => target.CoverageId == "569:gateway:0").ToArray();
        Assert.NotEmpty(approaches);
        List<string> attempts = [$"initial={world.NextTrigger}, input={world.Events.CanAcceptMovementInput}, native gateways blocked={world.Events.Scene.MapJumpDisabled}"];
        var landing = world.Events.Scene.NativePlayerPosition;
        int variant = 0;
        bool interruptedByWait = false;
        for (int attempt = 0; attempt < 120 && variant < approaches.Length; attempt++)
        {
            if (world.NextTrigger.Kind == PlayerTriggerKind.Waiting || !world.Events.CanAcceptMovementInput)
            {
                world.AdvanceAutoPlayInputFrame();
                continue;
            }
            AutoPlayTarget target = approaches[variant];
            AutoPlayWalkResult walk = world.WalkAutoPlayApproach(target, () => { }, requiredGateway: 0);
            attempts.Add($"{target.Id} approach={walk}, native position={world.Events.Scene.NativePlayerPosition}, trigger={world.NextTrigger}, input={world.Events.CanAcceptMovementInput}, current dialogue={world.CurrentDialogue}");
            if (walk is { Arrived: true, Interrupted: false })
            {
                walk = world.WalkAutoPlayContact(target, () => { });
                attempts.Add($"{target.Id} contact={walk}, native position={world.Events.Scene.NativePlayerPosition}");
            }
            if (walk.GatewayIndex == 0 || world.NextTrigger.Kind == PlayerTriggerKind.Battle)
            {
                Assert.True(interruptedByWait);
                Assert.NotEqual(landing, world.Events.Scene.NativePlayerPosition);
                return;
            }
            if (walk is { Interrupted: true, GatewayIndex: null } && world.Events.FieldId == 569 && world.NextTrigger.Kind == PlayerTriggerKind.Waiting)
            {
                interruptedByWait = true;
                continue;
            }
            if (walk.Interrupted)
            {
                break;
            }
            variant++;
        }
        Assert.Fail(string.Join(Environment.NewLine, attempts));
    }

    [Theory]
    [InlineData(1261, 2, 0)]
    [InlineData(1467, 0, 1)]
    [InlineData(1682, 1, 2)]
    public void CastleGalleryAnswersFollowTheActualInspectedTitleOrder(int operation, int first, int reordered)
    {
        DialogueState prompt = new(0, 7, "", 0, 0, FirstChoice: 0, LastChoice: 2, ObjectId: 4, ScriptId: 17, Operation: operation);
        Assert.Equal(first, AutoPlayController.CastleGalleryTitleChoice(prompt, [4, 6, 8]));
        Assert.Equal(reordered, AutoPlayController.CastleGalleryTitleChoice(prompt, [8, 4, 6]));
        Assert.Null(AutoPlayController.CastleGalleryTitleChoice(prompt with { ScriptId = 18 }, [4, 6, 8]));
        Assert.Null(AutoPlayController.CastleGalleryTitleChoice(prompt, [4, 6, 8, 9]));
    }

    [Theory]
    [InlineData(557, 4)]
    [InlineData(587, 5)]
    [InlineData(617, 6)]
    [InlineData(647, 7)]
    public void CastleGalleryDeclinesNativePartialSealReadiness(int operation, int message)
    {
        DialogueState prompt = new(4, message, "", 0, 0, FirstChoice: 2, LastChoice: 3, ObjectId: 9, ScriptId: 70, Operation: operation);
        Assert.Equal(3, AutoPlayController.CastleReadinessDecline(prompt));
        Assert.Null(AutoPlayController.CastleReadinessDecline(prompt with { ScriptId = 71 }));
        Assert.Null(AutoPlayController.CastleReadinessDecline(prompt with { Channel = 0 }));
        Assert.Null(AutoPlayController.CastleReadinessDecline(prompt with { FirstChoice = 0 }));
    }

    [Fact]
    public void CastleSummoningGuardianMovesTheAlternatePartyThroughTheActualSwitches()
    {
        DialogueState gallery = new(0, 4, "", 0, 0, FirstChoice: 1, LastChoice: 3, ObjectId: 8, ScriptId: 67, Operation: 452);
        DialogueState lever = new(0, 3, "", 0, 0, FirstChoice: 1, LastChoice: 3, ObjectId: 7, ScriptId: 83, Operation: 778);
        Assert.Equal(1, AutoPlayController.CastleSummoningGuardianChoice(582, 1, gallery));
        Assert.Equal(1, AutoPlayController.CastleSummoningGuardianChoice(576, 6, lever));
        Assert.Null(AutoPlayController.CastleSummoningGuardianChoice(582, 8, gallery));
        Assert.Null(AutoPlayController.CastleSummoningGuardianChoice(576, 8, lever));
        Assert.Null(AutoPlayController.CastleSummoningGuardianChoice(576, 6, lever with { Operation = 963 }));
        Assert.Null(AutoPlayController.CastleSummoningGuardianChoice(582, 1, gallery with { Channel = 4 }));
    }

    [Fact]
    public void CastleSummoningGuardianUsesRecoveredJunctionsUnderTheItemSeal()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicCastleRetreatTests.17");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(569, original.FieldId);
        Assert.Null(original.PendingBattleEncounter);
        Assert.True(original.InputConfiguration!.CommandSeals.HasFlag(NativeCommandSeal.Item));
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-chandelier-loadout");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy);
        world.EnsureField();
        Assert.True(world.Events.CanOpenFieldMenu);
        Assert.Equal(1, world.Events.EventMemory.Read(370, 1).RequireExact());
        int actions = 0;
        while (actions < 8 && world.TryPrepareStrategicChandelierGuardianLoadout())
        {
            actions++;
        }
        Assert.InRange(actions, 1, 7);
        NativeCharacterVitals prepared = Assert.IsType<NativeCharacterVitals>(session.State.CharacterVitals);
        Assert.NotEqual(0u, prepared.Records[2].Junction.GuardianForces & 1);
        Assert.Equal(44, prepared.Records[2].Junction.MagicJunctions[0]);
        Assert.Equal(28, prepared.Records[2].Junction.MagicJunctions[3]);
        Assert.Equal(26, prepared.Records[2].Junction.MagicJunctions[2]);
        Assert.False(prepared.GuardianForces[3].HasLearnedAbility(55));
        Assert.Contains(Enumerable.Range(0, prepared.JunctionAbilitySlots(1)), slot => (byte)(prepared.Records[1].Junction.Abilities >> (slot * 8)) == 42);
        Assert.Contains(session.State.Economy!.Items, item => item.ItemId == 90 && item.Count == 1);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
    }

    [Fact]
    public void NativeFinalAntechamberExitRecoversThePartyWithoutChangingSeals()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicCastleRetreatTests.2");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(583, original.FieldId);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-castle-antechamber-exit");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods)
        {
            AutoPlayFastMovement = true,
            ReadStrategicAutoPlayPartyEnabled = () => true
        };
        world.EnsureField();
        world.PrepareStrategicAutoPlayParty(seedScan: false, saved.StrategicCombatActions);
        world.PrepareStrategicCastleRetreat();
        int optionalFights = 0;
        for (int attempt = 0; attempt < 300 && session.State.FieldId == 583; attempt++)
        {
            if (session.State.RandomEncounters?.Pending is not null)
            {
                world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
                BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
                for (int step = 0; step < 2400 && battle.Outcome == BattleOutcome.Active; step++)
                {
                    BattleInput input = battle.PlanStrategicAutoPlayInput(saved.StrategicCombatActions, allowGroupEmergencyWithdrawal: true, preferOptionalWithdrawal: true);
                    if (input.Kind != BattleInputKind.Tick)
                    {
                        world.ApplyBattleInput(input);
                    }
                    battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * 6);
                    world.SynchronizeBattlePresentation();
                }
                Assert.Equal((byte)2, battle.NativeResult);
                optionalFights++;
                continue;
            }
            if (world.Events.PartyMenu is { } menu)
            {
                world.Apply(GameWorld.PlanAutoPlayPartyInput(menu));
                continue;
            }
            if (world.CurrentDialogue is { } dialogue)
            {
                if (!world.Events.CanReceiveDialogueInput(dialogue))
                {
                    world.AdvanceAutoPlayInputFrame();
                    continue;
                }
                Assert.Equal(11, dialogue.ObjectId);
                if (dialogue is { ScriptId: 85, Operation: 752, MessageId: 2, FirstChoice: null })
                {
                    if (dialogue.CanConfirm)
                    {
                        Assert.True(world.Apply(new(PlayerActionKind.Confirm)).Accepted);
                    }
                    else
                    {
                        ushort confirm = session.InputConfiguration!.RawForMappedPulse(64);
                        world.Apply(new(PlayerActionKind.FieldButtons, confirm));
                        world.AdvanceAutoPlayInputFrame();
                        world.Apply(new(PlayerActionKind.FieldButtons, 0));
                    }
                    continue;
                }
                Assert.Equal(3, dialogue.MessageId);
                Assert.Equal(761, dialogue.Operation);
                Assert.Equal(2, dialogue.LastChoice);
                Assert.True(world.Apply(new(PlayerActionKind.Choose, 2)).Accepted);
                for (int frame = 0; frame < 90 && session.State.FieldId == 583 && !world.HasPendingBattle && world.Events.PartyMenu is null; frame++)
                {
                    world.AdvanceAutoPlayInputFrame();
                }
                continue;
            }
            AutoPlayTarget[] approaches = world.DiscoverAutoPlayTargets().Where(target => target.CoverageId is "583:line:11" or "583:line-action:11").ToArray();
            foreach (AutoPlayTarget target in approaches)
            {
                AutoPlayWalkResult walk = world.WalkAutoPlayApproach(target, () => { });
                if (walk is { Arrived: true, Interrupted: false })
                {
                    walk = world.WalkAutoPlayContact(target, () => { });
                }
                if (walk.Interrupted || session.State.FieldId != 583 || world.CurrentDialogue is not null)
                {
                    break;
                }
            }
            if (session.State.FieldId == 583 && world.CurrentDialogue is null && world.Events.PartyMenu is null && !world.HasPendingBattle)
            {
                world.AdvanceAutoPlayInputFrame();
            }
        }
        Assert.True(session.State.FieldId == 596, $"Field {session.State.FieldId} frame {world.Events.Frame}, dialogue {world.CurrentDialogue}, optional fights {optionalFights}.");
        Assert.Equal(8, session.EventMemory.Read(334, 1).RequireExact());
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds.Take(original.AppliedBattleResultIds.Length));
        for (int frame = 0; frame < 300 && !world.Events.CanOpenFieldMenu; frame++)
        {
            if (world.CurrentDialogue is { FirstChoice: null } dialogue && world.Events.CanReceiveDialogueInput(dialogue))
            {
                world.Apply(new(PlayerActionKind.Confirm));
            }
            else
            {
                world.AdvanceAutoPlayInputFrame();
            }
        }
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Exterior f{world.Events.Frame}, menu {world.Events.CanOpenFieldMenu}, dialogue {world.CurrentDialogue?.MessageId}, rules {session.InputConfiguration?.CommandSeals}.");
        for (int action = 0; action < 40 && world.TryApplyStrategicFieldRecovery(96, restoreCombatReadiness: true); action++)
        {
        }
        NativeCharacterVitals recovered = Assert.IsType<NativeCharacterVitals>(session.State.CharacterVitals);
        foreach (byte row in recovered.GetBattlePartyRows(3))
        {
            NativeCharacterVital actor = recovered.Records[row];
            Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Exterior row {row}: HP {actor.HitPoints.Minimum}/{recovered.GetMagicMaximumHitPoints(row)}, status {actor.Status:X4}.");
            Assert.True(actor.HitPoints.IsPositive && (actor.Status & 0x5D) == 0);
            Assert.True(actor.HitPoints.Minimum * 100 >= 90 * recovered.GetMagicMaximumHitPoints(row));
        }
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Reached native exterior after {optionalFights} optional encounter(s).");
    }

    [Theory]
    [InlineData(true, 570)]
    [InlineData(false, 596)]
    public void RecoveredPartyUsesTheNativePathForItsCurrentObjective(bool trainingComplete, int destination)
    {
        PlayCastleRoute("App.Tests.StrategicCastleRetreatTests.3", 569, trainingComplete, destination);
    }

    [Fact]
    public void CastleTrainingKeepsBothNativeLearningAssignments()
    {
        PlayCastleRoute("App.Tests.StrategicCastleRetreatTests.4", 596, false, 598);
    }

    [Fact]
    public void CastleTrainingUsesTheReachableWorldPortal()
    {
        PlayCastleRoute("App.Tests.StrategicCastleRetreatTests.5", 598, false, 42);
    }

    [Fact]
    public void CastleTrainingReturnsToAnAuthorizedMenuAndPreparesPetrifyDefense()
    {
        PlayCastleRoute("App.Tests.StrategicCastleRetreatTests.7", 598, null, 596);
    }

    [Fact]
    public void FinaleApproachUsesTheGalleryWithoutReturningToThePrison()
    {
        PlayCastleRoute("App.Tests.StrategicCastleRetreatTests.9", 572, null, 557);
    }

    [Fact]
    public void FinaleApproachLeavesTheChandelierForTheMainHall()
    {
        PlayCastleRoute("App.Tests.StrategicCastleRetreatTests.10", 577, null, 571);
    }

    [Fact]
    public void FinalReserveRecoveryUsesNativeExteriorAndRevivesTheReserve()
    {
        PlayCastleRoute("App.Tests.StrategicCastleRetreatTests.11", 583, null, 596);
    }

    [Fact]
    public void GalleryPreparationKeepsTheLeadPartyGuardianForce()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicCastleRetreatTests.15");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(582, original.FieldId);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-gallery-loadout");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy);
        world.EnsureField();
        Assert.True(world.Events.CanOpenFieldMenu);
        Assert.True(world.PrepareStrategicAutoPlayParty(false, saved.StrategicCombatActions));
        Assert.NotEqual(0u, session.State.CharacterVitals!.Records[0].Junction.GuardianForces & 2);
        Assert.True(world.TryPrepareStrategicFinalMagic(includeReserves: true));
        Assert.Equal(0u, session.State.CharacterVitals!.Records[0].Junction.GuardianForces & 2);
        Assert.NotEqual(0u, session.State.CharacterVitals!.Records[4].Junction.GuardianForces & 2);
        Assert.True(world.PrepareStrategicAutoPlayParty(false, saved.StrategicCombatActions));
        Assert.NotEqual(0u, session.State.CharacterVitals!.Records[0].Junction.GuardianForces & 2);

        int preparations = 0;
        while (preparations < 32 && world.TryPrepareStrategicFinalMagic(includeReserves: false))
        {
            preparations++;
        }
        Assert.True(preparations < 32);
        Assert.NotEqual(0u, session.State.CharacterVitals!.Records[0].Junction.GuardianForces & 2);
        Assert.Equal(0u, session.State.CharacterVitals!.Records[4].Junction.GuardianForces & 2);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
    }

    [Fact]
    public void PreparedCastlePartyDefeatsTheNativeSphinxGuardian()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicCastleRetreatTests.8");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(570, original.FieldId);
        Assert.True(saved.CastleWardLoadoutPrepared);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-castle-sphinx-guardian");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods)
        {
            AutoPlayFastMovement = true
        };
        world.EnsureField();
        const System.Reflection.BindingFlags privateInstance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        using AutoPlayController controller = new(session, () => world, _ => throw new InvalidOperationException("The selected guardian approach should not restore a choice."), output) { StrategicCombat = true };
        Type type = typeof(AutoPlayController);
        type.GetField("run", privateInstance)!.SetValue(controller, saved);
        type.GetField("planner", privateInstance)!.SetValue(controller, new AutoPlayPlanner(saved.Coverage));
        type.GetField("runDirectory", privateInstance)!.SetValue(controller, output);
        var tick = type.GetMethod("Tick", privateInstance)!;
        BattleSession? guardian = null;
        void PresentBattle(BattleSession battle)
        {
            if (battle.EncounterId == 363)
            {
                guardian = battle;
            }
            battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * 6);
            world.SynchronizeBattlePresentation();
        }
        Action<BattleSession> presentBattle = PresentBattle;
        for (int step = 0; step < 24000 && session.State.LastNativeBattle?.Formation != 363 && session.State.NativeGameOver is null; step++)
        {
            tick.Invoke(controller, [presentBattle, null]);
            saved.Steps++;
        }
        Assert.NotNull(guardian);
        string party = string.Join(", ", guardian.Combatants.Where(actor => actor.IsPlayer).Select(actor => $"{actor.Id}:{actor.CurrentHp}/{actor.NativeStatus0:X}/{actor.NativeStatus1:X}"));
        string enemies = string.Join(", ", guardian.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive).Select(actor => $"{actor.ModelId}:{actor.CurrentHp}"));
        string contacts = string.Join(" | ", guardian.Events.Where(entry => entry.Kind == "Damage" || entry.Kind.Contains("Status", StringComparison.Ordinal)).TakeLast(24).Select(entry => $"{entry.Frame}:{entry.Kind}:{entry.ActorId}>{entry.TargetId}:{entry.Amount}:{entry.Message}"));
        Assert.True(session.State.LastNativeBattle is { Formation: 363, Result: 4 }, $"Sphinx result {guardian.Outcome} at frame {guardian.Frame}, party [{party}], enemies [{enemies}]. {contacts}");
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds.Take(original.AppliedBattleResultIds.Length));
    }

    [Fact]
    public void CastleTrainingRecoversKnockedOutGuardianWithOwnedItem()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicCastleRetreatTests.6");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-castle-guardian-recovery");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();

        const int Siren = 3;
        const int GReturner = 39;
        int stock = original.Economy!.Items.Single(item => item.ItemId == GReturner).Count;
        Assert.Equal(0, original.CharacterVitals!.GuardianForces[Siren].HitPoints);
        Assert.True(world.TryRecoverStrategicTrainingGuardian(Siren));
        Assert.True(session.State.CharacterVitals!.GuardianForces[Siren].HitPoints > 0);
        Assert.Equal(stock - 1, session.State.Economy!.Items.Single(item => item.ItemId == GReturner).Count);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Assert.False(world.TryRecoverStrategicTrainingGuardian(Siren));
    }

    [Fact]
    public void CastleTrainingRestsThePartyAfterTheFinalWorldBattle()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicCastleRetreatTests.7");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-castle-party-rest");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();

        const int cottage = 35;
        Assert.Equal(SceneKind.WorldMap, session.State.Scene);
        NativeCharacterVitals before = original.CharacterVitals!;
        int[] knockedOut = Enumerable.Range(0, 16).Where(id => (before.GuardianForces[id].Flags & 1) != 0 && before.GuardianForces[id].HitPoints == 0).ToArray();
        Assert.True(knockedOut.Length >= 2);
        int stock = original.Economy!.Items.Where(item => item.ItemId == cottage).Sum(item => item.Count);
        Assert.True(world.TryRestoreStrategicArmoryParty());
        NativeCharacterVitals after = session.State.CharacterVitals!;
        foreach (int id in knockedOut)
        {
            Assert.Equal(after.Definitions.GuardianForceMaximum(id, after.GuardianForces[id]), after.GuardianForces[id].HitPoints);
        }
        Assert.Equal(stock - 1, session.State.Economy!.Items.Where(item => item.ItemId == cottage).Sum(item => item.Count));
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Assert.False(world.TryRestoreStrategicArmoryParty());

        const int magicalLamp = 168;
        const int diablos = 5;
        Assert.False(after.JunctionMagicSlotAvailable(0, 0));
        Assert.Equal(0, after.GuardianForces[diablos].Flags & 1);
        int lamps = session.State.Economy.Items.Where(item => item.ItemId == magicalLamp).Sum(item => item.Count);
        Assert.False(world.TryPrepareStrategicPrisonHealth());
        Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
        Assert.True(world.TryPrepareStrategicPrisonHealth());
        Assert.Equal(lamps - 1, session.State.Economy!.Items.Where(item => item.ItemId == magicalLamp).Sum(item => item.Count));
        Assert.Equal((ushort)811, world.Events.PendingMenuBattle!.Formation);
        Assert.Null(session.State.PendingBattleEncounter!.ScriptedOwner);
        Assert.Equal(1, session.State.CharacterVitals!.GuardianForces[diablos].Flags & 1);
        Assert.True(session.State.CharacterVitals.GuardianForces[diablos].HasLearnedAbility(1));
        Assert.False(world.TryPrepareStrategicPrisonHealth());
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
    }

    [Fact]
    public void CastleWorldTrainingLoadoutConvergesBeforeReturningInside()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicCastleRetreatTests.18");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-castle-ward-loadout");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        using AutoPlayController controller = new(session, () => world, _ => throw new InvalidOperationException("Menu preparation should not restore a choice."), output)
        {
            StrategicCombat = true,
            StopBeforeBattleFormation = 441
        };
        const System.Reflection.BindingFlags privateInstance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        Type type = typeof(AutoPlayController);
        type.GetField("run", privateInstance)!.SetValue(controller, saved);
        type.GetField("planner", privateInstance)!.SetValue(controller, new AutoPlayPlanner(saved.Coverage));
        type.GetField("runDirectory", privateInstance)!.SetValue(controller, output);
        var tick = type.GetMethod("Tick", privateInstance)!;
        long startFrame = world.Events.Frame;
        for (int step = 0; step < 128 && world.Events.Frame == startFrame; step++)
        {
            tick.Invoke(controller, [null, null]);
            saved.Steps++;
        }
        Assert.True(saved.CastleWardLoadoutPrepared);
        Assert.True(world.Events.Frame > startFrame);
        NativeCharacterVitals after = session.State.CharacterVitals!;
        Assert.NotEqual(0u, after.Records[0].Junction.GuardianForces & 1 << 5);
        Assert.Equal(23, after.Records[0].Junction.MagicJunctions[0]);
        Assert.NotEqual(0u, after.Records[1].Junction.GuardianForces & 1 << 3);
        Assert.True(after.GetMagicMaximumHitPoints(0) > original.CharacterVitals!.GetMagicMaximumHitPoints(0));
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
    }

    private static void PlayCastleRoute(string fixture, int source, bool? trainingComplete, int destination)
    {
        string manifest = TestResources.FixturePath(fixture);
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(source, original.FieldId);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-castle-guardian-route");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        GameWorld CreateWorld() => new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods)
        {
            AutoPlayFastMovement = true
        };
        GameWorld world = CreateWorld();
        world.EnsureField();
        const System.Reflection.BindingFlags privateInstance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        AutoPlayController? running = null;
        using AutoPlayController controller = new(session, () => world, Restore, output) { StrategicCombat = true };
        running = controller;
        void Restore(GameState state)
        {
            world.Dispose();
            session = new(state);
            world = CreateWorld();
            running!.BindSession(session);
        }
        Type type = typeof(AutoPlayController);
        if (trainingComplete is bool complete)
        {
            saved.CastleWardTrainingComplete = complete;
        }
        type.GetField("run", privateInstance)!.SetValue(controller, saved);
        type.GetField("planner", privateInstance)!.SetValue(controller, new AutoPlayPlanner(saved.Coverage));
        type.GetField("runDirectory", privateInstance)!.SetValue(controller, output);
        var tick = type.GetMethod("Tick", privateInstance)!;
        void PresentBattle(BattleSession battle)
        {
            battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep * 6);
            world.SynchronizeBattlePresentation();
        }
        Action<BattleSession> presentBattle = PresentBattle;
        bool ReachedDestination() => destination < 72 ? session.State is { Scene: SceneKind.WorldMap, WorldArrival.EntryIndex: short spawn } && spawn == destination : session.State.FieldId == destination;
        for (int step = 0; step < 500 && !ReachedDestination() && session.State.NativeGameOver is null; step++)
        {
            tick.Invoke(controller, [presentBattle, null]);
            saved.Steps++;
        }
        if (trainingComplete == false)
        {
            Assert.True(saved.CastleWardTraining);
        }
        Assert.True(ReachedDestination(), $"Expected destination {destination}, got {session.State.Scene} {session.State.FieldId}. {string.Join(" | ", saved.RecentActions.TakeLast(12))}");
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds.Take(original.AppliedBattleResultIds.Length));
        if (destination < 72)
        {
            for (int step = 0; step < 20 && session.State.Scene == SceneKind.WorldMap; step++)
            {
                tick.Invoke(controller, [presentBattle, null]);
                saved.Steps++;
            }
            Assert.Equal(SceneKind.WorldMap, session.State.Scene);
            Assert.NotNull(session.State.World);
            Assert.Contains(saved.RecentActions, entry => entry.Scene == "WorldMap" && entry.Action.Contains("\"Kind\":\"Move\"", StringComparison.Ordinal));
        }
        if (destination == 598)
        {
            NativeCharacterVitals vitals = session.State.CharacterVitals!;
            Assert.Equal(16, vitals.GuardianForces[3].Learning);
            Assert.Equal(13, vitals.GuardianForces[6].Learning);
            byte[] activeRows = vitals.GetBattlePartyRows(3);
            Assert.Contains(activeRows, row => (vitals.Records[row].Junction.GuardianForces & 1 << 3) != 0);
            Assert.Contains(activeRows, row => (vitals.Records[row].Junction.GuardianForces & 1 << 6) != 0);
        }
        if (source == 583 && destination == 596)
        {
            Assert.True(saved.CastleRecovery is { ForFinalReserves: true, ReturnedInside: false });
            for (int step = 0; step < 300 && session.State.FieldId == 596 && world.HasStrategicFinalReserveDeficit(); step++)
            {
                tick.Invoke(controller, [presentBattle, null]);
                saved.Steps++;
            }
            Assert.Equal(596, session.State.FieldId);
            Assert.False(world.HasStrategicFinalReserveDeficit());
            Assert.All(session.State.CharacterVitals!.Records.Take(6), actor => Assert.True(actor.HitPoints.IsPositive && (actor.Status & 5) == 0));
            Assert.Equal(10, session.EventMemory.Read(334, 1).RequireExact());
        }
        if (trainingComplete is null && source == 598 && destination == 596)
        {
            for (int step = 0; step < 64 && session.State.FieldId == 596 && !saved.CastleWardLoadoutPrepared; step++)
            {
                tick.Invoke(controller, [presentBattle, null]);
                saved.Steps++;
            }
            Assert.True(saved.CastleWardLoadoutPrepared);
            NativeCharacterVitals vitals = session.State.CharacterVitals!;
            Assert.Contains(vitals.GetBattlePartyRows(3), row =>
            {
                BattleNativePlayerStatRules rules = world.BattleResources.ReadPlayerNativeStatRules(vitals, row);
                return rules.ProjectStatusResistances(vitals.GetMagicInventory(row))[(int)NativeStatusId.Petrify] == 200;
            });
            Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        }
        world.Dispose();
    }
    [Fact]
    public void NativeCastleExitPreservesTheNewSeal()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicCastleRetreatTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(571, original.FieldId);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-castle-retreat");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods)
        {
            AutoPlayFastMovement = true,
            ReadStrategicAutoPlayPartyEnabled = () => true
        };
        world.EnsureField();
        world.PrepareStrategicAutoPlayParty(seedScan: false, saved.StrategicCombatActions);
        Assert.True(world.HasStrategicCastlePartyKnockouts());
        Assert.True(world.HasStrategicCastlePreparationStock());
        Assert.Equal(8, session.EventMemory.Read(334, 1).RequireExact());
        world.PrepareStrategicCastleRetreat();
        AutoPlayTarget[] approaches = world.DiscoverAutoPlayTargets().Where(target => target.CoverageId == "571:gateway:0").ToArray();
        foreach (AutoPlayTarget target in approaches)
        {
            AutoPlayWalkResult walk = world.WalkAutoPlayApproach(target, () => { });
            if (walk is { Arrived: true, Interrupted: false })
            {
                walk = world.WalkAutoPlayContact(target, () => { });
            }
            if (walk.Interrupted)
            {
                Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Walk {target.Id} interrupted at actual field {session.State.FieldId} frame {world.Events.Frame}.");
                break;
            }
        }
        if (session.State.FieldId == 569)
        {
            return;
        }

        Assert.NotNull(session.State.RandomEncounters?.Pending);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.Equal(379, battle.EncounterId);
        BattleCombatant sole = battle.Combatants.Single(actor => actor.IsPlayer && actor.IsAlive);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Native 379 party {sole.Id} HP {sole.CurrentHp}, VIT {sole.Defense}, SPR {sole.Spirit}; enemy Draw {string.Join(",",battle.Combatants.First(actor=>!actor.IsPlayer).NativeDrawSlots.Select(d=>d.Id))}.");
        TimeSpan elapsed = PresentationTiming.SimulationStep * 6;
        for (int step = 0; step < 2400 && battle.Outcome == BattleOutcome.Active; step++)
        {
            BattleInput input = battle.PlanStrategicAutoPlayInput(saved.StrategicCombatActions, allowGroupEmergencyWithdrawal: true, preferOptionalWithdrawal: true);
            if (input.Kind != BattleInputKind.Tick)
            {
                world.ApplyBattleInput(input);
            }
            battle.AdvanceNativeGraphicsPresentation(elapsed);
            world.SynchronizeBattlePresentation();
        }
        string receipt = $"Native outcome {battle.Outcome}/{battle.NativeResult} f{battle.Frame}, HP {sole.CurrentHp}, killer {sole.LastNativeAction?.Command}/{sole.LastNativeAction?.ActionId}, latest contacts {string.Join("|", battle.Events.Where(e => e.Kind == "Damage").TakeLast(6).Select(e => $"{e.Frame}:{e.ActorId}>{e.TargetId}:{e.Amount}"))}.";
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine(receipt);
        Assert.Equal((byte)2, battle.NativeResult);
    }

    [Fact]
    public void RecoveryVisitRequiresANewSealAndActualExteriorReturn()
    {
        Assert.Null(AutoPlayController.AdvanceCastleRecovery(null, 0, 571, 576, true));
        Assert.Null(AutoPlayController.AdvanceCastleRecovery(null, 8, 571, 576, false));
        CastleRecoveryVisit visit = Assert.IsType<CastleRecoveryVisit>(AutoPlayController.AdvanceCastleRecovery(null, 8, 571, 576, true));
        Assert.False(visit.ReturnedInside);
        Assert.Same(visit, AutoPlayController.AdvanceCastleRecovery(visit, 8, 596, 569, false));
        CastleRecoveryVisit returned = Assert.IsType<CastleRecoveryVisit>(AutoPlayController.AdvanceCastleRecovery(visit, 8, 569, 596, false));
        Assert.True(returned.ReturnedInside);
        Assert.Same(returned, AutoPlayController.AdvanceCastleRecovery(returned, 8, 571, 576, true));
        Assert.Equal(new CastleRecoveryVisit(10, false), AutoPlayController.AdvanceCastleRecovery(returned, 10, 570, 569, true));

        CastleRecoveryVisit antechamber = Assert.IsType<CastleRecoveryVisit>(AutoPlayController.AdvanceCastleRecovery(returned, 8, 583, 566, false, needsAntechamberRecovery: true));
        Assert.Equal(new CastleRecoveryVisit(8, false, true), antechamber);
        CastleRecoveryVisit secondReturn = Assert.IsType<CastleRecoveryVisit>(AutoPlayController.AdvanceCastleRecovery(antechamber, 8, 569, 596, false));
        Assert.Equal(new CastleRecoveryVisit(8, true, true), secondReturn);
        Assert.Same(secondReturn, AutoPlayController.AdvanceCastleRecovery(secondReturn, 8, 583, 566, false, needsAntechamberRecovery: true));
        CastleRecoveryVisit reserveTrip = Assert.IsType<CastleRecoveryVisit>(AutoPlayController.AdvanceCastleRecovery(secondReturn, 8, 583, 566, false, needsFinalReserves: true));
        Assert.Equal(new CastleRecoveryVisit(8, false, FromFinalAntechamber: true, ForFinalReserves: true), reserveTrip);
        CastleRecoveryVisit reservesReturned = Assert.IsType<CastleRecoveryVisit>(AutoPlayController.AdvanceCastleRecovery(reserveTrip, 8, 569, 596, false));
        Assert.Same(reservesReturned, AutoPlayController.AdvanceCastleRecovery(reservesReturned, 8, 583, 566, false, needsFinalReserves: true));
    }
}
