using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverEnemyDrawTests
{
    [Fact]
    public void Authored_guardian_draw_is_stock_only_and_survives_capture_and_escape()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7) && Directory.Exists(ff8), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using GameAssets game = new(ff8!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 303);
        const short guardHound = 17;
        const int guardian = 2;
        const byte selection = 64 + guardian;
        const byte fire = 1;
        short soldier = Assert.Single(formation.EnemyRewards, enemy => enemy.EnemyId >= 0 && enemy.EnemyId != guardHound).EnemyId;
        string authoring = $$"""
            {
                "schemaVersion": 1,
                "documentId": "test.guardian-draw",
                "enemies": [
                    { "enemyId": {{guardHound}}, "drawTiers": [{ "minimumDelta": 0, "slots": [{ "magicId": {{selection}}, "resistance": 0 }, { "magicId": {{fire}}, "resistance": 0 }] }] },
                    { "enemyId": {{soldier}}, "drawTiers": [{ "minimumDelta": 0, "slots": [{ "magicId": {{selection}}, "resistance": 0 }] }] }
                ]
            }
            """;
        Ff7EnemyExtensionCatalog catalog = new([Ff7EnemyExtensionDocument.Parse(authoring)]);
        original.SetFullCombatEnabled(true);
        original.ConfigureEnemyExtensions(catalog, enabled: true);
        original.Host.StartEncounter(new(original.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(303)), 0);
        Ff7BattleSession host = Assert.IsType<Ff7BattleSession>(original.Battle);
        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        NativeCharacterVitals origin = installed.DeepCopy();
        int row = origin.FindPhysicalRow(0);
        int drawCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)6) + 20;
        origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)drawCommand } };
        NativeGuardianForceVital unacquired = origin.GuardianForces[guardian];
        origin.GuardianForces[guardian] = unacquired with { Flags = (byte)(unacquired.Flags & ~1), HitPoints = 7 };
        GameplaySaveComponentDocument baseline = GameplaySaveSessionLoaderTests.Document(game, world: false);
        GameplaySaveComponentDocument document = baseline with { Characters = GameplaySaveCharacters.Capture(origin) };
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff7 = original.Capture(), Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, MixedCombat = new(0) };
        using CrossoverMixedBattle mixed = new(ff8!, source, host);
        BindGeometry(mixed);
        for (int tick = 0; tick < 1000 && host.ReadyPlayer != 0; tick++)
        {
            host.Advance();
        }
        Assert.Equal(0, host.ReadyPlayer);
        int donor = Assert.Single(host.Actors, actor => actor.Actor.Slot >= 4 && actor.Identity == guardHound).Actor.Slot;
        int other = Assert.Single(host.Actors, actor => actor.Actor.Slot >= 4 && actor.Identity == soldier).Actor.Slot;
        ushort ability = CrossoverGuestHostActions.DrawStockAbility(selection);
        var choices = host.Commands(0).Where(option => option.Category == "Draw").ToArray();
        Ff7BattleCommandOption stock = Assert.Single(choices, option => option.Argument == ability);
        Assert.Null(stock.UnsupportedReason);
        Assert.Equal((ushort)((1 << donor) | (1 << other)), stock.ValidTargets);
        Assert.Equal(selection, CrossoverGuestHostActions.DrawMagic(stock.Argument));
        Assert.Equal(1, mixed.Actions.DrawSourceScore(donor, selection, cast: false));
        Assert.Equal(0, mixed.Actions.DrawSourceScore(donor, selection, cast: true));
        Assert.Equal(CrossoverGuestHostActions.DrawCastAbility(donor, fire), Assert.Single(choices, option => CrossoverGuestHostActions.IsDrawCast(option.Argument)).Argument);
        Assert.True(host.SubmitGuestMagic(0, donor, ability));
        for (int tick = 0; tick < 1000 && mixed.Actions.Invocation is null && host.GuestAbilityFailure is null; tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.Null(host.GuestAbilityFailure);
        CrossoverGuestFireHostState active = Assert.IsType<CrossoverGuestFireHostState>(mixed.Actions.ActiveAbility);
        Assert.Equal(new BattleNativePresentationInvocation(6, selection, game.ReadNativeBattleCommandSequences()[10]), active.Presentation.Action!.ReadPresentationInvocation());
        CrossoverGuestGuardianProgress progress = Assert.IsType<CrossoverGuestGuardianProgress>(mixed.Actions.Capture().GuardianProgress);
        Assert.Equal(new CrossoverGuestDrawnGuardian(guardian, row, formation.FormationId, donor), Assert.Single(progress.Drawn));
        Assert.Empty(mixed.Actions.Capture().CommittedSpells!.Value);
        Assert.Equal(0, mixed.Actions.DrawSourceScore(other, selection, cast: false));
        Assert.Null(mixed.Actions.ReadAbility(Ff7BattleCommand.Magic, ability));
        for (int tick = 0; tick < 1000 && mixed.Actions.Invocation is not null; tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.Null(mixed.Actions.Invocation);

        CombinedSessionSave checkpoint = source with { Ff7 = original.Capture(), MixedBattlePayload = mixed.Capture() };
        using Ff7Session copied = Ff7Session.Restore(installation, checkpoint.Ff7!);
        Ff7BattleSession fork = Assert.IsType<Ff7BattleSession>(copied.Battle);
        using CrossoverMixedBattle resumed = new(ff8!, checkpoint, fork);
        BindGeometry(resumed);
        Assert.Equal(progress.Drawn.ToArray(), resumed.Actions.Capture().GuardianProgress!.Drawn.ToArray());
        Assert.Null(resumed.Actions.ReadAbility(Ff7BattleCommand.Magic, ability));
        for (int tick = 0; tick < 6000 && !fork.ResultReady; tick++)
        {
            copied.AdvanceTick(advanceClock: false, escapeBattleHeld: true);
        }
        Assert.Equal(Ff7BattleOutcome.Escaped, fork.Outcome);
        Assert.True(fork.ResultReady);
        CrossoverBattleVitalsSettlementResult settled = resumed.Settle(checkpoint with { Ff7 = copied.Capture() }, installation);
        GameplaySaveComponentDocument resulting = CrossoverSaveAdapter.ReadFf8(settled.Save);
        NativeCharacterVitals final = resulting.RestoreCharacterVitals(installed);
        Assert.Equal((byte)(origin.GuardianForces[guardian].Flags | 1), final.GuardianForces[guardian].Flags);
        Assert.Equal((ushort)7, final.GuardianForces[guardian].HitPoints);
        Assert.Equal(document.Economy.Gil, resulting.Economy.Gil);
        Assert.Equal(original.Progress.Gil, settled.Save.Ff7!.Progress.Gil);
        Assert.Equal(original.Progress.Inventory, settled.Save.Ff7.Progress.Inventory);
        Assert.Same(settled.Save, CrossoverBattleVitalsSettlement.PrepareResult(settled.Save, installation, game).Save);

        void BindGeometry(CrossoverMixedBattle battle)
        {
            Ff7BattleRenderer renderer = new(archive, formation.LocationId);
            MethodInfo readVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
            battle.BindForeignGeometry(slot => renderer.CaptureActorGeometry((Ff7BattleActorVisual)readVisual.Invoke(null, [battle.Host, battle.Host.Actors.Single(actor => actor.Actor.Slot == slot)])!));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Queued_guest_Draw_keeps_the_source_package_rules_after_the_package_changes(bool cast, bool smart)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7) && Directory.Exists(ff8), "Select both original game installations.");
        DirectoryInfo temp = Directory.CreateTempSubdirectory("mixed-draw-rules-");
        try
        {
            string mods = Path.Combine(temp.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "Draw fixture");
            string gameplay = Path.Combine(package, "gameplay");
            Directory.CreateDirectory(gameplay);
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"mixed-draw-fixture","name":"Mixed Draw fixture","package":"Fixtures","description":{"en":"Test source Draw rules."}}""");
            string rules = Path.Combine(gameplay, "battle-draw.json");
            string tuning = Path.Combine(gameplay, "rules.json");
            File.WriteAllText(rules, """{"schemaVersion":1,"quantity":{"numerator":1,"divisor":1,"maximum":14,"subtractSlotResistance":false,"assignedGuardianForce":0,"assignedGuardianForceBonus":100},"cast":{"randomMask":0,"randomBias":36,"divisor":12}}""");
            File.WriteAllText(tuning, """{"schemaVersion":1,"tuning":[{"setting":"DrawBonus","value":3}]}""");
            using GameResourceHost resources = new(ff8!, Path.Combine(temp.FullName, "Application"), watch: false, modsDirectory: mods);
            Assert.Equal(14, resources.GameplayPolicy.DrawPolicy?.Quantity?.Maximum);
            Assert.Equal(3, resources.GameplayPolicy.Apply(new()).DrawBonus);

            Ff7Installation installation = Ff7Installation.Discover(ff7!);
            using Ff7Session original = Ff7Session.NewGame(installation);
            using GameAssets game = new(ff8!);
            using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
            SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 303);
            const byte fire = 1;
            const short guardHound = 17;
            List<Ff7EnemyExtensionDelta> enemies = [new() { EnemyId = guardHound, DrawTiers = [new(0, [new(fire, 100)])] }];
            if (smart)
            {
                short soldier = Assert.Single(formation.EnemyRewards, enemy => enemy.EnemyId >= 0 && enemy.EnemyId != guardHound).EnemyId;
                enemies.Add(new() { EnemyId = soldier, Growth = new() { ["hp"] = [1_000_000, 20_000_000, 0, 0] } });
            }
            Ff7EnemyExtensionCatalog catalog = new([new(1, "test.draw", enemies.ToArray())]);
            original.SetFullCombatEnabled(true);
            original.ConfigureEnemyExtensions(catalog, enabled: true, partyLevels: smart ? () => [30] : null);
            original.Host.StartEncounter(new(original.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(303)), 0);
            Ff7BattleSession host = Assert.IsType<Ff7BattleSession>(original.Battle);
            NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
            int row = origin.FindPhysicalRow(0);
            int drawCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)6) + 20;
            origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)drawCommand, GuardianForces = 1 } };
            if (smart)
            {
                origin.MagicSystem.AttackModes[row] = MagicAttackMode.SmartMagic;
            }
            GameplaySaveComponentDocument baseline = GameplaySaveSessionLoaderTests.Document(game, world: false);
            GameplaySaveProgression progression = baseline.Progression!;
            GameplaySaveComponentDocument document = baseline with
            {
                Characters = GameplaySaveCharacters.Capture(origin),
                Progression = progression with
                {
                    Collections = progression.Collections with { KnownMagic = [1u, 0u] },
                    Rules = progression.Rules with { Preferences = new() { DrawOncePerSpell = smart, Tuning = new() { DrawBonus = 2 } } }
                }
            };
            using MemoryStream payload = new();
            GameplaySaveCodec.Write(payload, document);
            Ff7SessionSave hostSave = original.Capture();
            CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff7 = hostSave, Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, MixedCombat = new(0) };
            using CrossoverMixedBattle mixed = new(ff8!, source, host, applyGameplayTuning: resources.GameplayPolicy.Apply, originModelOverrides: resources);
            BindGeometry(mixed);
            for (int tick = 0; tick < 1000 && host.ReadyPlayer != 0; tick++)
            {
                host.Advance();
            }
            Assert.Equal(0, host.ReadyPlayer);
            int donor = Assert.Single(host.Actors, actor => actor.Actor.Slot >= 4 && actor.Identity == guardHound).Actor.Slot;
            int recipient = smart ? Assert.Single(host.Actors, actor => actor.Actor.Slot >= 4 && actor.Actor.Slot != donor).Actor.Slot : donor;
            ushort ability = cast ? CrossoverGuestHostActions.DrawCastAbility(donor, fire) : CrossoverGuestHostActions.DrawStockAbility(fire);
            if (smart)
            {
                Assert.Equal(0, mixed.Actions.WorkingStock.GetMagicCount(row, fire));
                string random = JsonSerializer.Serialize(host.Capture().Random);
                BattleSmartAttackPreview preview = mixed.Actions.PreviewSmartAttack(recipient);
                BattleSmartAttackPreview physical = mixed.Actions.PreviewSmartAttack(recipient, forcePhysical: true);
                Assert.True(preview.Ability == BattleAbility.Draw, $"Smart chose {preview.Name} ({preview.ExpectedDamage:N1}, {preview.KillProbability:P0}); physical deals {physical.ExpectedDamage:N1}, {physical.KillProbability:P0} KO. Draw targeting: {mixed.Actions.AbilityTargetUnsupportedReason(ability, recipient)}");
                Assert.Equal(fire, preview.ActionId);
                Assert.Equal(donor, preview.DrawSourceIndex);
                Assert.Equal(recipient, preview.TargetIndex);
                Assert.Equal(1, preview.CastCount);
                Assert.Equal(BattleAbility.Attack, physical.Ability);
                Assert.Equal(preview, mixed.Actions.PreviewSmartAttack(recipient));
                Assert.Equal(random, JsonSerializer.Serialize(host.Capture().Random));
                Assert.True(mixed.Actions.SubmitSmartAttack(preview));
            }
            else
            {
                Assert.True(host.SubmitGuestMagic(0, recipient, ability));
            }
            Assert.Null(mixed.Actions.Invocation);
            Ff7SessionSave queued = original.Capture();
            byte[] mixedPayload = mixed.Capture();
            CrossoverMixedBattleSnapshot saved = JsonSerializer.Deserialize<CrossoverMixedBattleSnapshot>(mixedPayload)!;
            Assert.Equal(new CrossoverGuestDrawPolicy(resources.GameplayPolicy.DrawPolicy, 3), saved.Actions!.DrawPolicy);

            File.WriteAllText(rules, """{"schemaVersion":1,"quantity":{"numerator":1,"divisor":5,"maximum":1,"subtractSlotResistance":true},"cast":{"randomMask":0,"randomBias":1,"divisor":12}}""");
            File.WriteAllText(tuning, """{"schemaVersion":1,"tuning":[{"setting":"DrawBonus","value":6}]}""");
            using GameResourceHost changedResources = new(ff8!, Path.Combine(temp.FullName, "Replacement"), watch: false, modsDirectory: mods);
            Assert.Equal(1, changedResources.GameplayPolicy.DrawPolicy?.Quantity?.Maximum);
            Assert.Equal(6, changedResources.GameplayPolicy.Apply(new()).DrawBonus);
            using Ff7Session reopened = Ff7Session.Restore(installation, queued);
            Ff7BattleSession coldHost = Assert.IsType<Ff7BattleSession>(reopened.Battle);
            CombinedSessionSave pending = source with { Ff7 = queued, MixedBattlePayload = mixedPayload };
            using CrossoverMixedBattle cold = new(ff8!, pending, coldHost, applyGameplayTuning: changedResources.GameplayPolicy.Apply, originModelOverrides: changedResources);
            BindGeometry(cold);
            Assert.Equal(saved.Actions.DrawPolicy, cold.Actions.Capture().DrawPolicy);
            using Ff7Session reopenedLegacy = Ff7Session.Restore(installation, queued);
            Ff7BattleSession legacyHost = Assert.IsType<Ff7BattleSession>(reopenedLegacy.Battle);
            byte[] legacyPayload = JsonSerializer.SerializeToUtf8Bytes(saved with { Actions = saved.Actions with { DrawPolicy = null } });
            using CrossoverMixedBattle legacy = new(ff8!, pending with { MixedBattlePayload = legacyPayload }, legacyHost, applyGameplayTuning: changedResources.GameplayPolicy.Apply, originModelOverrides: changedResources);
            Assert.Equal(new CrossoverGuestDrawPolicy(null, 2), legacy.Actions.Capture().DrawPolicy);

            AdvanceToDraw(mixed);
            AdvanceToDraw(cold);
            CrossoverGuestFireHostState active = Assert.IsType<CrossoverGuestFireHostState>(cold.Actions.ActiveAbility);
            Assert.Equal(host.Tick, coldHost.Tick);
            Assert.Equal(JsonSerializer.Serialize(host.Capture()), JsonSerializer.Serialize(coldHost.Capture()));
            Assert.Equal(mixed.Capture(), cold.Capture());
            CrossoverGuestHostActionsSnapshot actions = cold.Actions.Capture();
            if (cast)
            {
                Assert.Equal(17, active.DrawCast!.Quantity);
                Assert.Equal(donor, active.DrawCast.SourceSlot);
                Assert.Equal(recipient, active.Invocation.TargetSlot);
                Assert.Equal(new Ff7BattleDamageRandomScale(0, 36, 12), active.Prepared.Attack.RandomScale);
                Assert.Equal(0, cold.Actions.WorkingStock.GetMagicCount(row, fire));
                if (smart)
                {
                    Assert.Equal(new CrossoverGuestDrawSource(donor, fire), Assert.Single(actions.ConsumedDrawSources!.Value));
                    Assert.Empty(actions.CommittedSpells!.Value);
                }
            }
            else
            {
                Assert.Equal(17, Assert.Single(actions.CommittedSpells!.Value).DrawQuantity);
                CrossoverGuestMagicSettlement settlement = new(saved.Roster, actions.Stock, actions.OriginCrtRandom, actions.CrtRandom, actions.CommittedSpells.Value, DrawPolicy: actions.DrawPolicy);
                Assert.Equal(17, CrossoverBattleVitalsSettlement.RestoreCommittedStock(settlement, origin, [row]).GetMagicCount(row, fire));
            }
            for (int tick = 0; tick < 1000 && mixed.Actions.Invocation is not null; tick++)
            {
                host.Advance();
                coldHost.Advance();
            }
            Assert.Null(mixed.Actions.Invocation);
            Assert.Null(cold.Actions.Invocation);
            Assert.Equal(JsonSerializer.Serialize(host.Capture()), JsonSerializer.Serialize(coldHost.Capture()));
            Assert.Equal(mixed.Capture(), cold.Capture());

            void BindGeometry(CrossoverMixedBattle battle)
            {
                Ff7BattleRenderer renderer = new(archive, formation.LocationId);
                MethodInfo readVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
                battle.BindForeignGeometry(slot => renderer.CaptureActorGeometry((Ff7BattleActorVisual)readVisual.Invoke(null, [battle.Host, battle.Host.Actors.Single(actor => actor.Actor.Slot == slot)])!));
            }

            static void AdvanceToDraw(CrossoverMixedBattle battle)
            {
                for (int tick = 0; tick < 1000 && battle.Actions.Invocation is null && battle.Host.GuestAbilityFailure is null; tick++)
                {
                    battle.Host.Advance();
                }
                Assert.Null(battle.Host.GuestAbilityFailure);
                Assert.NotNull(battle.Actions.Invocation);
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void Stocked_spell_admission_and_settlement_share_the_source_draw_rules()
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7) && Directory.Exists(ff8), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using GameAssets game = new(ff8!);
        using BattleAssets assets = new(ff8!);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 303);
        Ff7BattleSession host = new(formation, original.Progress, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers, 1);
        CrossoverBattleRoster roster = CrossoverBattleRoster.Create(Guid.NewGuid(), host.Capture(), [new(0, 0, 0)], []);
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
        int row = origin.FindPhysicalRow(0);
        NativeBattleExperienceDefinition passives = game.ReadNativeBattleExperienceDefinition();
        const uint passiveMask = 64;
        int ability = Enumerable.Range(58, 20).First(id => (passives.ReadCharacterAbilityFlags((uint)id) & passiveMask) != 0);
        int magic = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
        origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)magic, Abilities = (uint)ability } };
        origin = origin.ChangeMagicStock(row, 1, 3, MagicOperationReason.ScriptReward, out _);
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(origin, assets, 0);
        BattleDrawPolicy rules = new() { RequireBattleMagicForSpell = true, StockPreservingPassiveMask = passiveMask };
        Assert.True(rules.PreservesStock(kit.StatusPassives));
        CrossoverBattleParticipant target = roster.Participants.First(participant => participant.HostSlot >= 4);
        CrossoverBattleAbilityId spell = new(SessionGame.Ff8, CrossoverBattleAbilityKind.Spell, 1);
        NativeCharacterVitals working = MagicCastingService.BeginEncounter(origin, $"mixed:{roster.EncounterId:N}");
        Assert.True(CrossoverBattleBridge.QuoteStockedMagic(working, kit, 1, rules, kit.Stats.Magic + 1).FailsMagicRequirement);
        CrossoverBattleAdmission denied = CrossoverBattleBridge.Prepare(roster, kit, working, 1, spell, target.Combat, rules, kit.Stats.Magic + 1);
        Assert.Null(denied.Action);
        Assert.Same(working, denied.Vitals);
        Assert.Equal(int.MaxValue, CrossoverBattleBridge.QuoteStockedMagic(working, kit, 1, rules, kit.Stats.Magic).Available);
        CrossoverBattleAdmission admitted = CrossoverBattleBridge.Prepare(roster, kit, working, 1, spell, target.Combat, rules, kit.Stats.Magic);
        Assert.True(Assert.Single(admitted.Vitals.MagicSystem.Reservations).PreservesStock);
        NativeCharacterVitals committed = CrossoverBattleBridge.CommitStock(roster, admitted.Vitals, Assert.IsType<CrossoverBattleAction>(admitted.Action));
        Assert.Equal(3, committed.GetMagicCount(row, 1));
        CrossoverGuestMagicSettlement settlement = new(roster, CrossoverBattleStockSnapshot.Capture(roster, committed), null, NativeCrtRandomState.FromColdProcess(), [new(1, 1, row)], DrawPolicy: new(rules, 0));
        Assert.Equal(3, CrossoverBattleVitalsSettlement.RestoreCommittedStock(settlement, origin, [row], passives).GetMagicCount(row, 1));
        Assert.Throws<InvalidDataException>(() => CrossoverBattleVitalsSettlement.RestoreCommittedStock(settlement with { DrawPolicy = null }, origin, [row], passives));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Original_draw_uses_the_selected_host_enemy_for_stock_or_cast(bool cast)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7) && !string.IsNullOrWhiteSpace(ff8), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using GameAssets game = new(ff8!);
        using BattleAssets assets = new(ff8!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 303);
        Ff7BattleRenderer renderer = new(archive, formation.LocationId);
        MethodInfo readVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
        int row = origin.FindPhysicalRow(0);
        int drawCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)6) + 20;
        origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)drawCommand } };
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(origin, assets, 0);
        const byte fire = 1;
        const short guardHound = 17;
        Ff7EnemyExtensionCatalog catalog = new([new(1, "test.draw", [new() { EnemyId = guardHound, DrawTiers = [new(0, [new(fire, 0)])] }])]);
        Ff7Progress progress = original.Progress with { Party = [0, 255, 255] };
        var materia = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleSession host = new(formation, progress, kernel, materia, 1, animations: animations, enemyExtensions: catalog);
        CrossoverBattleRoster roster = CrossoverBattleRoster.Create(Guid.NewGuid(), host.Capture(), [new(0, 0, 0)], []);
        Ff7BattleGuestProjection projection = CrossoverGuestHostActions.Projection(kit);
        host.BindGuestVitals(new(roster.EncounterId, new('A', 64), 0, 0, 0, row, kit.HitPoints, projection.MaximumHp, projection.Level, projection.Luck, projection.Defense, projection.MagicDefense));
        CrossoverGunbladeHostAttack attack = new(roster, kit, assets, game, game.ReadNewGameGlobalRandom(), () => host.Data.Cameras[0], _ => 128);
        attack.PrepareStanding(host.VisualPlacement(0));
        CrossoverGuestHostActions actions = new(roster, kit, origin, NativeCrtRandomState.FromColdProcess(), attack, host, game, assets);
        Bind();
        for (int tick = 0; tick < 1000 && host.ReadyPlayer != 0; tick++)
        {
            host.Advance();
        }
        Assert.Equal(0, host.ReadyPlayer);
        Ff7BattleActorState donor = Assert.Single(host.Actors, actor => actor.Actor.Slot >= 4 && actor.Identity == guardHound);
        int targetSlot = donor.Actor.Slot;
        ushort ability = cast ? CrossoverGuestHostActions.DrawCastAbility(targetSlot, fire) : CrossoverGuestHostActions.DrawStockAbility(fire);
        Assert.True(host.SubmitGuestMagic(0, targetSlot, ability));
        string? lastMessage = null;
        for (int tick = 0; tick < 1000 && actions.Invocation is null && host.GuestAbilityFailure is null; tick++)
        {
            host.Advance();
            lastMessage = host.Message ?? lastMessage;
        }
        Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
        Assert.True(actions.ActiveAbility is not null, $"Draw did not start by tick {host.Tick}. Outcome {host.Outcome}, ready player {host.ReadyPlayer}, last message {lastMessage}.");
        CrossoverGuestFireHostState started = Assert.IsType<CrossoverGuestFireHostState>(actions.ActiveAbility);
        Assert.Equal(targetSlot, started.Invocation.TargetSlot);
        if (cast)
        {
            BattleDrawCastRule rule = BattleDrawCastRule.Original;
            Assert.Equal(new Ff7BattleDamageRandomScale(rule.RandomMask, rule.RandomBias, rule.Divisor), started.Prepared.Attack.RandomScale);
            Assert.Equal(targetSlot, started.DrawCast!.SourceSlot);
            Assert.Equal(0, actions.WorkingStock.GetMagicCount(row, fire));
            Assert.Empty(actions.Capture().CommittedSpells!.Value);
            Assert.Contains(fire, actions.Capture().KnownDrawMagic);
            return;
        }
        Assert.Equal(new BattleNativePresentationInvocation(6, fire, game.ReadNativeBattleCommandSequences()[10]), started.Presentation.Action!.ReadPresentationInvocation());
        Assert.Equal((ushort)15, started.Presentation.Action.MagicId);
        int stocked = actions.WorkingStock.GetMagicCount(row, fire);
        Assert.InRange(stocked, 1, 9);
        Ff7BattleSnapshot checkpoint = host.Capture();
        CrossoverGunbladeHostSnapshot actorSnapshot = attack.Capture();
        CrossoverGuestHostActionsSnapshot snapshot = actions.Capture();
        host = new(formation, progress, kernel, materia, 1, snapshot: checkpoint, animations: animations, enemyExtensions: catalog);
        attack = new(roster, kit, assets, game, game.ReadNewGameGlobalRandom(), () => host.Data.Cameras[0], _ => 128, actorSnapshot);
        actions = new(roster, kit, origin, NativeCrtRandomState.FromColdProcess(), attack, host, game, assets, snapshot);
        Bind();
        Assert.Equal(started.Invocation, actions.Invocation);

        bool rendered = false;
        for (int tick = 0; tick < 300 && actions.Invocation is not null; tick++)
        {
            host.Advance();
            if (actions.ActiveAbility is not { Presentation.Effect.Graphics.OriginalEffect.DrawStock15: not null } active)
            {
                continue;
            }
            Assert.False(active.ContactPublished);
            Assert.Equal(stocked, actions.WorkingStock.GetMagicCount(row, fire));
            if (!rendered && actions.EffectVisual is { Ordering: { } ordering } visual && ordering.Packets.Any(packet => packet.PilotGeometry?.Identity.Effect == 15))
            {
                rendered = visual.Draw(new CrossoverEffectViewportCapture(), host.GuestRenderCameraOutput, 320, 240) > 0;
            }
        }
        Assert.True(rendered);
        Assert.Null(actions.Invocation);
        Assert.Null(host.Action);
        Assert.Equal(donor.Actor.HitPoints, host.Actors.Single(actor => actor.Actor.Slot == targetSlot).Actor.HitPoints);
        Assert.Equal(stocked, actions.WorkingStock.GetMagicCount(row, fire));
        Assert.Equal(stocked, Assert.Single(actions.Capture().CommittedSpells!.Value).DrawQuantity);

        void Bind()
        {
            actions.BindForeignGeometry(slot => renderer.CaptureActorGeometry((Ff7BattleActorVisual)readVisual.Invoke(null, [host, host.Actors.Single(actor => actor.Actor.Slot == slot)])!));
            host.BindGuestAttack(actions);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void Draw_cast_scales_signed_contact_before_the_host_cap_and_honors_random_policy(bool healing, bool consumeRandom)
    {
        byte[] kernel = new byte[3988];
        kernel.AsSpan(0xE1C, 256).Fill(40);
        Ff7BattleRng random = new(kernel, new(new byte[8]));
        Ff7BattleRng control = new(kernel, new(new byte[8]));
        Ff7BattleDamageActor stats = new(25, 30, 40, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals vitals = new(12000, 30000, 0, 0, 0);
        Ff7BattleDamageAction stock = new(0x26, 0, 255, Healing: healing) { FixedDamage = 12001, AlwaysHits = true };
        BattleDrawCastRule rule = consumeRandom ? BattleDrawCastRule.Original : new(0, 50, 150) { ConsumeRandom = false };
        Ff7BattleDamageRandomScale scale = new(rule.RandomMask, rule.RandomBias, rule.Divisor) { SkipRandomRoll = !rule.ConsumeRandom };
        Ff7BattleDamageAction draw = stock with { RandomScale = JsonSerializer.Deserialize<Ff7BattleDamageRandomScale>(JsonSerializer.Serialize(scale)) };
        Ff7BattleActionReceipt ordinary = Ff7NativeBattleActionResolver.ResolveGuestContact(stats, vitals, stats, vitals, stock, null, control);
        Ff7BattleActionReceipt drawn = Ff7NativeBattleActionResolver.ResolveGuestContact(stats, vitals, stats, vitals, draw, null, random);
        int expected = NativeBattleDrawRules.ScaleCast(healing ? -12001 : 12001, consumeRandom ? control.NextByte() : (byte)0, rule);
        Assert.Equal(healing ? -9999 : 9999, ordinary.Damage.Damage);
        Assert.Equal(healing ? -4000 : 4000, expected);
        Assert.Equal(expected, drawn.Damage.Damage);
        Assert.Equal((uint)(12000 - expected), drawn.Target.Hp);
        Assert.Equal(JsonSerializer.Serialize(control.Capture()), JsonSerializer.Serialize(random.Capture()));
    }

    [Fact]
    public void Draw_cast_keeps_the_secondary_Drain_contact_before_the_primary_scale()
    {
        byte[] kernel = new byte[3988];
        kernel.AsSpan(0xE1C, 256).Fill(40);
        Ff7BattleRng random = new(kernel, new(new byte[8]));
        Ff7BattleDamageActor stats = new(25, 30, 40, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals vitals = new(5000, 12000, 0, 0, 0);
        BattleDrawCastRule rule = BattleDrawCastRule.Original;
        Ff7BattleDamageAction action = new(0x26, 0, 255) { FixedDamage = 3001, AlwaysHits = true, GuestDrainStatusAttack = 150, RandomScale = new(rule.RandomMask, rule.RandomBias, rule.Divisor) };

        Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(stats, vitals, stats, vitals, action, null, random);
        Assert.Equal(1000, receipt.Damage.Damage);
        Assert.Equal(-1500, receipt.SourceHitPointDamage);
        Assert.Equal(6500u, receipt.Source.Hp);
        Assert.Equal(4000u, receipt.Target.Hp);
        // The native host reads evasion and magic accuracy even for a guaranteed hit.
        Assert.Equal((byte)3, random.Capture().Indices[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Original_Scan_keeps_literature_separate_and_Draw_rules_resume_with_the_host_formation(bool testDraw)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7) && !string.IsNullOrWhiteSpace(ff8), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using GameAssets game = new(ff8!);
        using BattleAssets assets = new(ff8!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 300);
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
        int row = origin.FindPhysicalRow(0);
        int magicCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2) + 20;
        int drawCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)6) + 20;
        origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)(magicCommand | drawCommand << 8) } };
        GameplayPreferences preferences = new() { SharedMagicStock = testDraw, DrawOncePerSpell = testDraw, Tuning = new() { DrawBonus = testDraw ? 100 : 0 } };
        origin = MagicModeCoordinator.Preview(origin, preferences).Vitals;
        origin = origin.ChangeMagicStock(row, 50, 2, MagicOperationReason.ScriptReward, out _);
        origin = origin.ChangeMagicStock(row, 21, 13, MagicOperationReason.ScriptReward, out _);
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(origin, assets, 0);
        short enemyId = formation.EnemyRewards.First(enemy => enemy.EnemyId >= 0).EnemyId;
        const string description = "A sentinel left behind by a city that no longer sleeps.";
        Ff7EnemyExtensionCatalog catalog = new([new(1, "test.scan", [new() { EnemyId = enemyId, ScanDescription = description, DrawTiers = testDraw ? [new(0, [new(1, 0)])] : [] }])]);
        Ff7BattleSession host = new(formation, original.Progress, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers, 1, animations: animations, enemyExtensions: catalog);
        CrossoverBattleRoster roster = CrossoverBattleRoster.Create(Guid.NewGuid(), host.Capture(), [new(0, 0, 0)], []);
        Ff7BattleGuestProjection projection = CrossoverGuestHostActions.Projection(kit);
        host.BindGuestVitals(new(roster.EncounterId, new('A', 64), 0, 0, 0, row, kit.HitPoints, projection.MaximumHp, projection.Level, projection.Luck, projection.Defense, projection.MagicDefense));
        CrossoverGunbladeHostAttack attack = new(roster, kit, assets, game, game.ReadNewGameGlobalRandom(), () => host.Data.Cameras[0], _ => 128);
        int publications = 0;
        CrossoverGuestHostActions actions = new(roster, kit, origin, NativeCrtRandomState.FromColdProcess(), attack, host, game, assets, preferences: preferences)
        {
            PublishTargetScan = scan =>
            {
                publications++;
                original.RecordTargetScan(scan);
            }
        };
        Ff7BattleRenderer renderer = new(archive, formation.LocationId);
        System.Reflection.MethodInfo readVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        actions.BindForeignGeometry(slot => renderer.CaptureActorGeometry((Ff7BattleActorVisual)readVisual.Invoke(null, [host, host.Actors.Single(actor => actor.Actor.Slot == slot)])!));
        attack.PrepareStanding(host.VisualPlacement(0));
        host.BindGuestAttack(actions);
        CastScan();
        Ff7TargetScan scan = Assert.IsType<Ff7TargetScan>(actions.LastScan);
        Assert.Equal(1, publications);
        Assert.True(original.IsEnemyScanned(scan.EnemyId));
        Ff7SessionSave published = JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(original.Capture()))!;
        Assert.Equal(scan.EnemyId, Assert.Single(published.ScannedEnemies!));
        using Ff7Session cold = Ff7Session.Restore(installation, published);
        Assert.True(cold.IsEnemyScanned(scan.EnemyId));
        Assert.Equal(host.Name(4), scan.Name);
        Assert.Equal(description, scan.Description);
        Assert.DoesNotContain(scan.Name, scan.Description);
        Assert.DoesNotContain("ATK", scan.Description);
        Ff7BattleAiActor target = host.Actors.Single(actor => actor.Actor.Slot == 4).Actor;
        Assert.Equal((int)target.Strength!.Value, scan.Strength);
        Assert.Equal(target.MagicDefense, scan.Spirit);
        Assert.Equal(target.HitPoints, scan.Hp);
        Assert.Equal(9, scan.ElementResistances.Length);
        Assert.Equal(host.EnemyExtension(4)!.Level, scan.Level);
        Assert.Equal(1, actions.WorkingStock.GetMagicCount(row, 50));
        Assert.Equal(13, actions.WorkingStock.GetMagicCount(row, 21));
        Assert.Equal(2, origin.GetMagicCount(row, 50));
        CrossoverGuestHostActionsSnapshot snapshot = JsonSerializer.Deserialize<CrossoverGuestHostActionsSnapshot>(JsonSerializer.Serialize(actions.Capture()))!;
        CrossoverGuestCommittedSpell cost = Assert.Single(snapshot.CommittedSpells!.Value);
        Assert.Equal((ushort)50, cost.Spell);
        Assert.Equal(0, cost.DrawQuantity);
        CrossoverGuestMagicSettlement settlement = new(roster, snapshot.Stock, snapshot.OriginCrtRandom, snapshot.CrtRandom, snapshot.CommittedSpells.Value);
        NativeCharacterVitals settled = CrossoverBattleVitalsSettlement.RestoreCommittedStock(settlement, origin, [row]);
        Assert.Equal(1, settled.GetMagicCount(row, 50));
        Assert.Equal(13, settled.GetMagicCount(row, 21));
        Assert.Equal(JsonSerializer.Serialize(settled), JsonSerializer.Serialize(CrossoverBattleVitalsSettlement.RestoreCommittedStock(settlement, origin, [row])));
        if (testDraw)
        {
            ushort stockAbility = CrossoverGuestHostActions.DrawStockAbility(1);
            Assert.Null(Assert.IsType<Ff7BattleGuestAbility>(actions.ReadAbility(Ff7BattleCommand.Magic, stockAbility)).UnsupportedReason);
            Assert.True(actions.DrawSourceScore(4, 1, cast: false) > 0);
            Assert.Equal(0, actions.DrawSourceScore(0, 1, cast: false));
            Assert.StartsWith("Drew 100", actions.ExecuteOperation(0xE001, 4, () => 31));
            Assert.Equal(100, actions.WorkingStock.GetMagicCount(1, 1));
            Assert.Equal(0, actions.DrawSourceScore(4, 1, cast: false));
            Assert.Equal(0, actions.DrawSourceScore(4, 1, cast: true));
            CrossoverGuestHostActionsSnapshot afterDraw = JsonSerializer.Deserialize<CrossoverGuestHostActionsSnapshot>(JsonSerializer.Serialize(actions.Capture()))!;
            Assert.Equal(new CrossoverGuestDrawSource(4, 1), Assert.Single(afterDraw.ConsumedDrawSources!.Value));
            Assert.NotNull(actions.QueuedMagicSourceUnavailableReason(CrossoverGuestHostActions.DrawStockAbility(1), 4));
            Assert.NotNull(actions.QueuedMagicSourceUnavailableReason(CrossoverGuestHostActions.DrawCastAbility(4, 1), 0));
            CrossoverGuestHostActions resumed = new(roster, kit, origin, NativeCrtRandomState.FromColdProcess(), attack, host, game, assets, afterDraw, preferences: preferences);
            Assert.Equal("The enemy is no longer available.", resumed.ExecuteOperation(0xE001, 4, () => throw new InvalidOperationException("An exhausted Draw source must not take another random byte.")));
            CrossoverGuestMagicSettlement drawn = new(roster, afterDraw.Stock, afterDraw.OriginCrtRandom, afterDraw.CrtRandom, afterDraw.CommittedSpells!.Value, DrawPolicy: afterDraw.DrawPolicy);
            Assert.Equal(100, CrossoverBattleVitalsSettlement.RestoreCommittedStock(drawn, origin, [row]).GetMagicCount(1, 1));
        }
        CastScan();
        Assert.NotNull(actions.QueuedMagicSourceUnavailableReason(50, 4));
        Assert.Equal(2, publications);
        Assert.Equal(scan.EnemyId, Assert.Single(original.Capture().ScannedEnemies!));

        void CastScan()
        {
            for (int tick = 0; tick < 2400 && host.ReadyPlayer != 0; tick++)
            {
                host.Advance();
            }
            Assert.Equal(0, host.ReadyPlayer);
            Assert.True(host.SubmitGuestMagic(0, 4, CrossoverGuestHostActions.ScanMagicId));
            for (int tick = 0; tick < 2400 && !actions.ScanOwnsPresentation && host.GuestAbilityFailure is null; tick++)
            {
                host.Advance();
            }
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            Assert.True(actions.ScanOwnsPresentation);
            uint hpBefore = host.ReadTargetScan(4, "Scan").Hp;
            for (int tick = 0; tick < 800 && actions.ScanOwnsPresentation; tick++)
            {
                if (actions.VisibleScan is not null)
                {
                    actions.PublishScanInput(0x40);
                }
                host.Advance();
            }
            Assert.False(actions.ScanOwnsPresentation);
            Assert.Equal(hpBefore, host.ReadTargetScan(4, "Scan").Hp);
        }
    }

    [Theory]
    [InlineData("Cure", false)]
    [InlineData("Full-cure", true)]
    public void Original_resources_support_separate_Draw_source_and_healing_recipient_without_stock_cost(string spellName, bool grouped)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7) && !string.IsNullOrWhiteSpace(ff8), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using GameAssets game = new(ff8!);
        using BattleAssets assets = new(ff8!);
        BattleNativeAction originalSpell = Assert.Single(assets.NativeActions, action => action.Command == 2 && action.Name == spellName);
        byte spellId = checked((byte)originalSpell.ActionId);
        Assert.Equal(grouped, (originalSpell.TargetFlags!.Value & 0x30) != 0x10);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 300);
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
        int row = origin.FindPhysicalRow(0);
        int drawCommand = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)6) + 20;
        origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)drawCommand } };
        origin = origin.ChangeMagicStock(row, spellId, 100, MagicOperationReason.ScriptReward, out _);
        origin = origin.WithSavedHitPoints(row, 100);
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(origin, assets, 0);
        short enemyId = formation.EnemyRewards.First(enemy => enemy.EnemyId >= 0).EnemyId;
        Ff7EnemyExtensionCatalog catalog = new([new(1, "test.draw", [new() { EnemyId = enemyId, ScanDescription = "A sentinel left behind by a city that no longer sleeps.", DrawTiers = [new(0, [new(spellId, 0), new(1, 0)])] }])]);
        Ff7Progress progress = original.Progress with { Party = [0, 1, 255] };
        Ff7BattleSession host = new(formation, progress, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers, 1, animations: animations, enemyExtensions: catalog);
        CrossoverBattleRoster roster = CrossoverBattleRoster.Create(Guid.NewGuid(), host.Capture(), [new(0, 0, 0)], []);
        Ff7BattleGuestProjection projection = CrossoverGuestHostActions.Projection(kit);
        host.BindGuestVitals(new(roster.EncounterId, new('A', 64), 0, 0, 0, row, kit.HitPoints, projection.MaximumHp, projection.Level, projection.Luck, projection.Defense, projection.MagicDefense));
        Ff7BattleSnapshot woundedParty = host.Capture() with { Actors = host.Actors.Select(actor => actor.Actor.Slot == 1 ? actor with { Actor = actor.Actor with { HitPoints = 100 } } : actor).ToArray() };
        host = new(formation, progress, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers, 1, snapshot: woundedParty, animations: animations, enemyExtensions: catalog);
        Ff7BattleRenderer renderer = new(archive, formation.LocationId);
        MethodInfo readVisual = typeof(Ff7Scene).GetMethod("BattleActorVisual", BindingFlags.Static | BindingFlags.NonPublic)!;
        CrossoverGunbladeHostAttack attack = new(roster, kit, assets, game, game.ReadNewGameGlobalRandom(), () => host.Data.Cameras[0], _ => 128);
        CrossoverGuestHostActions actions = new(roster, kit, origin, NativeCrtRandomState.FromColdProcess(), attack, host, game, assets);
        ushort ability = (ushort)(0xD000 | spellId);
        string before = JsonSerializer.Serialize(actions.WorkingStock);
        string randomBefore = JsonSerializer.Serialize(host.Capture().Random);
        _ = actions.Abilities;
        _ = actions.Abilities;
        Assert.Equal(randomBefore, JsonSerializer.Serialize(host.Capture().Random));
        int rolls = 0;
        Assert.True(actions.PrepareSource(ability, () =>
        {
            rolls++;
            return 31;
        }, out string? failure), failure);
        Assert.Equal(1, rolls);
        Ff7BattleGuestPhysicalHit spell = actions.DescribeMagic(ability);
        Assert.True(spell.Attack.Healing);
        Ff7BattleActionVitals wounded = new(10, 100, 0, 0, 0);
        Ff7BattleDamageActor recipient = new(10, 10, 10, 10, 0, 0, 0, 20, 20);
        Ff7BattleActionReceipt healed = Ff7NativeBattleActionResolver.ResolveGuestContact(spell.Source, new(100, 100, 0, 0, 0), recipient, wounded, spell.Attack, spell.StatusRecord, new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle()));
        Assert.True(healed.Target.Hp > wounded.Hp);
        Assert.Equal(before, JsonSerializer.Serialize(actions.WorkingStock));
        Assert.Equal(100, actions.WorkingStock.GetMagicCount(row, spellId));
        Assert.Null(actions.DescribeScriptInteraction(2, 0xE001, 4).DrawSourceSlot);
        string result = actions.ExecuteOperation(0xE001, 4, () => 31);
        Assert.Contains("Drew", result);
        Assert.Equal(4, actions.DescribeScriptInteraction(2, 0xE001, 4).DrawSourceSlot);
        CrossoverGuestHostActionsSnapshot snapshot = JsonSerializer.Deserialize<CrossoverGuestHostActionsSnapshot>(JsonSerializer.Serialize(actions.Capture()))!;
        Assert.Equal(2, snapshot.NextOrdinal);
        Assert.True(Assert.Single(snapshot.CommittedSpells!.Value).DrawQuantity > 0);
        CrossoverGuestMagicSettlement settlement = new(roster, snapshot.Stock, snapshot.OriginCrtRandom, snapshot.CrtRandom, snapshot.CommittedSpells.Value);
        NativeCharacterVitals settled = CrossoverBattleVitalsSettlement.RestoreCommittedStock(settlement, origin, [row]);
        Assert.True(settled.GetMagicCount(row, 1) > 0);
        Assert.Equal(actions.WorkingStock.GetMagicCount(row, 1), settled.GetMagicCount(row, 1));
        Assert.Equal(100, settled.GetMagicCount(row, spellId));
        Assert.Equal(JsonSerializer.Serialize(settled), JsonSerializer.Serialize(CrossoverBattleVitalsSettlement.RestoreCommittedStock(settlement, origin, [row])));
        Assert.True(actions.PrepareSource(0, () => throw new InvalidOperationException("Clearing a prepared source must not draw a random byte."), out _));
        attack.PrepareStanding(host.VisualPlacement(0));
        BindForeignGeometry();
        host.BindGuestAttack(actions);
        for (int tick = 0; tick < 1000 && host.ReadyPlayer != 0; tick++)
        {
            host.Advance();
        }
        Assert.Equal(0, host.ReadyPlayer);
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), option => option.Argument == ability && option.Command == Ff7BattleCommand.Magic);
        Assert.Null(option.UnsupportedReason);
        Assert.True((option.ValidTargets & 1) != 0);
        ushort targetMask = grouped ? (ushort)3 : (ushort)1;
        Assert.Equal(targetMask, (ushort)(option.ValidTargets & targetMask));
        string stockBeforeCast = JsonSerializer.Serialize(actions.WorkingStock);
        Assert.True(grouped ? host.Submit(0, Ff7BattleCommand.Magic, ability, targetMask) : host.SubmitGuestMagic(0, 0, ability));
        for (int tick = 0; tick < 1000 && actions.ActiveAbility is null && host.GuestAbilityFailure is null; tick++)
        {
            host.Advance();
        }
        Assert.Null(host.GuestAbilityFailure);
        CrossoverGuestFireHostState active = Assert.IsType<CrossoverGuestFireHostState>(actions.ActiveAbility);
        Assert.Equal(new BattleNativePresentationInvocation(6, spellId, game.ReadNativeBattleCommandSequences()[9]), active.Presentation.Action!.ReadPresentationInvocation());
        Assert.Equal(4, active.DrawCast!.SourceSlot);
        Assert.Equal(spellId, active.DrawCast.Magic);
        Assert.InRange(active.DrawCast.Quantity, 1, 9);
        Assert.Equal(0, active.Invocation.TargetSlot);
        Assert.Equal(grouped ? 2 : 1, active.CompositePrepared.Length);
        Assert.Null(active.StockAction);
        Ff7BattleSnapshot continuation = host.Capture();
        CrossoverGunbladeHostSnapshot caster = attack.Capture();
        CrossoverGuestHostActionsSnapshot actionState = actions.Capture();
        host = new(formation, progress, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers, 1, snapshot: continuation, animations: animations, enemyExtensions: catalog);
        attack = new(roster, kit, assets, game, game.ReadNewGameGlobalRandom(), () => host.Data.Cameras[0], _ => 128, caster);
        actions = new(roster, kit, origin, NativeCrtRandomState.FromColdProcess(), attack, host, game, assets, actionState);
        BindForeignGeometry();
        Assert.Null(actions.DescribeScriptInteraction(2, 0xE001, 4).DrawSourceSlot);
        host.BindGuestAttack(actions);
        CrossoverGuestFireHostState resumed = Assert.IsType<CrossoverGuestFireHostState>(actions.ActiveAbility);
        Assert.Equal(active.Invocation, resumed.Invocation);
        Assert.Equal(active.DrawCast, resumed.DrawCast);
        Assert.Equal(active.Presentation.BoundContacts.Select(contact => contact.Contact.Recipient), resumed.Presentation.BoundContacts.Select(contact => contact.Contact.Recipient));
        IReadOnlyList<Ff7BattleGuestPhysicalHit> preparedHits = resumed.CompositePrepared.Select(contact => contact.HitDescription).ToArray();
        HashSet<int> healedTargets = [];
        bool effect = false;
        for (int tick = 0; tick < 1000 && actions.Invocation is not null; tick++)
        {
            host.Advance();
            effect |= actions.ActiveAbility?.Presentation.Effect is not null;
            foreach (Ff7BattleGuestPhysicalHit hit in preparedHits)
            {
                Ff7BattleGuestPreparedContact receipt = hit.PreparedContact!;
                if (host.Actors.Single(actor => actor.Actor.Slot == receipt.Invocation.TargetSlot).Actor.HitPoints > receipt.TargetBefore.Hp)
                {
                    healedTargets.Add(receipt.Invocation.TargetSlot);
                }
            }
        }
        Assert.True(effect);
        Assert.Null(actions.Invocation);
        Assert.Equal(grouped ? new[] { 0, 1 } : new[] { 0 }, healedTargets.Order());
        foreach (Ff7BattleGuestPhysicalHit hit in preparedHits)
        {
            Ff7BattleGuestPreparedContact receipt = hit.PreparedContact!;
            Assert.True(receipt.Receipt.Target.Hp > receipt.TargetBefore.Hp);
            Assert.Equal(receipt.Receipt.Target.Hp, host.Actors.Single(actor => actor.Actor.Slot == receipt.Invocation.TargetSlot).Actor.HitPoints);
        }
        Assert.Equal(stockBeforeCast, JsonSerializer.Serialize(actions.WorkingStock));
        Assert.Equal(100, actions.WorkingStock.GetMagicCount(row, spellId));
        Assert.Single(actions.Capture().CommittedSpells!.Value);
        Assert.True(actions.Capture().CommittedSpells!.Value[0].DrawQuantity > 0);
        host.Advance();
        Assert.Equal(100, actions.WorkingStock.GetMagicCount(row, spellId));

        void BindForeignGeometry()
        {
            if (grouped)
            {
                actions.BindForeignGeometry(slot =>
                {
                    Ff7BattleActorState actor = host.Actors.Single(actor => actor.Actor.Slot == slot);
                    Ff7BattleActorVisual visual = (Ff7BattleActorVisual)readVisual.Invoke(null, [host, actor])!;
                    return renderer.CaptureActorGeometry(visual);
                });
            }
        }
    }
}
