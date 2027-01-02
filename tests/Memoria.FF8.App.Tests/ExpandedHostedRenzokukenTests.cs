using System.Collections.Immutable;
using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class ExpandedHostedRenzokukenTests
{
    private const string Squall = "party-0";
    private const int CallbackBudget = 3200;
    private const int CrisisSelectionBudget = 64;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Installed_gunblade_profile_routes_manual_edges_through_attack_and_each_limit_contact(bool managed)
    {
        string directory = TestResources.GameDirectory;
        if (managed)
        {
            string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GUNBLADE_PROFILE_ROOT");
            Assert.SkipUnless(Directory.Exists(root), "Configure the optional installed gunblade profile.");
            string mods = Path.Combine(root!, "Mods");
            using GameResourceHost installed = new(directory, applicationBaseDirectory: root, watch: false, modLocations: new(mods, [], mods, mods), compatibilityCatalogDirectory: Path.Combine(root, "Official"));
            using GameAssets selected = new(directory, resources: installed.Resources, modelOverrides: installed);
            VerifyInstalledGunbladeWindows(selected);
            VerifyGunbladeProfile(installed, managed);
            return;
        }

        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-trigger-windows-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "mods");
            string package = Path.Combine(mods, "Memoria", "Triggers");
            Directory.CreateDirectory(Path.Combine(package, "tables"));
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"trigger-windows","name":"Triggers","package":"Fixtures","description":{"en":"Trigger windows."}}""");
            File.WriteAllText(Path.Combine(package, NativeBattlePresentationRateResources.DocumentPath), """{"schemaVersion":1,"hostRate":30}""");
            using GameAssets original = new(directory);
            var effects = original.ReadNativeRenzokukenResources().Where(resource => resource.MagicId is 160 or 141 or 259 or 332 or 333).Select(resource => new { magicId = resource.MagicId, windows = resource.Timeline.InputThresholds.Select(_ => new { start = 23, end = 34, contactPoseFrame = 6 }) });
            var profile = new { modelId = 0, attack = new { start = 16, end = 23 }, barLead = 6, promptLead = 2, effects };
            File.WriteAllText(Path.Combine(package, NativeGunbladeTriggerResources.DocumentPath), System.Text.Json.JsonSerializer.Serialize(new { schemaVersion = 1, profile }));
            using GameResourceHost resources = new(directory, applicationBaseDirectory: temporary.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            VerifyGunbladeProfile(resources, managed);
        }
        finally
        {
            temporary.Delete(true);
        }
    }

    private static void VerifyInstalledGunbladeWindows(GameAssets selected)
    {
        NativeGunbladeTriggerProfile profile = Assert.IsType<NativeGunbladeTriggerProfile>(selected.ReadNativeBattleGraphicsRules().GunbladeTriggers);
        var sequences = selected.ReadNativeRenzokukenResources();
        Assert.Equal(16, sequences.Length);
        Assert.Equal(sequences.Select(sequence => sequence.MagicId).Order(), profile.Effects.Select(effect => effect.MagicId).Order());
        int contacts = 0;
        foreach (BattleNativeRenzokukenResource sequence in sequences)
        {
            BattleNativeRenzokukenBlock block = new(sequence.ShowBar, sequence.Segments, sequence.Timeline);
            NativeGunbladeTriggerPlan plan = Assert.IsType<NativeGunbladeTriggerPlan>(profile.Bind(profile.ModelId, sequence.MagicId, block));
            Assert.Equal(sequence.Timeline.InputThresholds.Length, plan.Windows.Length);
            BattleNativeRenzokukenResource timed = profile.BindContactFrames(sequence);
            Assert.Equal(sequence.Timeline, timed.Timeline);
            contacts += plan.Windows.Length;
        }
        Assert.Equal(99, contacts);
    }

    private static void VerifyGunbladeProfile(GameResourceHost resources, bool managed)
    {
        RunWorld(false, 4, (world, battle, process, caster, target) =>
        {
            Assert.Equal(30, process.HostRate);
            battle.SetGunbladeMode(BattleGunbladeMode.Manual);
            ushort magic = PrepareSelection(battle, caster, target, null);
            int count = Assert.Single(battle.ReadDefinition().NativeRenzokukenResources, resource => resource.MagicId == magic).Timeline.InputThresholds.Length;
            Queue(world, target);
            PressAndDrain(true, count);
            BattleCombatant enemy = battle.Combatants.First(IsAvailableEnemy);
            caster.Atb = BattleSession.AtbMaximum;
            world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: caster.Id, TargetId: enemy.Id));
            PressAndDrain(false, 1);

            void PressAndDrain(bool limit, int contacts)
            {
                List<int> pressed = [];
                int first = battle.Events.Count;
                for (int callback = 0; callback < CallbackBudget && !IsIdle(battle, process); callback++)
                {
                    try
                    {
                        world.ApplyBattleInput(new(BattleInputKind.Tick));
                    }
                    catch (InvalidDataException failure) when (process.TriggerWidget is { } trigger)
                    {
                        NativeBattleGraphicsModel model = process.Graphics.ActorModels.Get(trigger.Actor);
                        throw new InvalidDataException($"Trigger {trigger.SourceMagicId} #{trigger.Input.ContactIndex} at {trigger.Input.PoseClock}+{trigger.Input.SubframeClock} with thresholds {string.Join(",", trigger.Block.Timeline.InputThresholds)}, pending {process.PendingTrigger?.ContactIndex}, pressed {string.Join(",", pressed)}, source {trigger.SourceSequence}, active {model.Sequence}/{model.SequenceFrame}, offset {model.SequenceState?.Offset46}. {failure.Message}", failure);
                    }
                    if (!battle.CanTriggerGunblade || process.TriggerWidget is not { } widget)
                    {
                        continue;
                    }
                    int offset = widget.Input.PoseClock + widget.Input.SubframeClock - widget.Block.Timeline.InputThresholds[widget.Input.ContactIndex];
                    NativeGunbladeTriggerPlan plan = Assert.IsType<NativeGunbladeTriggerPlan>(widget.TriggerPlan);
                    NativeGunbladeWindow window = plan.Windows[widget.Input.ContactIndex];
                    if (!managed || !limit)
                    {
                        Assert.Equal(limit ? new NativeGunbladeWindow(23, 34) { ContactPoseFrame = 6 } : new NativeGunbladeWindow(16, 23), window);
                    }
                    bool accepts = offset >= window.Start && offset <= window.End;
                    Assert.Equal(accepts, battle.GunbladeTriggerWindowOpen);
                    if (limit)
                    {
                        Assert.Equal(accepts, battle.NativeRenzokukenTriggerWindowOpen);
                        Assert.Equal(accepts, battle.NativeRenzokukenGauge?.TriggerWindowOpen ?? false);
                    }
                    // Each 30 Hz host tick can advance two UI polls. Aim past the default limit where possible.
                    if (accepts && (!limit || offset >= Math.Min(28, window.End - 1)))
                    {
                        world.ApplyBattleInput(new(BattleInputKind.GunbladeTrigger));
                        Assert.True(process.TriggerWidget!.PendingTrigger);
                        Assert.False(battle.CanTriggerGunblade);
                        pressed.Add(widget.Input.ContactIndex);
                    }
                }
                Assert.True(IsIdle(battle, process));
                Assert.Equal(Enumerable.Range(0, contacts), pressed);
                Assert.Equal(contacts, battle.Events.Skip(first).Count(entry => entry.ActorId == Squall && entry.Kind == "GunbladeTrigger"));
            }
        }, resources: resources);
    }

    [Fact]
    public void Installed_Renzokuken141_waits_for_its_own_visible_widget_close()
    {
        string directory = TestResources.GameDirectory;
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        using GameWorld world = new(session, directory);
        (int Formation, int Slot)[] placements = [(343, 0), (284, 0), (279, 0), (22, 0), (76, 0), (106, 0), (227, 0), (115, 0), (129, 0), (80, 0), (360, 1), (220, 0)];
        ImmutableArray<BattleEnemyRosterSource> donors = placements.Select(row => new BattleEnemyRosterSource(row.Formation, row.Slot, world.BattleResources.FormationSourceHash(row.Formation))).ToImmutableArray();
        DiagnosticCharacterPreparation squall = new(0, 0, [], [0]) { HitPoints = 1, Weapon = 0, MagicCommand = new(0, 20) };
        BattleInput command = new(BattleInputKind.Action, ActorId: Squall, TargetId: "enemy-0", Ability: BattleAbility.LimitBreak, ActionId: 5 << 16);
        DiagnosticBattleRequest request = new(36, 0, 128, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new([new(0, true)], [squall], true),
            Target = new("enemy-0", 7, 17, 0, 3, 0xC3u, 1, null, null),
            Roster = new(donors, 0) { DonorCount = 4 },
            Driver = new(command, 141) { ExpectedNativeCommand = 5, ExpectedNativeAction = 65533, LimitSelection = new(1, 1, 256) }
        };
        BattleSession battle = world.StartDiagnosticBattle(request);
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        List<HostedRenzokukenContact> impacts = [];
        bool widgetStillClosingAfterEffect = false;
        int eventStart = battle.Events.Count;
        long observedCallback = 0;
        try
        {
            TickUntil(() => RecreateGame.DiagnosticCommandReady(battle, request.Driver!));
            Assert.True(battle.SelectDiagnosticLimit(Squall, request.Driver!.LimitSelection!).Accepted);
            world.ApplyBattleInput(command);
            TickUntil(() => battle.Events.Skip(eventStart).Any(entry => entry is { Kind: "ActionComplete", ActorId: Squall }));
            Assert.Equal(Enumerable.Range(1, 5), impacts.Select(impact => (int)impact.Index));
            Assert.All(impacts, impact => Assert.Equal((ushort)141, impact.Owner.MagicId));
            Assert.True(widgetStillClosingAfterEffect);
            Assert.Null(process.TriggerWidget);
            Assert.Null(process.ActiveActionToken);
            Assert.Null(battle.GetNativeRenzokuken(Squall));
        }
        catch
        {
            world.AbandonFaultedDiagnosticBattle();
            throw;
        }

        void TickUntil(Func<bool> condition)
        {
            for (int frame = 0; frame < CallbackBudget && !condition(); frame++)
            {
                if (battle.NativeEntryReady && battle.ObserveDiagnosticDrainBlockers().Count == 0)
                {
                    battle.AdvanceTurn();
                }
                battle.Tick();
                widgetStillClosingAfterEffect |= process.ActiveActionToken is not null &&
                    process.Graphics.OriginalEffect is { RequestedEffect: 141, ReturnedDescriptor: 0 } &&
                    process.TriggerWidget is { SourceMagicId: 141, ClosingPhase: >= 8 };
                if (process.LastFrameServices is { } services && observedCallback != process.Graphics.Callback)
                {
                    observedCallback = process.Graphics.Callback;
                    impacts.AddRange(services.ReadOrderedReceipts().OfType<NativeBattlePresentationContactReceived>().Select(receipt => receipt.Renzokuken).OfType<HostedRenzokukenContact>());
                }
            }
            Assert.True(condition(), $"Renzokuken phase {process.TriggerWidget?.ClosingPhase}, effect {process.Graphics.OriginalEffect?.RequestedEffect}, hits {impacts.Count}.");
        }
    }

    [Fact]
    public void Installed_Norg_death_dialogue_retires_its_zero_impact_self_context()
    {
        RunWorld(false, ExpandedBattleInstalledEntry.Seed, (world, battle, process, caster, target) =>
        {
            target.CurrentHp = 1;
            caster.Atb = BattleSession.AtbMaximum;
            world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: caster.Id, TargetId: target.Id));
            bool sawDeathHeader = false;
            for (int callback = 0; callback < CallbackBudget && (!sawDeathHeader || !IsIdle(battle, process)); callback++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
                foreach (var published in process.ActionPackets.PublishedHeaders().Where(row => row.Slot is { Command: 8, Action: 289 }))
                {
                    Assert.Equal((ushort)0, published.Slot.Effect);
                    Assert.Equal((byte)19, published.Slot.Sequence);
                    sawDeathHeader = true;
                }
            }
            Assert.True(sawDeathHeader && IsIdle(battle, process));
            Assert.False(target.IsAlive);
            Assert.True(target.Untargetable);
            BattleCombatant[] sideModels = battle.Combatants.Where(actor => !actor.IsPlayer && actor.ModelId is 80 or 81).ToArray();
            Assert.Equal(2, sideModels.Length);
            Assert.All(sideModels, actor => Assert.True(actor.Untargetable));
        }, formation: 63, targetModel: 77);
    }

    [Theory]
    [InlineData(794, 105, 286, 14, 308)]
    [InlineData(216, 103, 191, 16, 314)]
    public void Installed_death_transition_retires_its_original_neutral_headers(ushort formation, int model, ushort action, byte sequence, ushort effect)
    {
        RunWorld(false, ExpandedBattleInstalledEntry.Seed, (world, battle, process, caster, target) =>
        {
            int eventStart = battle.Events.Count;
            BattleModelOwner owner = battle.ReadPresentationModelOwner(target.Id);
            target.CurrentHp = 1;
            if (effect == 308)
            {
                foreach (BattleCombatant actor in battle.Combatants)
                {
                    actor.Atb = 0;
                }
            }
            caster.Atb = BattleSession.AtbMaximum;
            if (effect == 308)
            {
                Assert.True(battle.CanChoosePlayerCommand(caster.Id), $"The fixture attacker {caster.Id} has HP={caster.CurrentHp}, active={caster.IsActive}, busy={caster.IsBusy}, outcome={battle.Outcome}.");
            }
            world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: caster.Id, TargetId: target.Id));
            bool supportingHeader = false;
            bool focalHeader = false;
            bool invoked = false;
            for (int callback = 0; callback < CallbackBudget && (!invoked || !IsIdle(battle, process)); callback++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
                invoked |= process.Graphics.OriginalEffect is { ReturnedDescriptor: > 0 } owned && owned.RequestedEffect == effect;
                foreach (var published in process.ActionPackets.PublishedHeaders().Where(row => row.Slot is { Command: 8 } && row.Slot.Source == owner))
                {
                    if (model == 105 && published.Slot.Action == 74)
                    {
                        Assert.Equal((byte)12, published.Slot.Sequence);
                        Assert.Equal((ushort)0, published.Slot.Effect);
                        Assert.Equal(1, published.Slot.ReadContactCount());
                        supportingHeader = true;
                    }
                    if (published.Slot.Action == action)
                    {
                        Assert.Equal(sequence, published.Slot.Sequence);
                        Assert.Equal(effect, published.Slot.Effect);
                        Assert.Equal(1, published.Slot.ReadContactCount());
                        focalHeader = true;
                    }
                }
            }
            Assert.Equal(model == 105, supportingHeader);
            Assert.True(focalHeader && invoked && IsIdle(battle, process));
            Assert.False(target.IsAlive);
            Assert.DoesNotContain(battle.Events.Skip(eventStart), item => item.Kind == "EffectContact" && item.ActorId == target.Id);
        }, formation: formation, targetModel: model, startInCrisis: effect != 308);
    }

    [Theory]
    [InlineData(159, 92, 9)]
    [InlineData(161, 131, 738)]
    [InlineData(335, 77, 63)]
    [InlineData(337, 117, 813)]
    [InlineData(339, 112, 796)]
    [InlineData(340, 126, 982)]
    public void Installed_special_target_Renzokuken_rebinds_and_releases_its_actual_models(ushort magic, int targetModel, ushort formation)
    {
        RunWorld(false, ExpandedBattleInstalledEntry.Seed, (world, battle, process, caster, target) =>
        {
            BattleModelOwner source = battle.ReadPresentationModelOwner(caster.Id);
            BattleModelOwner recipient = battle.ReadPresentationModelOwner(target.Id);
            BattleModelOwner? companion = null;
            if (magic == 339)
            {
                Assert.True(process.ActionPackets.ModelAliases.TryEncodeExact(recipient, out byte original));
                companion = process.ActionPackets.ModelAliases.DecodeLiteral(checked((byte)(original + 1)));
                Assert.NotEqual(recipient, companion);
                Assert.Contains(battle.ReadDefinition().Combatants, actor => actor.Id == ((BattleEnemyActorModel)companion).Actor.ActorId && actor.InitialActive);
            }
            if (magic == 337)
            {
                NativeBattleEnemyAllocation generation = Assert.Single(battle.Capture().NativeAllocations, allocation => allocation.Id == target.Id);
                Assert.Equal(target.SceneSlot, generation.SceneSlot);
                Assert.Equal(recipient, new BattleEnemyActorModel(new(generation.Id)));
            }
            (int? Source, int? Target) originalResources = (process.Graphics.ActorModels.Get(source).OriginalResourceRow104, process.Graphics.ActorModels.Get(recipient).OriginalResourceRow104);
            Assert.Equal(magic, PrepareSelection(battle, caster, target, null, magic));
            int initialEvent = battle.Events.Count;
            bool boundSource = false;
            bool boundTarget = false;
            bool boundCompanion = false;
            bool targetSelectedBeforeBinding = false;
            long observedCallback = process.Graphics.Callback;
            List<NativeBattlePresentationContactReceived> contacts = [];
            List<NativeBattlePresentationCompletionRequested> completions = [];
            Queue(world, target);
            for (int tick = 0; tick < CallbackBudget; tick++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
                Assert.Same(process, battle.Presentation);
                NativeBattleGraphicsModel targetGraphics = process.Graphics.ActorModels.Get(recipient);
                boundSource |= process.Graphics.ActorModels.Get(source) is { ResourceRenzokukenTargetBank: null } actor && actor.ResourceMagicId == magic;
                if (targetGraphics.ResourceMagicId == magic)
                {
                    Assert.Equal((byte?)0, targetGraphics.ResourceRenzokukenTargetBank);
                    boundTarget |= targetGraphics is { Sequence: 1, SequenceState: not null };
                }
                else if (magic is 339 or 340 && !boundTarget && targetGraphics.Sequence == 1 &&
                    process.Graphics.OriginalEffect is { Parameters: { } parameters } selected && selected.Binding.Effect == magic &&
                    parameters.Source == source && selected.EntryFirstRecipient == recipient &&
                    process.ActionPackets.ReadHeader(parameters.Header) is { Command: 5 } admitted && admitted.Effect == magic)
                {
                    uint controller = magic == 339 ? NativeBattleRenzokukenSpecialProfiles.Renzokuken339.ControllerCallback : NativeBattleRenzokukenSpecialProfiles.Renzokuken340.ControllerCallback;
                    targetSelectedBeforeBinding |= selected.Pools.SelectMany(pool => pool.Slots).Any(task => (task.Flags & 1) != 0 && task.Callback == controller && task.ReadWord(12) == 2);
                }
                if (companion is not null && process.Graphics.ActorModels.Get(companion) is { } other && other.ResourceMagicId == magic)
                {
                    Assert.Equal((byte?)1, other.ResourceRenzokukenTargetBank);
                    boundCompanion = true;
                }
                if (process.Graphics.Callback != observedCallback && process.LastFrameServices is { } frame)
                {
                    observedCallback = process.Graphics.Callback;
                    contacts.AddRange(frame.ReadOrderedReceipts().OfType<NativeBattlePresentationContactReceived>());
                    completions.AddRange(frame.ReadOrderedReceipts().OfType<NativeBattlePresentationCompletionRequested>());
                }
                if (battle.GetNativeRenzokuken(caster.Id) is { } widget)
                {
                    Assert.Equal(magic, widget.MagicId);
                    Assert.Null(widget.FinisherActionId);
                }
                if (boundSource && IsIdle(battle, process))
                {
                    break;
                }
            }
            Assert.True(boundSource && boundTarget && IsIdle(battle, process), $"Renzokuken {magic} did not bind and retire both owners at callback {process.Graphics.Callback}.");
            if (magic is 339 or 340)
            {
                Assert.True(targetSelectedBeforeBinding);
            }
            Assert.Equal(companion is not null, boundCompanion);
            int count = battle.ReadDefinition().NativeRenzokukenResources.Single(resource => resource.MagicId == magic).Timeline.InputThresholds.Length;
            NativeBattlePresentationContactReceived[] triggers = contacts.Where(contact => contact.Renzokuken is not null).ToArray();
            Assert.Equal(Enumerable.Range(1, count), triggers.Select(contact => (int)contact.Renzokuken!.Index));
            Assert.All(triggers, contact =>
            {
                Assert.Equal(source, contact.Renzokuken!.Owner.Actor);
                Assert.Equal(recipient, contact.Packet.Primary.Recipient);
            });
            Assert.Single(completions, receipt => receipt.Callback == 0x47DE70 && receipt.Owner == source);
            Assert.Single(battle.Events.Skip(initialEvent), entry => entry is { Kind: "ActionComplete", ActorId: Squall });
            Assert.Null(battle.Capture().NativeTimedAction);
            Assert.Null(battle.GetNativeRenzokuken(caster.Id));
            Assert.Null(process.TriggerWidget);
            VerifyRestoredModel(source, originalResources.Source);
            VerifyRestoredModel(recipient, originalResources.Target);
            if (companion is not null)
            {
                Assert.Null(process.Graphics.ActorModels.Get(companion).ResourceRenzokukenTargetBank);
            }
            if (magic == 337)
            {
                VerifyDefeatContinuation(world, battle, process, caster, target, initialEvent);
            }
            else
            {
                BattleCombatant next = battle.Combatants.First(IsAvailableEnemy);
                AttackAndDrain(world, battle, process, caster, next);
                Assert.Same(process, battle.Presentation);
            }

            void VerifyRestoredModel(BattleModelOwner owner, int? original)
            {
                NativeBattleGraphicsModel actual = process.Graphics.ActorModels.Get(owner);
                Assert.Null(actual.ResourceMagicId);
                Assert.Null(actual.ResourceRenzokukenTargetBank);
                Assert.Equal(original, actual.ActiveResourceRow100);
            }
        }, formation: formation, targetModel: targetModel);
    }

    [Theory]
    [InlineData(false, -1, true, true)]
    [InlineData(true, 0, false, true)]
    [InlineData(false, 1, false, true)]
    [InlineData(false, 2, false, false)]
    [InlineData(true, 3, false, true)]
    public void Installed_Renzokuken_uses_its_attached_widget_and_retires_every_trigger_once(bool automatic, int finisherIndex, bool verifyApproachAndPoison, bool indicator)
    {
        byte? requiredFinisher = finisherIndex < 0 ? null : checked((byte)finisherIndex);
        RunWorld(automatic, 4, (world, battle, process, caster, target) =>
        {
            BattleModelOwner owner = battle.ReadPresentationModelOwner(caster.Id);
            BattleModelOwner recipient = battle.ReadPresentationModelOwner(target.Id);
            if (verifyApproachAndPoison)
            {
                BattleCombatant attackTarget = battle.Combatants.Where(enemy => IsAvailableEnemy(enemy) && enemy != target).MaxBy(enemy => enemy.CurrentHp)!;
                int crisisHp = caster.CurrentHp;
                caster.CurrentHp = caster.MaximumHp;
                VerifyApproachingAttack(world, battle, process, caster, attackTarget);
                Assert.True(caster.IsAlive);
                caster.CurrentHp = crisisHp;
                caster.NativeStatus0 |= 2;
            }

            int first = battle.Events.Count;
            BattleActionPresentation? mirror = null;
            List<NativeBattlePresentationReceipt> ordered = [];
            HashSet<long> observedFrames = [];
            BattleNativeRenzokukenState? admitted = null;
            NativeBattleActionHeaderSlot? openingHeader = null;
            NativeBattleRenzokukenWidgetStepped? unregisterReplay = null;
            (NativeBattleTriggerWidget Widget, HostedRenzokukenFrame Frame)? closing = null;
            int highestIndex = 0;
            int manualPresses = 0;
            bool earlyPress = false;
            bool drewBeforeWindow = false;
            bool drewOpenWindow = false;
            bool drewSuccess = false;
            bool checkedHidden = false;
            long? finisherCallback = null;
            List<byte> triggerStarts = [];
            NativeVibrationProcessState previousVibration = battle.NativeVibrationProcess!;
            bool replayedContact = false;
            bool approached = false;
            double initialDistance = verifyApproachAndPoison ? DistanceTo(process, owner, recipient) : 0;
            HashSet<BattleModelOwner> livingEnemies = battle.Combatants.Where(IsAvailableEnemy).Select(enemy => battle.ReadPresentationModelOwner(enemy.Id)).ToHashSet();
            NativeBattleUiRandomState? beforeUi = battle.Capture().NativeBattleUiRandom;
            ushort expectedMagic = PrepareSelection(battle, caster, target, requiredFinisher);
            Queue(world, target);
            for (int callback = 0; callback < CallbackBudget; callback++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
                Assert.Same(process, battle.Presentation);
                NativeVibrationProcessState vibration = battle.NativeVibrationProcess!;
                for (int index = 0; index < vibration.Slots.Length; index++)
                {
                    NativeVibrationSlot slot = vibration.Slots[index];
                    if (slot.Generation != previousVibration.Slots[index].Generation)
                    {
                        Assert.Null(finisherCallback);
                        if (slot.Priority == 255)
                        {
                            triggerStarts.Add(slot.A.Bytes[0]);
                        }
                    }
                }
                previousVibration = vibration;
                if (openingHeader is null && process.ActionPackets.ActiveHeader is { } active)
                {
                    NativeBattleActionHeaderSlot header = process.ActionPackets.ReadHeader(active);
                    if (header is { Command: 5 } && header.Source == owner)
                    {
                        openingHeader = header;
                    }
                }
                NativeBattleModelLifecycleServices? frame = process.LastFrameServices;
                if (observedFrames.Add(process.Graphics.Callback) && frame is not null)
                {
                    ordered.AddRange(frame.ReadOrderedReceipts());
                    if (frame.ReadOrderedReceipts().Any(receipt => receipt is NativeBattleRenzokukenFinisherReached))
                    {
                        finisherCallback = process.Graphics.Callback;
                        Assert.Null(battle.NativeRenzokukenGauge);
                    }
                    if (frame.ReadOrderedReceipts().OfType<NativeBattlePresentationContactReceived>().FirstOrDefault(receipt => receipt.Renzokuken is not null) is { } trigger)
                    {
                        if (verifyApproachAndPoison && !replayedContact)
                        {
                            Assert.True(approached && DistanceTo(process, owner, recipient) < initialDistance, "Renzokuken must approach its selected target before its first contact.");
                            AssertRejectedContactReplay(battle, frame, trigger);
                            replayedContact = true;
                        }
                    }
                }
                if (battle.GetNativeRenzokuken(Squall) is { } current)
                {
                    admitted ??= current;
                    mirror ??= Assert.IsType<BattleActionPresentation>(battle.ActiveAction);
                    Assert.Same(mirror, battle.ActiveAction);
                    Assert.Equal(expectedMagic, current.MagicId);
                    Assert.Equal(requiredFinisher, current.FinisherActionId);
                    highestIndex = Math.Max(highestIndex, current.Input.ContactIndex);
                    if (verifyApproachAndPoison && HasDisplacement(process.Graphics.ActorModels.Get(owner)))
                    {
                        approached |= DistanceTo(process, owner, recipient) < initialDistance;
                    }
                    if (process.TriggerWidget is { SourceMagicId: ushort widgetMagic } widget)
                    {
                        Assert.Equal(owner, widget.Actor);
                        Assert.Equal(expectedMagic, widgetMagic);
                        Assert.Equal(widget.Input, current.Input);
                        Assert.Equal(widget.PendingTrigger, current.PendingTrigger);
                        if (widget.Input.Phase is 4 or 6)
                        {
                            int distance = widget.Input.PoseClock + widget.Input.SubframeClock - widget.Block.Timeline.InputThresholds[widget.Input.ContactIndex];
                            bool open = !automatic && widget.Input.TriggerTiming == 0 && distance is >= 15 and <= 27;
                            Assert.Equal(open, battle.NativeRenzokukenTriggerWindowOpen);
                            Assert.Equal(indicator && !automatic, widget.Visible);
                            if (widget.Visible)
                            {
                                BattleNativeRenzokukenGauge gauge = Assert.IsType<BattleNativeRenzokukenGauge>(battle.NativeRenzokukenGauge);
                                Assert.Equal(open, gauge.TriggerWindowOpen);
                                if (open && !drewOpenWindow || !open && distance is >= 7 and < 15 && !drewBeforeWindow || gauge.TriggerFlashRemaining > 0 && !drewSuccess)
                                {
                                    AssertGaugeDraw(battle, gauge);
                                    drewOpenWindow |= open;
                                    drewBeforeWindow |= !open && distance is >= 7 and < 15;
                                    drewSuccess |= gauge.TriggerFlashRemaining > 0;
                                }
                            }
                            else if (!checkedHidden)
                            {
                                Assert.Null(battle.NativeRenzokukenGauge);
                                AssertGaugeDraw(battle, null);
                                checkedHidden = true;
                            }
                            if (verifyApproachAndPoison && !earlyPress && distance is >= 7 and < 15)
                            {
                                Assert.True(battle.CanTriggerNativeRenzokuken);
                                Assert.Equal(0, world.ApplyBattleInput(new(BattleInputKind.GunbladeTrigger)));
                                Assert.True(process.TriggerWidget!.PendingTrigger);
                                earlyPress = true;
                            }
                        }
                        if (verifyApproachAndPoison && widget.ClosingPhase is 10 or 12 && process.ActiveActionToken is long token &&
                            ordered.OfType<NativeBattlePresentationContactReceived>().LastOrDefault(receipt => receipt.Renzokuken is not null)?.Renzokuken is { } hit)
                        {
                            closing = (widget, new(hit.Owner, token, current, battle.Capture().NativeTimedAction!.Contacts));
                        }
                        if (!automatic && battle.NativeRenzokukenTriggerWindowOpen)
                        {
                            Assert.Equal(0, world.ApplyBattleInput(new(BattleInputKind.GunbladeTrigger)));
                            NativeBattleTriggerWidget pressed = Assert.IsType<NativeBattleTriggerWidget>(process.TriggerWidget);
                            Assert.True(pressed.PendingTrigger);
                            Assert.False(battle.NativeRenzokukenTriggerWindowOpen);
                            Assert.Equal(0, world.ApplyBattleInput(new(BattleInputKind.GunbladeTrigger)));
                            Assert.Same(pressed, process.TriggerWidget);
                            manualPresses++;
                        }
                    }
                    else if (process.TriggerWidget is not null)
                    {
                        Assert.False(battle.CanTriggerNativeRenzokuken);
                        Assert.False(battle.NativeRenzokukenBarVisible);
                    }
                    else if (closing is { } last && unregisterReplay is null && process.ActiveActionToken == last.Frame.ActionToken)
                    {
                        NativeBattleTriggerWidget final = ForecastUnregister(last.Widget, process.Graphics.ActorModels.Roster);
                        Assert.Equal(final.Input, current.Input);
                        unregisterReplay = new(last.Frame, final, null, true, 0, 0);
                        Assert.Throws<InvalidDataException>(() => battle.ApplyExpandedHostedRenzokukenWidgetSteps([unregisterReplay], 0));
                        Assert.Same(current, battle.GetNativeRenzokuken(Squall));
                    }
                }
                else if (admitted is not null && battle.ActiveAction is null && process.ActiveActionToken is null)
                {
                    break;
                }
            }
            Assert.NotNull(admitted);
            Assert.NotNull(openingHeader);
            Assert.True(battle.ActiveAction is null && process.ActiveActionToken is null && battle.GetNativeRenzokuken(Squall) is null,
                $"Renzokuken {expectedMagic} finisher {requiredFinisher} did not drain at callback {process.Graphics.Callback}, trigger {highestIndex}.");
            NativeBattlePresentationContactReceived[] triggers = ordered.OfType<NativeBattlePresentationContactReceived>().Where(contact => contact.Renzokuken is not null).ToArray();
            int count = Assert.Single(battle.ReadDefinition().NativeRenzokukenResources, resource => resource.MagicId == expectedMagic).Timeline.InputThresholds.Length;
            Assert.Equal(count, highestIndex);
            Assert.Equal(Enumerable.Range(1, count), triggers.Select(contact => (int)contact.Renzokuken!.Index));
            Assert.All(triggers, contact =>
            {
                Assert.Equal(recipient, contact.Packet.Primary.Recipient);
                Assert.Equal(owner, contact.Renzokuken!.Owner.Actor);
            });
            Assert.Single(triggers.Select(contact => contact.Renzokuken!.Token).Distinct());
            Assert.All(triggers, contact => Assert.Equal(triggers[0].Packet.Occurrence, contact.Packet.Occurrence));
            Assert.Equal((byte)5, openingHeader.Command);
            Assert.Equal((byte)21, openingHeader.Sequence);
            Assert.Equal(requiredFinisher.HasValue ? (ushort)65534 : (ushort)65533, openingHeader.Action);
            Assert.Equal(requiredFinisher.HasValue, finisherCallback.HasValue);
            AssertFinisher(battle, process, ordered, triggers[^1], requiredFinisher, recipient, livingEnemies);
            if (automatic)
            {
                NativeBattleUiRandomState expected = Assert.IsType<NativeBattleUiRandomState>(beforeUi);
                List<byte> expectedStarts = [];
                for (int i = 0; i < count; i++)
                {
                    expected = expected.Draw(out ushort roll);
                    expectedStarts.Add(roll <= 0x2000 ? (byte)64 : (byte)120);
                }
                Assert.Equal(expected, battle.Capture().NativeBattleUiRandom);
                Assert.Equal(expectedStarts, triggerStarts);
            }
            else
            {
                Assert.Equal(beforeUi, battle.Capture().NativeBattleUiRandom);
                Assert.Equal(Enumerable.Repeat((byte)120, manualPresses), triggerStarts);
                Assert.Equal(count - (verifyApproachAndPoison ? 1 : 0), manualPresses);
            }
            Assert.Equal(!automatic, manualPresses > 0);
            Assert.Equal(verifyApproachAndPoison, earlyPress);
            Assert.Equal(!indicator || automatic, checkedHidden);
            Assert.Equal(indicator && !automatic, drewBeforeWindow);
            Assert.Equal(indicator && !automatic, drewOpenWindow);
            Assert.Equal(indicator && !automatic, drewSuccess);
            uint[] expectedCallbacks = verifyApproachAndPoison ? [0x47DE70, 0x47E120] : [0x47DE70];
            Assert.Equal(expectedCallbacks, ordered.OfType<NativeBattlePresentationCompletionRequested>().Where(receipt => receipt.ActorId == Squall).Select(receipt => receipt.Callback));
            if (verifyApproachAndPoison)
            {
                Assert.True(replayedContact);
                Assert.NotNull(unregisterReplay);
                Assert.False(HasDisplacement(process.Graphics.ActorModels.Get(owner)));
                Assert.Equal(initialDistance, DistanceTo(process, owner, recipient));
                Assert.Single(battle.Events.Skip(first), entry => entry is { Kind: "EffectDamage", TargetId: Squall } && entry.Message.Contains("Poison", StringComparison.OrdinalIgnoreCase));
            }
            Assert.Single(battle.Events.Skip(first), entry => entry.Kind == "ActionComplete" && entry.ActorId == Squall);
            Assert.Null(battle.Capture().NativeTimedAction);
            Assert.Null(process.TriggerWidget);
            Assert.False(caster.IsBusy);

            if (battle.Combatants.FirstOrDefault(IsAvailableEnemy) is { } survivor)
            {
                caster.Atb = BattleSession.AtbMaximum;
                int start = battle.Events.Count;
                world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: Squall, TargetId: survivor.Id));
                if (unregisterReplay is not null)
                {
                    Assert.Throws<InvalidDataException>(() => battle.ApplyExpandedHostedRenzokukenWidgetSteps([unregisterReplay], 0));
                }
                for (int frame = 0; frame < CallbackBudget && !battle.Events.Skip(start).Any(entry => entry is { Kind: "ActionComplete", ActorId: Squall }); frame++)
                {
                    world.ApplyBattleInput(new(BattleInputKind.Tick));
                }
                Assert.Single(battle.Events.Skip(start), entry => entry is { Kind: "ActionComplete", ActorId: Squall });
                Assert.Same(process, battle.Presentation);
            }
            else
            {
                for (int frame = 0; frame < CallbackBudget && battle.Outcome == BattleOutcome.Active; frame++)
                {
                    world.ApplyBattleInput(new(BattleInputKind.Tick));
                }
                Assert.Equal(BattleOutcome.Victory, battle.Outcome);
            }
        }, requiredFinisher, indicator: indicator);
    }

    [Fact]
    public void Initial_Renzokuken_resource_failure_preserves_live_admission()
    {
        RunWorld(false, 4, (world, battle, process, caster, target) =>
        {
            _ = PrepareSelection(battle, caster);
            Queue(world, target);
            BattleAttackCommand head = Assert.Single(battle.QueuedActions);
            BattleSnapshot before = battle.Capture();
            NativeBattleActionPacketsState packets = process.ActionPackets;
            NativeBattleDescriptorState descriptors = process.Graphics.Descriptors;
            int[] hp = battle.Combatants.Select(actor => actor.CurrentHp).ToArray();
            BattleEvent[] committed = battle.Events.ToArray();
            List<BattleEvent> observations = [];
            List<BattleDiagnosticResolution> resolutions = [];
            battle.DiagnosticEventPublished += observations.Add;
            battle.DiagnosticResolution += resolutions.Add;
            const string reason = "Installed Renzokuken resource could not be opened.";
            battle.AttachNativeEffectResourceResolver(_ => throw new InvalidDataException(reason));

            InvalidDataException failure = Assert.Throws<InvalidDataException>(() => world.ApplyBattleInput(new(BattleInputKind.Tick)));

            Assert.Equal(reason, failure.Message);
            Assert.Same(head, Assert.Single(battle.QueuedActions));
            Assert.True(caster.IsBusy);
            Assert.Null(battle.ActiveAction);
            Assert.Null(battle.GetNativeRenzokuken(Squall));
            Assert.Null(battle.Capture().NativeTimedAction);
            Assert.Equal(before.Random, battle.Capture().Random);
            Assert.Equal(hp, battle.Combatants.Select(actor => actor.CurrentHp));
            Assert.Same(descriptors, process.Graphics.Descriptors);
            Assert.Same(packets, process.ActionPackets);
            Assert.Null(process.ActiveActionToken);
            Assert.Empty(observations);
            Assert.Empty(resolutions);
            Assert.Equal(committed.Length, battle.Events.Count);
            for (int index = 0; index < committed.Length; index++)
            {
                Assert.Same(committed[index], battle.Events[index]);
            }
        });
    }

    private static byte PrepareSelection(BattleSession battle, BattleCombatant caster)
    {
        caster.Atb = BattleSession.AtbMaximum;
        byte crisis = battle.RefreshNativeLimit(Squall);
        Assert.InRange(crisis, 1, 4);
        caster.CurrentHp = caster.MaximumHp;
        return crisis;
    }

    private static ushort PrepareSelection(BattleSession battle, BattleCombatant caster, BattleCombatant target, byte? requiredFinisher, ushort? requiredMagic = null)
    {
        caster.Atb = BattleSession.AtbMaximum;
        for (int attempt = 0; attempt < CrisisSelectionBudget; attempt++)
        {
            byte crisis = battle.RefreshNativeLimit(Squall);
            if (crisis == 0)
            {
                continue;
            }
            NativeBattleRandomState random = Assert.IsType<NativeBattleRandomState>(battle.Capture().Random);
            NativeBattleRandomState forecast = random.Draw(out byte magic).Draw(out byte gate);
            byte? finisher = null;
            if (NativeBattleRenzokukenRules.HasFinisher(crisis, gate))
            {
                _ = forecast.Draw(out byte selection);
                finisher = NativeBattleRenzokukenRules.Finisher(caster.NativePlayerStatRules!.WeaponRecord[2], selection);
            }
            ushort selected = target.NativeRenzokukenMagicIds[crisis + magic % 2 + 1];
            if (finisher == requiredFinisher && (requiredMagic is null || selected == requiredMagic))
            {
                caster.CurrentHp = caster.MaximumHp;
                return selected;
            }
        }
        throw new InvalidDataException($"The installed weapon {caster.WeaponId} did not select resource {requiredMagic?.ToString() ?? "any"} with finisher {requiredFinisher?.ToString() ?? "none"} within {CrisisSelectionBudget} native Limit selections.");
    }

    private static void AssertGaugeDraw(BattleSession battle, BattleNativeRenzokukenGauge? gauge)
    {
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { });
        hud.GunbladeBindingHint = "R2";
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        BattleUiTests.TestCanvas canvas = new();
        UiTheme theme = new();
        view.Draw(canvas, theme);

        UiColor track = new(12, 16, 24, 220);
        if (gauge is null)
        {
            Assert.DoesNotContain(canvas.Fills, fill => fill.Color == track);
            Assert.DoesNotContain(canvas.TextDraws, draw => draw.Text.Contains("Trigger", StringComparison.Ordinal));
            return;
        }

        Assert.Equal(new UiRect(45, 546, 870, 66), Assert.Single(canvas.Fills, fill => fill.Color == track).Bounds);
        Assert.Contains(new UiRect(45, 546, 870, 66), canvas.Clips);
        Assert.Equal(0, canvas.ClipDepth);
        UiColor cue = gauge.TriggerWindowOpen ? new UiColor(255, 235, 140) : theme.Muted;
        Assert.Contains(canvas.Fills, fill => fill.Bounds == new UiRect(132, 546, 5, 66) && fill.Color == cue);
        Assert.Equal(gauge.TriggerWindowOpen, canvas.TextDraws.Any(draw => draw.Text.Contains("Trigger", StringComparison.Ordinal)));
        foreach (BattleNativeRenzokukenGaugeBar bar in gauge.Bars)
        {
            Assert.Contains(canvas.Fills, fill => fill.Bounds == new UiRect(3 * bar.X, 546, 192, 66));
        }
        if (gauge.TriggerFlashRemaining > 0)
        {
            Assert.Contains(canvas.Fills, fill => fill.Bounds == new UiRect(132, 546, 156, 66) && fill.Color == new UiColor(245, 220, 95, (byte)(7 * gauge.TriggerFlashRemaining)));
        }
    }

    private static void AssertFinisher(BattleSession battle, BattlePresentationProcess process, List<NativeBattlePresentationReceipt> ordered,
        NativeBattlePresentationContactReceived lastTrigger, byte? expectedFinisher, BattleModelOwner target, HashSet<BattleModelOwner> livingEnemies)
    {
        NativeBattleRenzokukenFinisherReached[] reached = ordered.OfType<NativeBattleRenzokukenFinisherReached>().ToArray();
        if (expectedFinisher is not byte index)
        {
            Assert.Empty(reached);
            return;
        }
        NativeBattleRenzokukenFinisherReached formula = Assert.Single(reached);
        Assert.Same(lastTrigger.Renzokuken!.Owner, formula.EventOwner);
        Assert.Equal(index == 3 ? 0x48F350u : 0x48F3F0u, formula.EventOwner.FinisherCallback);
        Assert.True(ordered.IndexOf(lastTrigger) < ordered.IndexOf(formula));
        NativeBattleActionHeaderSlot header = process.ActionPackets.ReadHeader(formula.Header);
        Assert.Equal((byte)250, header.Command);
        Assert.Equal(ushort.MaxValue, header.Action);
        Assert.Equal((ushort)index, header.Data!.Argument);
        BattleNativeAction native = Assert.Single(battle.ReadDefinition().NativeActions, action => action.Command == 249 && action.ActionId == index);
        Assert.Equal(native.MagicId, header.Effect);
        bool group = (native.TargetFlags!.Value & 0x10) == 0;
        Assert.Equal(index is 1 or 2, group);
        NativeBattleContactPacket[] expected = process.ActionPackets.ReadHeaderContacts(formula.Header).ToArray();
        Assert.Equal(native.HitCount * (group ? livingEnemies.Count : 1), expected.Length);
        Assert.True(expected.Select(packet => packet.Primary.Recipient).ToHashSet().SetEquals(group ? livingEnemies : [target]));
        NativeBattlePresentationContactReceived[] delivered = ordered.Skip(ordered.IndexOf(formula) + 1).OfType<NativeBattlePresentationContactReceived>()
            .Where(receipt => receipt.Renzokuken is null && expected.Any(packet => packet.Occurrence == receipt.Packet.Occurrence)).ToArray();
        Assert.Equal(expected.Length, delivered.Length);
        Assert.Equal(expected.Length, delivered.Select(receipt => receipt.Packet.Occurrence).Distinct().Count());
        Assert.All(delivered, receipt => Assert.Equal(expected.Single(packet => packet.Occurrence == receipt.Packet.Occurrence).Primary.Recipient, receipt.Packet.Primary.Recipient));
    }

    private static void VerifyApproachingAttack(GameWorld world, BattleSession battle, BattlePresentationProcess process, BattleCombatant caster, BattleCombatant target)
    {
        BattleModelOwner source = battle.ReadPresentationModelOwner(caster.Id);
        BattleModelOwner recipient = battle.ReadPresentationModelOwner(target.Id);
        caster.Atb = BattleSession.AtbMaximum;
        double before = DistanceTo(process, source, recipient);
        int begin = battle.Events.Count;
        bool reached = false;
        bool approaching = false;
        world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: caster.Id, TargetId: target.Id));
        for (int frame = 0; frame < CallbackBudget; frame++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
            NativeBattleGraphicsModel model = process.Graphics.ActorModels.Get(source);
            double distance = DistanceTo(process, source, recipient);
            if (HasDisplacement(model) && distance < before)
            {
                approaching = true;
            }
            if (!reached && process.LastFrameServices?.ReadOrderedReceipts().OfType<NativeBattlePresentationContactReceived>().Any(contact => contact.Packet.Primary.Recipient == recipient) == true)
            {
                Assert.True(approaching && distance < before, "The physical Attack must approach its selected target at impact.");
                reached = true;
            }
            if (battle.Events.Skip(begin).Any(entry => entry is { Kind: "ActionComplete", ActorId: Squall }) && IsIdle(battle, process) && !caster.IsBusy && !HasDisplacement(model) && distance == before)
            {
                Assert.True(reached);
                Assert.Same(process, battle.Presentation);
                return;
            }
        }
        Assert.Fail("The preceding installed physical Attack did not return through its original displacement sequence.");
    }

    private static bool HasDisplacement(NativeBattleGraphicsModel model)
    {
        return model.SequenceState is { Header36: not 0 } or { Header38: not 0 } or { Header40: not 0 };
    }

    private static double DistanceTo(BattlePresentationProcess process, BattleModelOwner source, BattleModelOwner recipient)
    {
        NativeBattleActionMatrix matrix = Assert.IsType<NativeBattleActionMatrix>(process.Graphics.ActorModels.Get(source).GeometryWorldMatrix);
        NativeBattleVector destination = process.Graphics.ActorModels.Get(recipient).Transform!.Position28;
        return Math.Pow(matrix.X - destination.X, 2) + Math.Pow(matrix.Z - destination.Z, 2);
    }

    private static NativeBattleTriggerWidget ForecastUnregister(NativeBattleTriggerWidget widget, BattleModelRoster roster)
    {
        // The last visible closing phases no longer consume input time or RNG.
        for (int tick = 0; tick < 28; tick++)
        {
            NativeBattleTriggerWidgetStep step = NativeBattleTriggerWidgetRules.Advance(widget, frame33: (tick & 3) == 0, automatic: false, random: null, roster);
            if (step.Unregistered)
            {
                return step.Widget;
            }
            widget = step.Widget;
        }
        throw new InvalidDataException("The original closing widget did not reach unregister.");
    }

    private static void AssertRejectedContactReplay(BattleSession battle, NativeBattleModelLifecycleServices actual, NativeBattlePresentationContactReceived trigger)
    {
        int before = battle.Events.Count;
        NativeBattleRandomState? random = battle.Capture().Random;
        NativeBattleModelLifecycleServices replay = new(actual.Facts);
        replay.EmitContact(trigger.Packet, trigger.Renzokuken);
        MethodInfo callback = typeof(BattleSession).GetMethod("ApplyExpandedHostedFrameReceipts", BindingFlags.Instance | BindingFlags.NonPublic)!;
        TargetInvocationException rejection = Assert.Throws<TargetInvocationException>(() => callback.Invoke(battle, [replay, trigger.Renzokuken!.Token]));
        Assert.True(rejection.InnerException is InvalidDataException or NotSupportedException);
        Assert.Equal(before, battle.Events.Count);
        Assert.Equal(random, battle.Capture().Random);
    }

    private static void Queue(GameWorld world, BattleCombatant target)
    {
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: Squall, TargetId: target.Id, Ability: BattleAbility.LimitBreak, ActionId: 5 << 16));
    }

    private static bool IsAvailableEnemy(BattleCombatant actor) => actor is { IsPlayer: false, IsActive: true, IsAlive: true, Untargetable: false };

    private static bool IsIdle(BattleSession battle, BattlePresentationProcess process)
    {
        return battle.ActiveAction is null && battle.QueuedActions.Count == 0 && process.ActiveActionToken is null && process.IsControlPrefixRetired;
    }

    private static void VerifyDefeatContinuation(GameWorld world, BattleSession battle, BattlePresentationProcess process, BattleCombatant caster, BattleCombatant attacker, int initialEvent)
    {
        Assert.Equal("native-allocation-10", attacker.Id);
        BattleEvent damage = Assert.Single(battle.Events.Skip(initialEvent), entry => entry.Kind == "Damage" && entry.ActorId == attacker.Id && entry.TargetId == caster.Id);
        Assert.True(damage.Amount > 0);
        Assert.Single(battle.Events.Skip(initialEvent), entry => entry.Kind == "Defeated" && entry.ActorId == attacker.Id && entry.TargetId == caster.Id);
        Assert.Equal(0, caster.CurrentHp);
        Assert.False(caster.IsAlive);

        bool sawFade = false;
        for (int callback = 0; callback < CallbackBudget && world.Battle is not null; callback++)
        {
            Assert.Same(process, battle.Presentation);
            sawFade |= process.Graphics.NativeOutcome?.FadeDurationB0C is > 0 and < 255;
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(sawFade);
        Assert.Equal(BattleOutcome.Defeat, battle.Outcome);
        Assert.Equal((byte)1, process.Graphics.NativeOutcome?.ResultByte6E7);
        Assert.Equal((byte)0, process.Graphics.NativeOutcome?.FadeDurationB0C);
        Assert.Single(battle.Events.Skip(initialEvent), entry => entry.Kind == "Outcome");
        Assert.Null(world.Battle);
        Assert.Equal(75, world.Field?.Id);
        BattleRewardSummary rewards = Assert.IsType<BattleRewardSummary>(world.LastBattleRewards);
        Assert.Empty(rewards.CharacterExperience);
        Assert.Empty(rewards.GuardianForceExperience);
        Assert.Empty(rewards.GuardianForceAbilityPoints);
        Assert.Empty(rewards.Items);
        Assert.Empty(rewards.Cards);
    }

    private static void AttackAndDrain(GameWorld world, BattleSession battle, BattlePresentationProcess process, BattleCombatant caster, BattleCombatant target)
    {
        caster.Atb = BattleSession.AtbMaximum;
        int first = battle.Events.Count;
        world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: caster.Id, TargetId: target.Id));
        for (int callback = 0; callback < CallbackBudget && !IsIdle(battle, process); callback++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(IsIdle(battle, process));
        Assert.Single(battle.Events.Skip(first), entry => entry is { Kind: "ActionComplete", ActorId: Squall });
    }

    private static BattleCombatant SelectSpecialTarget(GameWorld world, BattleSession battle, BattlePresentationProcess process, BattleCombatant caster, ushort formation, int targetModel)
    {
        if (formation == 63)
        {
            BattleCombatant carrier = Assert.Single(battle.Combatants, actor => IsAvailableEnemy(actor) && actor.ModelId == 68);
            carrier.CurrentHp = 1;
            AttackAndDrain(world, battle, process, caster, carrier);
        }
        else if (formation == 813)
        {
            HashSet<string> defeated = [];
            for (int allocation = 0; allocation < 10; allocation++)
            {
                BattleCombatant current = Assert.Single(battle.Combatants, actor => IsAvailableEnemy(actor) && actor.ModelId != targetModel &&
                    process.ActionPackets.ModelAliases.TryEncodeExact(battle.ReadPresentationModelOwner(actor.Id), out _));
                Assert.True(defeated.Add(current.Id));
                current.CurrentHp = 1;
                AttackAndDrain(world, battle, process, caster, current);
                Assert.False(current.IsAlive);
            }
        }
        return Assert.Single(battle.Combatants, actor => IsAvailableEnemy(actor) && actor.ModelId == targetModel &&
            process.ActionPackets.ModelAliases.TryEncodeExact(battle.ReadPresentationModelOwner(actor.Id), out _));
    }

    private static void RunWorld(bool automatic, byte seed, Action<GameWorld, BattleSession, BattlePresentationProcess, BattleCombatant, BattleCombatant> run, byte? finisher = null,
        ushort formation = ExpandedBattleInstalledEntry.Formation, int? targetModel = null, bool startInCrisis = true, bool indicator = true, GameResourceHost? resources = null)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory, resources: resources?.Resources, modelOverrides: resources);
        using BattleAssets assets = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()) with { GlobalRandom = new(917) });
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        GameWorld world = new(session, directory, sharedAssets: game);
        try
        {
            byte[] selectedRows = [1, 2, 3, 0];
            ExpandedBattleInstalledEntry.Prepare(world, session, current =>
            {
                NativeCharacterVitals vitals = (current.State.CharacterVitals! with { CombatParty = selectedRows[..3] }).WithGuestBattleRecords().Rest();
                NativeCharacterVital[] records = vitals.Records.ToArray();
                foreach (int ally in new[] { 1, 2, 3 })
                {
                    NativeCharacterVital record = records[ally];
                    records[ally] = record with { MemberFlags = (ushort)(record.MemberFlags | 1), HitPoints = startInCrisis ? new(0, 0) : record.HitPoints, Status = startInCrisis ? (ushort)1 : (ushort)0 };
                }
                records[0] = records[0] with { MemberFlags = (ushort)(records[0].MemberFlags | 1), HitPoints = startInCrisis ? new(1, 1) : records[0].HitPoints, Status = 0 };
                if (finisher is byte selected)
                {
                    NativeCharacterVital squall = records[0];
                    records[0] = assets.WeaponDefinitions.Where(candidate => candidate.CharacterId == 0).Select(candidate => squall with { Weapon = checked((byte)candidate.Id) })
                        .First(candidate =>
                        {
                            records[0] = candidate;
                            return (assets.ReadPlayerNativeStatRules(vitals with { Records = records }, 0).WeaponRecord[2] & (1 << selected)) != 0;
                        });
                }
                NativeCharacterVitals party = (vitals with { Records = records }).WithBattleParty(selectedRows, 4);
                current.SetCharacterVitals(startInCrisis ? party : party.Rest());
                NativeLimitProgress limits = current.State.LimitProgress!;
                ushort options = Assert.IsType<ushort>(limits.Options978);
                current.SetLimitProgress(limits with { Options978 = (ushort)((options & ~0x8001) | (automatic ? 1 : 0) | (indicator ? 0 : 0x8000)) });
            }, formation: formation, additionalEnemies: targetModel is null ? 4 : 1);
            world.ConfigureGameplayPreferences(session.State.GameplayPreferences with { LimitOncePerTurn = false });
            world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: seed));
            BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
            BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
            for (int frame = 0; frame < CallbackBudget && (!process.EntryReady || process.ActiveActionToken is not null || battle.ActiveAction is not null || battle.QueuedActions.Count != 0 || !startInCrisis && battle.ObserveDiagnosticDrainBlockers().Count != 0); frame++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
            }
            Assert.True(process.EntryReady);
            Assert.Null(battle.ActiveAction);
            Assert.Empty(battle.QueuedActions);
            if (!startInCrisis)
            {
                Assert.Empty(battle.ObserveDiagnosticDrainBlockers());
            }
            BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.Id == Squall);
            Assert.False(process.ActionPackets.ModelAliases.TryEncodeExact(battle.ReadPresentationModelOwner(caster.Id), out _));
            BattleCombatant target;
            if (targetModel is int model)
            {
                caster.CurrentHp = caster.MaximumHp;
                target = SelectSpecialTarget(world, battle, process, caster, formation, model);
                if (startInCrisis)
                {
                    caster.CurrentHp = 1;
                }
            }
            else
            {
                target = battle.Combatants.Last(actor => IsAvailableEnemy(actor) && actor.Slot is { Position: >= 4 });
                Assert.False(process.ActionPackets.ModelAliases.TryEncodeExact(battle.ReadPresentationModelOwner(target.Id), out _));
            }
            run(world, battle, process, caster, target);
        }
        catch (Exception failure)
        {
            try
            {
                world.Dispose();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(failure, cleanup);
            }
            throw;
        }
        world.Dispose();
    }
}
