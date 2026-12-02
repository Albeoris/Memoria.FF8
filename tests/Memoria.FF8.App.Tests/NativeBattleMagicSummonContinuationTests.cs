using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleMagicSummonContinuationTests
{
    [Fact]
    public void Installed_counter_retires_its_original_geometry_packet_without_an_impact()
    {
        string manifest = TestResources.FixturePath("App.Tests.NativeBattleMagicSummonContinuationTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("magic-summon");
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
        world.ApplyBattleInput(new(BattleInputKind.ConfigurePlaythrough, FullCombat: true));
        bool contacted = false;
        AutoPlayWalkResult? lastWalk = null;
        for (int step = 0; step < 120 && world.Events.PendingInteractiveBattle is null; step++)
        {
            if (world.TryApplyStrategicFieldRecovery() || world.TryTransferStrategicRecoveryMagic())
            {
                continue;
            }
            if (!contacted && world.DiscoverAutoPlayTargets().FirstOrDefault(candidate => candidate.Kind == AutoPlayTargetKind.Contact && candidate.ObjectId == 6) is { } target)
            {
                AutoPlayWalkResult walk = world.WalkAutoPlayApproach(target, () => { });
                if (!walk.Interrupted && walk.Arrived && !walk.ContactTriggered)
                {
                    walk = world.WalkAutoPlayContact(target, () => { });
                }
                lastWalk = walk;
                if (walk.ContactTriggered)
                {
                    contacted = true;
                    continue;
                }
            }
            if (world.CurrentDialogue is { CanConfirm: true } dialogue)
            {
                Assert.Null(dialogue.FirstChoice);
                PlayerActionResult confirmation = world.Apply(new(PlayerActionKind.Confirm) { DialogueTextPresented = true });
                Assert.True(confirmation.Accepted, confirmation.Detail);
            }
            else if (world.NextTrigger.Kind == PlayerTriggerKind.Dialogue)
            {
                world.AdvanceAutoPlayInputFrame();
            }
            else
            {
                world.Apply(new(PlayerActionKind.Wait, WaitWhilePlayable: true));
            }
        }
        Assert.True(world.Events.PendingInteractiveBattle is not null, $"Frame {world.NextTrigger.Frame}, dialogue {world.CurrentDialogue?.CanConfirm}, contacted {contacted}, walk {lastWalk}, targets {string.Join(", ", world.DiscoverAutoPlayTargets().Select(target => target.Id))}.");
        NativeBattleCompletion request = Assert.IsType<NativeBattleCompletion>(world.Events.PendingInteractiveBattle);
        Assert.Equal((363, 6, 27, 124), ((int)request.Encounter, request.ObjectId, request.ScriptId, request.Operation));
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.Equal(363, battle.EncounterId);
        HashSet<int> usedActions = saved.StrategicCombatActions!;
        TimeSpan elapsed = PresentationTiming.SimulationStep * saved.StrategicBattleSpeedMultiplier!.Value;
        long? invocation = null;
        for (int step = 0; step < 6000 && battle.Outcome == BattleOutcome.Active; step++)
        {
            usedActions.UnionWith(battle.StrategicAutoPlayCompletedUses);
            BattleInput input = battle.PlanStrategicAutoPlayInput(usedActions);
            if (input.Kind != BattleInputKind.Tick)
            {
                world.ApplyBattleInput(input);
            }
            battle.AdvanceNativeGraphicsPresentation(elapsed);
            world.SynchronizeBattlePresentation();
            BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
            if (process.Graphics.OriginalEffect is { RequestedEffect: 283, Parameters: { } parameters } && invocation is null)
            {
                invocation ??= Assert.IsType<long>(process.ActiveActionToken);
                NativeBattleActionHeaderSlot header = process.ActionPackets.ReadHeader(parameters.Header);
                Assert.Equal(process.FindOriginalActor(NativeBattleModelSlot.Decode(4)), header.Source);
                NativeBattleContactPacket geometry = Assert.Single(process.ActionPackets.ReadHeaderContacts(parameters.Header));
                Assert.Equal(process.FindOriginalActor(NativeBattleModelSlot.Decode(3)), geometry.Primary.Recipient);
                Assert.NotEqual(header.Source, geometry.Primary.Recipient);
                Assert.Equal(0, geometry.Primary.Amount6);
                Assert.Null(geometry.Secondary);
            }
            if (invocation is long token && process.ActiveActionToken != token)
            {
                Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
                return;
            }
        }
        Assert.Fail($"Original Magic Summon did not retire at callback {battle.NativeHostCallbacks}, frame {battle.Frame}.");
    }
}
