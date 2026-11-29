using static Memoria.FF8.App.Tests.NativeBattleOriginalModelAssertions;
using System.Text.Json;
using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleRegionalMonsterPresentationTests
{
    [Fact]
    public void OriginalFormation62RaldoBadBreathResolvesItsSelectedResources()
    {
        string directory = TestResources.GameDirectory;
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-raldo-breath-");
        try
        {
            string isolated = temporary.FullName;
            using GameResourceHost host = new(directory, watch: false, modLocations: new(isolated, [isolated], isolated, isolated), connectEncounterMods: true);
            using GameAssets game = new(directory, resources: host.Resources, modelOverrides: host);
            using BattleAssets assets = new(directory, game.Resources);
            BattleEncounter original = assets.LoadEncounter(62);
            Assert.Equal(new[] { 95, 96, 96, 96 }, original.Enemies.Select(enemy => (int)enemy.ModelId));
            if (Directory.Exists(Path.Combine(directory, "DEMASTER_EXP")))
            {
                Assert.All(original.Enemies.Where(enemy => enemy.ModelId == 96), enemy => Assert.Equal(14, enemy.Level));
                NativeBattleAiDefinition raldo = assets.ReadEnemyAi(96, 14);
                Assert.True(raldo.Abilities[16 * raldo.LevelBand + 1] is { Command: 8, Sequence: 11, Id: 17 });
                HashSet<ushort> reachedEffects = [];
                Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(raldo, assets.NativeActions, 62, originalEnemySlots: true, rosterModel: 96, requireValidInstalledSource: true, reachedEffects: reachedEffects));
                Assert.Contains((ushort)113, reachedEffects);
            }
            BattleNativeAction action = Assert.Single(assets.NativeActions, action => action.Command == 8 && action.ActionId == 17);
            Assert.Equal(113, action.MagicId);

            NativeBattleBadBreath113Resources resources = Assert.IsType<NativeBattleBadBreath113Resources>(game.ReadNativeEffectCatalogForEffects([113])[112].BadBreath113Resources);
            Assert.Same(resources, game.ReadNativeBadBreath113Resources());
            IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
            Assert.Equal(memory.Read(0x12C0244, 0xDD0), resources.Cloud.Data.ToArray());
            Assert.Equal(memory.Read(0x12C1590, 0x70), resources.Camera.Data.ToArray());
            Assert.Equal(new uint[] { 0x12C118C, 0x12C1418, 0x12C1014 }, resources.Sprites.Select(sprite => sprite.Address));
            Assert.All(resources.Sprites, sprite => Assert.NotEmpty(sprite.Bytes));
            Assert.Equal(4096, resources.Wave.Length);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Fact]
    public void Execute_the_selected_original_monster_bank_action_and_fork_its_current_boundaries()
    {
        string? selection = Environment.GetEnvironmentVariable("MEMORIA_FF8_MONSTER_ACTION");
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_MONSTER_EVIDENCE");
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(selection is not null && output is not null && directory is not null, "Select installed resources, a model/level/slot case and a distinct evidence directory.");
        int[] values = selection!.Split('/').Select(int.Parse).ToArray();
        Assert.Equal(3, values.Length);
        Assert.False(Directory.Exists(output));
        Directory.CreateDirectory(output!);
        int model = values[0];
        int level = values[1];
        int slot = values[2];
        bool demaster = Directory.Exists(Path.Combine(directory!, "DEMASTER_EXP"));
        bool expandedDarkMist = demaster && (model, level, slot) == (14, 10, 1);
        bool bridgeXatm = model == 92 && level == 10 && (slot == 1 || demaster && slot == 4);
        bool ochuDance = demaster && (model, level, slot) == (45, 10, 1);
        ushort? selectedFormation = expandedDarkMist ? (ushort)20 : bridgeXatm ? (ushort)26 : ochuDance ? (ushort)180 : null;
        string settings = Path.Combine(output!, "settings");
        using GameResourceHost? host = demaster && selectedFormation.HasValue ? new(directory!, watch: false, modLocations: new(settings, [settings], settings, settings), connectEncounterMods: true) : null;
        using GameAssets game = new(directory!, resources: host?.Resources, modelOverrides: host);
        using BattleAssets assets = new(directory!, game.Resources);
        Assert.InRange(level, 1, 100);
        Assert.InRange(slot, 0, 15);
        NativeBattleAiDefinition installedAi = assets.ReadEnemyAi(model, level);
        NativeBattleAiAbility ability = installedAi.Abilities[16 * installedAi.LevelBand + slot];
        Assert.NotEqual((ushort)0, ability.Id);
        BattleNativeAction native = Assert.Single(assets.NativeActions, action => action.Command == ability.Command && action.ActionId == ability.Id);
        string? control = Environment.GetEnvironmentVariable("MEMORIA_FF8_MONSTER_CONTROL");
        if (control is not null)
        {
            ushort effect = ushort.Parse(control);
            Assert.Contains(effect, new ushort[] { 17, 18, 110, 248 });
            native = native with { Command = 252, ActionId = 1, MagicId = effect, AttackType = 0 };
            ability = new(252, 1, 0);
        }
        BattleDefinition definition = CreateDefinition(game, assets, model, level, slot, installedAi, native, out NativeBattleGraphicsDefinition graphicsResources, selectedFormation);
        if (selectedFormation is ushort checkedFormation)
        {
            Assert.Equal((int)checkedFormation, definition.EncounterId);
            ushort expectedEffect = checkedFormation switch { 20 => 13, 26 => slot == 1 ? (ushort)26 : (ushort)10, 180 => 239, _ => throw new InvalidOperationException() };
            Assert.Equal(expectedEffect, native.MagicId);
            Assert.Equal(demaster ? NativeFieldRuntimeProfile.RemasteredEnImageHash : NativeFieldRuntimeProfile.FF8EnExecutableHash, graphicsResources.Rules.ExecutableSha256);
        }
        Assert.Equal(model, definition.Combatants.Single(actor => actor.Id == "monster").ModelId);
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.Normal, graphicsResources);
        battle.AttachNativeEffectResourceResolver(effect => game.ReadNativeEffectCatalogForEffects([effect])[effect - 1]);
        BattleScenePresentation scene = new(assets, definition);
        BattleSnapshot prior = battle.CaptureForContinuation();
        Publish("before-entry", prior);
        string startEvent = selectedFormation.HasValue ? "Damage" : control is not null && native.MagicId == 18 ? "EffectContact" : "Windup";
        bool selected = false;
        bool produced = false;
        bool visible = false;
        bool completed = false;
        bool restoredLive = false;
        bool usedExpandedOverlay = false;
        int callbacks = 0;
        int peakChangedRgb = 0;
        int capturedControlFrames = 0;
        HashSet<uint> capturedControlBanks = [];
        try
        {
            // A diagnostic liveness bound only; reaching it never establishes native completion.
            for (; callbacks < 4096; callbacks++)
            {
                prior = battle.CaptureForContinuation();
                battle.Tick();
                BattleSnapshot current = battle.CaptureForContinuation();
                NativeBattleCloudBombPresentationOwnership.AssertFrame(current, native.MagicId);
                NativeBattleGraphicsState graphics = current.ReadFixturePresentation().NativeGraphics!;
                if (expandedDarkMist && !usedExpandedOverlay && graphics.OriginalEffect is { Binding.Effect: 13, ReturnedDescriptor: > 0 })
                {
                    NativeBattleEffectArena work = current.ReadFixturePresentation().NativeEffectMemory!.DarkMist13!.ActorWork;
                    usedExpandedOverlay = work.Read(0x2580 + 4, 6).Any(value => value != 0);
                }
                if (control is not null && native.MagicId == 248)
                {
                    if (NativeBattleCinematicCaptureAssertions.AssertFrame(current, 248) > 0)
                    {
                        capturedControlFrames++;
                    }
                    if (graphics.OriginalEffect is { Binding.Effect: 248, Parameters: { } parameters })
                    {
                        Assert.Equal((byte)3, ReadOriginalModelOperand(current.ReadFixturePresentation().NativeActionPackets!.ModelAliases, parameters.Source));
                        NativeBattleActionHeaderSlot header = current.ReadFixturePresentation().NativeActionPackets!.ReadHeader(new BattleActionHeaderReference(parameters.Header.Ordinal));
                        Assert.Equal((byte)3, ReadOriginalModelOperand(current.ReadFixturePresentation().NativeActionPackets!.ModelAliases, header.Source));
                        Assert.Equal((byte)252, header.Command);
                        Assert.Equal((byte)0, header.Sequence);
                        Assert.Equal((ushort)1, header.Action);
                        Assert.Equal((ushort)248, header.Effect);
                        Assert.Equal((byte)1, header.ReadContactCount());
                        Assert.NotNull(current.ReadFixturePresentation().NativeActionPackets!.ExportRetained().Headers[parameters.Header.Ordinal].FirstContactIndex);
                        NativeBattleContactPacket contact = current.ReadFixturePresentation().NativeActionPackets!.ReadContact(header.FirstContact);
                        Assert.Equal((byte)3, ReadOriginalModelOperand(current.ReadFixturePresentation().NativeActionPackets!.ModelAliases, contact.Primary.Recipient));
                    }
                }
                produced |= current.Events.Any(IsSelectedStart);
                if (control is not null && native.MagicId == 110 && graphics.OriginalEffect is { Binding.Effect: 110 } streamEffect && (streamEffect.ReturnedDescriptor is > 0 || prior.ReadFixturePresentation().NativeGraphics?.OriginalEffect?.ReturnedDescriptor is > 0))
                {
                    if (NativeBattleExplicitComponentCapture.AssertFrame(current, 110) > 0)
                    {
                        capturedControlFrames++;
                    }
                }
                if (native.MagicId is 168 or 179 or 180 && graphics.OriginalEffect is { } cloudBomb && cloudBomb.Binding.Effect == native.MagicId && (cloudBomb.ReturnedDescriptor is > 0 || prior.ReadFixturePresentation().NativeGraphics?.OriginalEffect?.ReturnedDescriptor is > 0))
                {
                    ImmutableHashSet<NativeBattlePrimitiveReference> references = cloudBomb.PresentationPackets.Select(NativeBattlePrimitiveProcess.NormalizeCommonReference).ToImmutableHashSet();
                    NativeBattleLogicalCommand[] owned = graphics.PrimitiveFrame!.LastCommands.Select(item => item.Command.ToCommand()).Where(command => references.Contains(NativeBattlePrimitiveProcess.NormalizeCommonReference(command.Packet)) && command.Opcode is >= 0x20 and < 0x40).ToArray();
                    foreach (NativeBattleLogicalCommand command in owned)
                    {
                        NativeBattlePilotVisualGeometry visual = Assert.IsType<NativeBattlePilotVisualGeometry>(command.PilotGeometry);
                        Assert.Equal(native.MagicId, visual.Identity.Effect);
                        Assert.True(visual.Identity.Generation > 0);
                        Assert.True(visual.Identity.ResourceGeneration != 0);
                        capturedControlBanks.Add(visual.Identity.Bank);
                    }
                    if (owned.Length > 0)
                    {
                        capturedControlFrames++;
                    }
                }
                if (control is not null && native.MagicId is 17 or 18 && graphics.OriginalEffect is { } controlEffect && controlEffect.Binding.Effect == native.MagicId && (controlEffect.ReturnedDescriptor is > 0 || prior.ReadFixturePresentation().NativeGraphics?.OriginalEffect?.ReturnedDescriptor is > 0) && graphics.PrimitiveFrame is { } controlPrimitives)
                {
                    NativeBattleLogicalCommand[] owned;
                    if (native.MagicId == 17)
                    {
                        ImmutableHashSet<NativeBattlePrimitiveReference> references = controlEffect.PresentationPackets.Select(NativeBattlePrimitiveProcess.NormalizeCommonReference).ToImmutableHashSet();
                        owned = controlPrimitives.LastCommands.Select(item => item.Command.ToCommand()).Where(command => references.Contains(NativeBattlePrimitiveProcess.NormalizeCommonReference(command.Packet))).ToArray();
                    }
                    else
                    {
                        owned = NativeBattleSelectedCinematicObserver.CurrentCommands(current, prior.ReadFixturePresentation().NativeEffectMemory!.PrimitiveProcess!.ByteCursor!.Value, includeCompleted: true);
                    }
                    NativeBattleLogicalCommand[] geometry = owned.Where(command => command.Opcode is >= 0x20 and < 0x40).ToArray();
                    foreach (NativeBattleLogicalCommand command in geometry)
                    {
                        NativeBattlePilotVisualGeometry visual = Assert.IsType<NativeBattlePilotVisualGeometry>(command.PilotGeometry);
                        Assert.Equal(native.MagicId, visual.Identity.Effect);
                        Assert.True(visual.Identity.Generation > 0);
                        capturedControlBanks.Add(visual.Identity.Bank);
                    }
                    if (geometry.Length > 0)
                    {
                        capturedControlFrames++;
                    }
                }
                if (graphics.OriginalEffect is { } effect && effect.RequestedEffect == native.MagicId)
                {
                    selected = true;
                    produced |= ochuDance && effect.ReturnedDescriptor is > 0;
                    if (!restoredLive && effect.ReturnedDescriptor is > 0 && graphics.PrimitiveFrame is { LastCommands.IsEmpty: false })
                    {
                        VerifyContinuation("live", current);
                        restoredLive = true;
                    }
                }
                if (produced && graphics.OriginalEffect is { ReturnedDescriptor: > 0 } selectedEffect && selectedEffect.RequestedEffect == native.MagicId && !visible && graphics.PrimitiveFrame is { } primitive && !primitive.LastCommands.IsEmpty)
                {
                    ImmutableHashSet<NativeBattlePrimitiveReference> references = NativeBattleTargetGuardianCastTests.GuardianPacketReferences(prior, current, native.MagicId, game);
                    byte[] rendered = scene.Render(battle, 320, 224).ToArray();
                    BattleSession background = NativeBattleTypedFixture.RestoreBattle(current.WithFixturePresentation(facts => facts with { NativeGraphics = graphics with { PrimitiveFrame = primitive with { LastCommands = NativeBattleResolvedCommandList.From(primitive.LastCommands.Where(command => !references.Contains(command.Command.Packet))) } } }));
                    byte[] plain = new BattleScenePresentation(assets, definition).Render(background, 320, 224).ToArray();
                    int changed = 0;
                    for (int offset = 0; offset < rendered.Length; offset += 4)
                    {
                        if (!rendered.AsSpan(offset, 3).SequenceEqual(plain.AsSpan(offset, 3)))
                        {
                            changed++;
                        }
                    }
                    if (changed > peakChangedRgb)
                    {
                        peakChangedRgb = changed;
                        visible = true;
                        Publish("visible", current);
                    }
                }
                if (produced && current.Events.Any(item => item.Kind == "ActionComplete" && item.ActorId == "monster") && battle.ActiveAction is null && graphics.OriginalEffect is not { ReturnedDescriptor: > 0 } && !graphics.Descriptors.Queue.Any(index => graphics.Descriptors.Packets[index].Command == 104))
                {
                    completed = true;
                    VerifyContinuation("completed", current);
                    break;
                }
            }
            Assert.True(produced, "The selected original bank action never began its ordinary command.");
            Assert.True(native.MagicId == 0 || selected, "The ordinary command never selected its original effect module.");
            Assert.True(visible, "The selected action submitted no visible packet contribution.");
            Assert.True(completed, "The selected ordinary monster action did not release its command and effect task.");
            if (expandedDarkMist)
            {
                Assert.True(usedExpandedOverlay, "The reached actor deformation must write outside the Classic vertex workspace.");
            }
            if (native.MagicId is 168 or 179 or 180)
            {
                Assert.True(capturedControlFrames > 1, "The component must capture its actual moving producers across multiple callbacks.");
            }
            if (control is not null && native.MagicId is 17 or 18 or 110 or 248)
            {
                Assert.True(capturedControlFrames > 1, "The original control component must reach captured owned geometry on multiple callbacks.");
                if (native.MagicId == 17)
                {
                    Assert.Contains(0x2556FC8u, capturedControlBanks);
                    Assert.Contains(0x2556FD8u, capturedControlBanks);
                }
            }
            if (!ochuDance)
            {
                Assert.Single(battle.Events, IsSelectedStart);
            }
            Assert.Single(battle.Events, item => item.Kind == "ActionComplete" && item.ActorId == "monster");
            File.WriteAllText(Path.Combine(output!, "result.json"), JsonSerializer.Serialize(new { Status = "completed", model, level, slot, Driver = control is null ? "bank" : "opcode30-control", ability.Command, ability.Id, ability.Sequence, native.MagicId, callbacks, peakChangedRgb, restoredLive, usedExpandedOverlay, battle.Frame, NativeCallback = battle.Presentation!.Graphics.Callback }));
        }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(output!, "before-boundary.battle.json"), JsonSerializer.Serialize(prior));
            BattleSnapshot failed = battle.CaptureForContinuation();
            File.WriteAllText(Path.Combine(output!, "failed-live.battle.json"), JsonSerializer.Serialize(failed));
            File.WriteAllText(Path.Combine(output!, "result.json"), JsonSerializer.Serialize(new { Status = "blocked", model, level, slot, Driver = control is null ? "bank" : "opcode30-control", ability.Command, ability.Id, ability.Sequence, native.MagicId, callbacks, peakChangedRgb, restoredLive, selected, produced, error = error.ToString() }));
            try
            {
                Publish("before-boundary", prior);
                Publish("failed-live", failed);
            }
            catch (Exception presentationError)
            {
                File.WriteAllText(Path.Combine(output!, "presentation-error.txt"), presentationError.ToString());
            }
            throw;
        }

        bool IsSelectedStart(BattleEvent item)
        {
            return item.Kind == startEvent && item.ActorId == "monster" && (startEvent != "EffectContact" || item.NativeGraphicMagicId == native.MagicId);
        }

        void Publish(string name, BattleSnapshot snapshot)
        {
            NativeBattleRestorationPresentationTests.Publish(output!, name, snapshot, scene.Render(NativeBattleTypedFixture.RestoreBattle(snapshot), 320, 224).ToArray());
        }

        void VerifyContinuation(string name, BattleSnapshot snapshot)
        {
            Publish(name, snapshot);
            BattleSession first = NativeBattleTypedFixture.RestoreBattle(snapshot);
            first.AttachNativeEffectResourceResolver(effect => game.ReadNativeEffectCatalogForEffects([effect])[effect - 1]);
            BattleSession second = first.ForkForContinuation();
            second.AttachNativeEffectResourceResolver(effect => game.ReadNativeEffectCatalogForEffects([effect])[effect - 1]);
            first.Tick();
            second.Tick();
            NativeBattleCloudBombPresentationOwnership.AssertFrame(first.CaptureForContinuation(), native.MagicId);
            NativeBattleCloudBombPresentationOwnership.AssertFrame(second.CaptureForContinuation(), native.MagicId);
            if (control is not null && native.MagicId == 248)
            {
                NativeBattleCinematicCaptureAssertions.AssertFrame(first.CaptureForContinuation(), 248);
                NativeBattleCinematicCaptureAssertions.AssertFrame(second.CaptureForContinuation(), 248);
            }
            Assert.Equal(JsonSerializer.Serialize(first.CaptureForContinuation()), JsonSerializer.Serialize(second.CaptureForContinuation()));
            Assert.Equal(new BattleScenePresentation(assets, definition).Render(first, 320, 224).ToArray(), new BattleScenePresentation(assets, definition).Render(second, 320, 224).ToArray());
            Publish(name + "-next", first.CaptureForContinuation());
        }
    }

    internal static BattleDefinition CreateDefinition(GameAssets game, BattleAssets assets, int model, int level, int slot, NativeBattleAiDefinition installedAi, BattleNativeAction action, out NativeBattleGraphicsDefinition graphicsResources, ushort? selectedFormation = null)
    {
        BattleEncounter formation = Enumerable.Range(0, 1024).Select(assets.LoadEncounter).First(item => item.Slots.Any(enemy => enemy.ModelId == model));
        if (selectedFormation is ushort explicitFormation)
        {
            formation = assets.LoadEncounter(explicitFormation);
        }
        if (action.Command == 252 && action.MagicId is 17 or 18)
        {
            formation = Enumerable.Range(0, 1024).Select(assets.LoadEncounter).First(item => item.Slots.Any(enemy => enemy.ModelId == 91 && enemy.Slot == 2) && item.Slots.Any(enemy => enemy.ModelId == 74) && item.Slots.Any(enemy => enemy.ModelId == 73));
        }
        if (action.Command == 252 && action.MagicId == 248)
        {
            formation = Enumerable.Range(0, 1024).Select(assets.LoadEncounter).First(item => item.Enemies.Count == 3 && item.Enemies.All(enemy => enemy.ModelId == 71));
        }
        BattleEnemyPlacement placement = formation.Slots.First(enemy => enemy.ModelId == model);
        BattleStage stage = assets.LoadStage(formation.StageId);
        BattleEnemyNativeProjection stats = assets.ReadEnemyNativeStats(model).Project(level);
        bool allies = action.AttackType is 3 or 4 or 5 or 6 or 13 or 14;
        byte selector = allies ? (byte)200 : (byte)201;
        // Explicit one-action component. The selected original bank, sequence and kernel record are unchanged.
        // The short driver selects this bank slot once in INIT; it does not stand in for original story AI coverage.
        NativeBattleAiDefinition driver = installedAi with { Scripts = [[4, selector, 12, checked((byte)slot), 0], [0], [0], [0], [0]] };
        if (action.Command == 252)
        {
            byte controlSelector = action.MagicId == 110 ? (byte)205 : (byte)200;
            driver = installedAi with { Scripts = [[4, controlSelector, 30, checked((byte)action.MagicId), 0], [0], [0], [0], [0]] };
        }
        BattleCombatantDefinition[] actors =
        [
            new() { Id = "party", Name = "Squall", IsPlayer = true, ModelId = 0, WeaponId = 0, MaximumHp = 30000, CurrentHp = 30000, NativeStatusResistances = assets.ReadPlayerNativeStatusData(game.ReadNewGameCharacterVitals(), 0).Resistances.ToArray(), NativeDeathCount = 0 },
            new() { Id = "monster", Name = assets.ReadEnemyName(model), ModelId = model, SceneSlot = placement.Slot, Level = level, MaximumHp = stats.MaximumHp, CurrentHp = Math.Max(1, stats.MaximumHp / 2), Attack = stats.Strength, Defense = stats.Vitality, Magic = stats.Magic, Spirit = stats.Spirit, Speed = 1, ElementDefenses = stats.ElementDefenses.Select(value => (int)value).ToArray(), NativeStatusResistances = assets.ReadEnemyNativeStatusData(model).Resistances.ToArray(), Information246 = assets.ReadEnemyNativeInformation246(model), NativeCombatantFlags = assets.ReadEnemyNativeCombatantFlags(model), NativeAi = driver }
        ];
        if (selectedFormation is 20 or 26)
        {
            NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
            BattleCombatantDefinition zell = actors[0] with { Id = "party-1", Name = "Zell", ModelId = 1, WeaponId = 7, NativeStatusResistances = assets.ReadPlayerNativeStatusData(vitals, 1).Resistances.ToArray() };
            int guest = selectedFormation == 20 ? 6 : 5;
            BattleCombatantDefinition third = actors[0] with { Id = "party-2", Name = guest == 6 ? "Seifer" : "Selphie", ModelId = guest, WeaponId = guest == 6 ? 28 : vitals.Records[guest].Weapon, NativeStatusResistances = assets.ReadPlayerNativeStatusData(vitals, guest).Resistances.ToArray() };
            actors = [zell, actors[0], third, actors[1]];
        }
        if (selectedFormation == 180)
        {
            BattleCombatantDefinition ward = actors[0] with { Id = "party-1", Name = "Ward", ModelId = 10, WeaponId = 24 };
            BattleCombatantDefinition laguna = actors[0] with { Name = "Laguna", ModelId = 8 };
            BattleCombatantDefinition kiros = actors[0] with { Id = "party-2", Name = "Kiros", ModelId = 9, WeaponId = 7 };
            actors = [ward, laguna, kiros, actors[1]];
        }
        if (action.Command == 252 && action.MagicId == 110)
        {
            BattleEnemyPlacement wedge = formation.Slots.Single(enemy => enemy.ModelId == 73);
            BattleEnemyNativeProjection wedgeStats = assets.ReadEnemyNativeStats(73).Project(level);
            NativeBattleAiDefinition wedgeAi = assets.ReadEnemyAi(73, level) with { Scripts = [[0], [0], [0], [0], [0]] };
            // The original departure caller selects both active tower opponents with selector205.
            BattleCombatantDefinition companion = new() { Id = "companion", Name = assets.ReadEnemyName(73), ModelId = 73, SceneSlot = wedge.Slot, Level = level, MaximumHp = wedgeStats.MaximumHp, CurrentHp = wedgeStats.MaximumHp, Attack = wedgeStats.Strength, Defense = wedgeStats.Vitality, Magic = wedgeStats.Magic, Spirit = wedgeStats.Spirit, Speed = 1, ElementDefenses = wedgeStats.ElementDefenses.Select(value => (int)value).ToArray(), NativeStatusResistances = assets.ReadEnemyNativeStatusData(73).Resistances.ToArray(), Information246 = assets.ReadEnemyNativeInformation246(73), NativeCombatantFlags = assets.ReadEnemyNativeCombatantFlags(73), NativeAi = wedgeAi };
            actors = [actors[0], actors[1], companion];
        }
        if (action.Command == 252 && action.MagicId == 248)
        {
            foreach (BattleEnemyPlacement companionPlacement in formation.Enemies.Where(enemy => enemy.Slot != placement.Slot))
            {
                NativeBattleAiDefinition companionAi = assets.ReadEnemyAi(model, level) with { Scripts = [[0], [0], [0], [0], [0]] };
                BattleCombatantDefinition companion = actors[1] with { Id = $"companion-{companionPlacement.Slot}", SceneSlot = companionPlacement.Slot, NativeAi = companionAi };
                actors = [.. actors, companion];
            }
        }
        if (action.Command == 252 && action.MagicId is 17 or 18)
        {
            List<BattleCombatantDefinition> tower = [];
            foreach (BattleEnemyPlacement towerPlacement in formation.Slots.Where(enemy => enemy.Slot < 2).OrderBy(enemy => enemy.Slot))
            {
                int towerModel = towerPlacement.ModelId;
                BattleEnemyNativeProjection towerStats = assets.ReadEnemyNativeStats(towerModel).Project(level);
                NativeBattleAiDefinition towerAi = assets.ReadEnemyAi(towerModel, level) with { Scripts = [[0], [0], [0], [0], [0]] };
                tower.Add(new() { Id = $"tower-{towerPlacement.Slot}", Name = assets.ReadEnemyName(towerModel), ModelId = towerModel, SceneSlot = towerPlacement.Slot, Level = level, MaximumHp = towerStats.MaximumHp, CurrentHp = towerStats.MaximumHp, Attack = towerStats.Strength, Defense = towerStats.Vitality, Magic = towerStats.Magic, Spirit = towerStats.Spirit, Speed = 1, ElementDefenses = towerStats.ElementDefenses.Select(value => (int)value).ToArray(), NativeStatusResistances = assets.ReadEnemyNativeStatusData(towerModel).Resistances.ToArray(), Information246 = assets.ReadEnemyNativeInformation246(towerModel), NativeCombatantFlags = assets.ReadEnemyNativeCombatantFlags(towerModel), NativeAi = towerAi });
            }
            // Keep the original tower physical allocation order for the fixed camera reference50.
            actors = [actors[0], .. tower, actors[1]];
        }
        if (action.MagicId is 17 or 18 or 42)
        {
            NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
            BattleCombatantDefinition zell = new() { Id = "party-1", Name = "Zell", IsPlayer = true, ModelId = 1, WeaponId = vitals.Records[1].Weapon, MaximumHp = 30000, CurrentHp = 30000, NativeCharacterFlag100 = assets.ReadCharacterNativeConditionFlag100(1), NativeStatusResistances = assets.ReadPlayerNativeStatusData(vitals, 1).Resistances.ToArray(), NativeDeathCount = 0 };
            int thirdCharacter = action.MagicId is 17 or 18 ? 5 : 2;
            BattleCombatantDefinition third = new() { Id = "party-2", Name = thirdCharacter == 5 ? "Selphie" : "Irvine", IsPlayer = true, ModelId = thirdCharacter, WeaponId = vitals.Records[thirdCharacter].Weapon, MaximumHp = 30000, CurrentHp = 30000, NativeCharacterFlag100 = assets.ReadCharacterNativeConditionFlag100(thirdCharacter), NativeStatusResistances = assets.ReadPlayerNativeStatusData(vitals, thirdCharacter).Resistances.ToArray(), NativeDeathCount = 0 };
            actors = [actors[0], zell, third, .. actors.Skip(1)];
        }
        BattleDefinition baseline = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, 0, 116, out _);
        string? stackProfile = Environment.GetEnvironmentVariable("MEMORIA_FF8_MONSTER_STACK_PROFILE");
        if (stackProfile is not null)
        {
            NativeBattleExecutionStack selected = JsonSerializer.Deserialize<NativeBattleExecutionStack>(File.ReadAllBytes(stackProfile))!;
            selected.Validate();
            NativeBattleRetainedMemory retained = baseline.NativeRetainedMemory!;
            baseline = baseline with { NativeRetainedMemory = retained with { EffectMemory = retained.EffectMemory! with { ExecutionStack = selected } } };
        }
        graphicsResources = assets.ReadNativeGraphicsDefinition(actors, game.ReadNativeBattleGraphicsRules(), formation);
        return baseline with
        {
            NativeBattleSpeed = game.ReadNewGameInputConfiguration().NativeBattleSpeedByte,
            NativeClockRules = assets.ReadNativeClockRules(),
            Combatants = actors,
            EncounterId = formation.Id,
            StageId = formation.StageId,
            GuardianForces = [],
            ActionDefinitions = assets.ActionDefinitions.ToArray(),
            NativeGlobalMessages = assets.ReadNativeGlobalBattleMessages(),
            NativeFieldBattleMode = 0,
            NativeEffectCatalog = game.ReadNativeEffectCatalogForEffects(action.MagicId == 0 ? [] : [action.MagicId]),
            NativeStageSource = stage.NativeSource,
            NativeStageCameraBank = stage.NativeCameraBank,
            NativeStageCameraSelectors = [formation.PrimaryCamera, formation.AlternativeCamera],
            NativeStageCameraControl = stage.NativeCameraControl
        };
    }
}
