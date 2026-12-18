using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverGameplayProfileTests
{
    [Fact]
    public void MixedBattleUsesTheRestoredOriginProfileWhileModDiscoveryIsLocked()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets assets = new(ff8Root!);
        using BattleAssets battleAssets = new(ff8Root!);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        string root = Path.Combine(TestResources.ArtifactDirectory, Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        string statusPayload = StatusModPublicationTests.WritePackage(mods);
        string gameplayDirectory = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(statusPayload))!, "gameplay");
        Directory.CreateDirectory(gameplayDirectory);
        NativeCharacterVitals installed = assets.ReadNewGameCharacterVitals();
        byte weapon = installed.Records[0].Weapon;
        byte reserveWeapon = checked((byte)battleAssets.WeaponDefinitions.First(definition => definition.CharacterId == 1 && definition.Id != installed.Records[1].Weapon).Id);
        const byte alternateWeapon = 2;
        File.WriteAllText(Path.Combine(gameplayDirectory, "rules.json"), JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            equipmentStatBonuses = new[]
            {
                new { characterId = 0, weaponId = weapon, stat = "HitPoints", amount = 321 },
                new { characterId = 0, weaponId = alternateWeapon, stat = "HitPoints", amount = 900 },
                new { characterId = 1, weaponId = reserveWeapon, stat = "HitPoints", amount = 900 }
            }
        }));
        ModDirectories locations = new(mods, [mods], mods, mods);
        using GameResourceHost shared = new(ff8Root!, root, watch: false, modLocations: locations, startupDifficulty: BattleDifficulty.Normal);
        scene.ConfigureEnemyIntegrationMods(mods, locations);
        scene.UseSharedOriginGameplayResources(shared);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, root);

        // Exercise the full weapon upgrade bonus at the original guest's level.
        Ff7SessionSave endgame = initial.Capture();
        Ff7CharacterState cloud = endgame.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record[1] = 99;
        record[29] = 28;
        endgame = endgame with { Progress = endgame.Progress with { Characters = endgame.Progress.Characters.Select(character => character.Id == 0 ? cloud with { Level = 99, NativeRecord = record } : character).ToArray() } };
        CombinedSessionSave standalone = new() { ActiveGame = SessionGame.Ff7, Ff7 = endgame };
        scene.Continue(standalone);
        Assert.Null(scene.OriginGameplayResources);

        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        CombinedSessionSave normal = standalone with { Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, Mappings = CharacterMappingAssociations.Assign([], 0, 0) };
        scene.Continue(normal);
        Assert.Same(shared, scene.OriginGameplayResources);
        scene.PrepareMappedCombatForSwitch();
        NativeCharacterVitals unmodified = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        using (GameAssets selectedAssets = new(ff8Root!, resources: shared.Resources, modelOverrides: shared))
        {
            NativeCharacterVitals selected = document.RestoreCharacterVitals(selectedAssets.ReadNewGameCharacterVitals());
            ushort expectedHp = CrossoverGuestRecord.MaximumHitPoints(selected, 0, 0);
            Assert.True(expectedHp > CrossoverGuestRecord.MaximumHitPoints(unmodified, 0, 0));
            Assert.Equal(expectedHp, scene.Session!.GuestFieldVitals!.Read().MaximumHp);
            Assert.Equal(selected.CharacterLevel(selected.Records[0]), scene.Session.ReadGuestRosterLevel!(0));
            BattlefieldLoadoutRegression(selectedAssets, selected, expectedHp);
            CrossoverSuspendedGuestState owner = new(normal);
            CrossoverGuestFieldVitals guests = new(owner, scene.Capture().GetMixedCombatBindings(), selectedAssets.ReadNewGameCharacterVitals, () => selectedAssets);
            NativeCharacterVitals passives = selected.AcquireGuardianForce(5).TeachGuardianForceAbility(5, 80).TeachGuardianForceAbility(5, 81);
            foreach (Ff7GuestEncounterRate rate in new[] { Ff7GuestEncounterRate.None, Ff7GuestEncounterRate.Half, Ff7GuestEncounterRate.Normal })
            {
                owner.Commit(owner.Revision, document with { Characters = GameplaySaveCharacters.Capture(passives) });
                Assert.Equal(rate, guests.EncounterRate);
                passives = passives.SetGuardianForcePassiveAbilityEnabled(5, rate == Ff7GuestEncounterRate.None ? 81 : 80, false);
            }
        }
        shared.RequestGameplayDifficulty(BattleDifficulty.Hardcore);
        scene.Continue(normal);
        GameResourceHost previousProfile = Assert.IsType<GameResourceHost>(scene.OriginGameplayResources);
        Assert.NotSame(shared, previousProfile);
        Assert.True(previousProfile.HasStableGameplayDifficulty(BattleDifficulty.Normal));
        Ff7Session previous = scene.Session!;

        var progression = document.Progression!;
        var rules = progression.Rules;
        GameplayPreferences preferences = (rules.Preferences with { Difficulty = BattleDifficulty.Hardcore }).NormalizeForDifficulty();
        document = document with { Progression = progression with { Rules = rules with { Preferences = preferences } } };
        document = UseAlternateWeapon(document);
        NativeCharacterVitals partyWithReserve = document.RestoreCharacterVitals(installed);
        ushort reserveHp = checked((ushort)(partyWithReserve.GetMagicMaximumHitPoints(1) + 100));
        partyWithReserve = partyWithReserve.WithSavedHitPoints(1, reserveHp) with { CombatParty = [0, 1, 255] };
        document = document with
        {
            Characters = GameplaySaveCharacters.Capture(partyWithReserve),
            BattleLoadouts = document.BattleLoadouts! with { Characters = document.BattleLoadouts.Characters.Add(1, new() { WeaponId = reserveWeapon }) }
        };
        payload.SetLength(0);
        GameplaySaveCodec.Write(payload, document);
        CombinedSessionSave mixed = normal with { Ff8Payload = payload.ToArray() };
        using (IDisposable capture = Assert.IsAssignableFrom<IDisposable>(ModDirectoryResourceLease.TryAcquireGenerationCapture(mods)))
        {
            Assert.Throws<IOException>(() => scene.Continue(mixed));
            Assert.Same(previous, scene.Session);
            Assert.Equal(normal.Ff8Payload, scene.Capture().Ff8Payload);
            Assert.Same(previousProfile, scene.OriginGameplayResources);
        }

        scene.Continue(mixed);
        GameResourceHost hardcore = Assert.IsType<GameResourceHost>(scene.OriginGameplayResources);
        Assert.True(hardcore.HasGameplayDifficulty(BattleDifficulty.Hardcore));
        Assert.True(shared.HasGameplayDifficulty(BattleDifficulty.Normal));
        Assert.True(shared.Mods.HardcoreModeRequested);
        scene.PrepareMappedCombatForSwitch();
        Ff7Session session = scene.Session!;
        ushort fieldMaximumHp = session.GuestFieldVitals!.Read().MaximumHp;
        using RenderTarget2D target = device.CreateTarget(640, 480);
        using (IDisposable capture = Assert.IsAssignableFrom<IDisposable>(ModDirectoryResourceLease.TryAcquireGenerationCapture(mods)))
        {
            hardcore.Mods.RequestRefresh();
            AdmitEncounter(session);
            Assert.NotNull(session.BeginGuestFieldEntry);
            CombinedSessionSave entered = scene.Capture();
            AssertMissingBattleOwner(entered, "Vitals");
            CrossoverMixedBattleSnapshot snapshot = Assert.IsType<CrossoverMixedBattleSnapshot>(JsonSerializer.Deserialize<CrossoverMixedBattleSnapshot>(entered.MixedBattlePayload!));
            Assert.Equal(50, Assert.Single(snapshot.StatusStatModifiers!.Value, rule => rule.Stat == BattleStatId.Vitality).Value);
            Assert.Equal(alternateWeapon, snapshot.Vitals.MaximumHpWeapon);
            Assert.Equal(fieldMaximumHp, snapshot.Vitals.MaximumHp);
            Assert.Equal(100, Assert.Single(snapshot.StatPolicies).WeaponUpgradePercent);

            scene.Continue(entered);
            Assert.Same(hardcore, scene.OriginGameplayResources);
            Draw();
            CrossoverMixedBattleSnapshot restored = Assert.IsType<CrossoverMixedBattleSnapshot>(JsonSerializer.Deserialize<CrossoverMixedBattleSnapshot>(scene.Capture().MixedBattlePayload!));
            Assert.Equal(snapshot.StatusStatModifiers.Value.ToArray(), restored.StatusStatModifiers!.Value.ToArray());
            Assert.Equal(snapshot.Vitals, restored.Vitals);
            Assert.Equal(snapshot.StatPolicies[0].JunctionScales.ToArray(), restored.StatPolicies[0].JunctionScales.ToArray());
            Assert.Equal(100, restored.StatPolicies[0].JunctionRank);
            Assert.Equal(900, restored.EquipmentStatBonuses!.Bonus(0, alternateWeapon, NativeEquipmentBonusStat.HitPoints));
            Assert.Equal(snapshot.Vitals.MaximumHp, scene.Session!.Battle!.GuestProjection!.MaximumHp);
            ushort legacyMaximumHp = document.RestoreCharacterVitals(installed).GetMagicMaximumHitPoints(0);
            Assert.True(legacyMaximumHp < snapshot.Vitals.MaximumHp);
            CheckBattleSettlement(entered, snapshot, snapshot.Vitals.MaximumHp, legacy: false);
            CheckBattleSettlement(entered, snapshot, legacyMaximumHp, legacy: true);
        }
        CheckMultipleGuests();

        scene.StartNewGame();
        Assert.Null(scene.OriginGameplayResources);
        Assert.Null(scene.Capture().Ff8Payload);

        GameplaySaveComponentDocument UseAlternateWeapon(GameplaySaveComponentDocument source)
        {
            return source with { BattleLoadouts = new() { Characters = ImmutableSortedDictionary<int, BattleCharacterLoadoutOverride>.Empty.Add(0, new() { WeaponId = alternateWeapon }) } };
        }

        void BattlefieldLoadoutRegression(GameAssets selectedAssets, NativeCharacterVitals selected, ushort priorHp)
        {
            const int cure = 21;
            NativeCharacterVitals stocked = selected.ChangeMagicStock(0, cure, 2 - selected.GetMagicCount(0, cure), MagicOperationReason.ScriptReward, out _);
            GameplaySaveComponentDocument assigned = UseAlternateWeapon(document) with { Characters = GameplaySaveCharacters.Capture(stocked) };
            LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(selectedAssets);
            ushort equippedHp = catalog.ReadStatRules(selected, 0, alternateWeapon).Project(selected.GetMagicInventory(0), selected.Records[0].Growth).MaximumHp;
            Assert.True(equippedHp > priorHp);
            CrossoverSuspendedGuestState owner = new(normal);
            CrossoverGuestFieldVitals vitals = new(owner, [new(0, 0)], selectedAssets.ReadNewGameCharacterVitals, () => selectedAssets);
            Assert.Equal(priorHp, vitals.Read().MaximumHp);
            owner.Commit(owner.Revision, owner.Read() with { BattleLoadouts = assigned.BattleLoadouts });
            Assert.Equal(equippedHp, vitals.Read().MaximumHp);
            scene.Continue(CrossoverSaveAdapter.WithFf8(normal, assigned));
            Ff7Session host = scene.Session!;
            byte[] nativeRecord = host.Progress.Characters.Single(character => character.Id == 0).NativeRecord.ToArray();
            Assert.Equal(equippedHp, host.GuestFieldVitals!.Read().MaximumHp);
            Assert.True(host.Host.Execute(new(1L << 59, 0, 7, 0, new FieldPartyRecovery())).Completed);
            Assert.Equal(equippedHp, host.GuestFieldVitals.Read().Hp);
            Assert.True(host.Host.Execute(new((1L << 59) + 1, 0, 7, 0, new FieldHitPointCommand(0, 1, Subtract: true))).Completed);
            Assert.Equal(equippedHp - 1, host.GuestFieldVitals.Read().Hp);
            FieldHostRequest menuRequest = new(1L << 40, host.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(9, 0));
            Assert.True(host.Host.Execute(menuRequest).Completed);
            scene.Update(new GameTime(), default);
            MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
            Assert.True(host.Host.Execute(new((1L << 59) + 2, 0, 7, 0, new FieldItemCommand(512))).Completed);
            int potions = Ff7NativeInventory.Quantity(host.Progress.Inventory, 0);
            Assert.True(host.TryUseFieldItem(0, 0));
            Assert.Equal(potions - 1, Ff7NativeInventory.Quantity(host.Progress.Inventory, 0));
            Assert.Equal(equippedHp, host.GuestFieldVitals.Read().Hp);
            Assert.True(host.Host.Execute(new((1L << 59) + 3, 0, 7, 0, new FieldHitPointCommand(0, 1, Subtract: true))).Completed);

            menu.SelectEntry("main", "switch-party-menu");
            menu.Navigate(MenuInput.Confirm);
            MenuController guestMenu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
            Assert.Equal(equippedHp, Assert.Single(guestMenu.Data.Characters, character => character.InParty).MaximumHp);
            guestMenu.Open("magic-use");
            guestMenu.Execute(new MenuAction("select-magic", $"magic-0-{cure}"));
            guestMenu.Execute(new MenuAction("magic-use", TargetId: "character-0"));
            Assert.Equal(equippedHp, host.GuestFieldVitals.Read().Hp);
            CombinedSessionSave healed = scene.Capture();
            using MemoryStream serialized = new();
            CombinedSessionCodec.Write(serialized, healed);
            serialized.Position = 0;
            scene.Continue(CombinedSessionCodec.Read(serialized));
            Assert.Equal(equippedHp, scene.Session!.GuestFieldVitals!.Read().Hp);
            Assert.Equal(nativeRecord, scene.Session.Progress.Characters.Single(character => character.Id == 0).NativeRecord);
            GameplaySaveComponentDocument recovered = CrossoverSaveAdapter.ReadFf8(scene.Capture());
            Assert.Equal(1, recovered.RestoreCharacterVitals(selectedAssets.ReadNewGameCharacterVitals()).GetMagicCount(0, cure));
            Assert.Equal(assigned.Economy.Items, recovered.Economy.Items);
            Assert.Equal(weapon, recovered.Characters.Records[0].Weapon);
            Assert.Equal(alternateWeapon, recovered.BattleLoadouts?.ResolveWeaponId(0));
            GameplayPreferences preferences = recovered.Progression!.Rules.Preferences;
            GameplaySaveComponentDocument converted = CrossoverGuestGameplayPreferences.Apply(recovered, selectedAssets.ReadNewGameCharacterVitals(), preferences with { SharedMagicStock = !preferences.SharedMagicStock });
            Assert.Equal(equippedHp, converted.Characters.Records[0].HitPoints.Minimum);
        }

        void CheckBattleSettlement(CombinedSessionSave entered, CrossoverMixedBattleSnapshot snapshot, ushort maximumHp, bool legacy)
        {
            Ff7BattleSnapshot battle = entered.Ff7!.Battle!;
            Ff7BattleGuestVitalsBinding binding = snapshot.Vitals;
            if (legacy)
            {
                binding = binding with { MaximumHpWeapon = null, MaximumHp = maximumHp, InitialHp = Math.Min(binding.InitialHp, maximumHp) };
                snapshot = snapshot with { EquipmentStatBonuses = null, StatPolicies = default };
            }
            Ff7BattleActorState[] actors = battle.Actors.Select(actor => actor.Actor.Slot == binding.HostSlot
                ? actor with { Actor = actor.Actor with { HitPoints = maximumHp, MaxHitPoints = maximumHp } }
                : actor.Actor.Slot >= 4 ? actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = actor.Actor.Statuses | 1 } } : actor).ToArray();
            Ff7BattleSnapshot terminal = battle with
            {
                GuestVitals = binding,
                GuestProjection = battle.GuestProjection! with { MaximumHp = maximumHp },
                Actors = actors,
                Outcome = Ff7BattleOutcome.Victory,
                TerminalFrames = 30
            };
            CombinedSessionSave saved = entered with { Ff7 = entered.Ff7 with { Battle = terminal }, MixedBattlePayload = JsonSerializer.SerializeToUtf8Bytes(snapshot with { Vitals = binding }) };
            using MemoryStream serialized = new();
            CombinedSessionCodec.Write(serialized, saved);
            serialized.Position = 0;
            scene.Continue(CombinedSessionCodec.Read(serialized));
            Draw();
            Ff7Session host = scene.Session!;
            Ff7BattleSession restored = host.Battle!;
            Assert.Equal(maximumHp, restored.GuestProjection!.MaximumHp);
            for (int tick = 0; tick < 600 && !restored.ResultReady; tick++)
            {
                host.AdvanceTick(false);
            }
            Assert.True(restored.ResultReady);
            const BindingFlags privateMember = BindingFlags.Instance | BindingFlags.NonPublic;
            Func<Ff7BattleSession, bool> settle = typeof(Ff7Scene).GetMethod("TrySettleMixedBattle", privateMember)!.CreateDelegate<Func<Ff7BattleSession, bool>>(scene);
            Assert.True(settle(restored));
            CombinedSessionSave result = scene.Capture();
            Assert.Equal(maximumHp, Assert.Single(result.GuestBattleSettlements!).SettledHp);
            GameplaySaveCharacters recovered = CrossoverSaveAdapter.ReadFf8(result).Characters;
            Assert.Equal(maximumHp, recovered.Records[0].HitPoints.Minimum);
            Assert.Equal(reserveHp, recovered.Records[1].HitPoints.Minimum);
            Assert.Equal(document.Characters.Records[1].Experience, recovered.Records[1].Experience);
        }

        void CheckMultipleGuests()
        {
            using Ff7Session native = Ff7Session.Restore(installation, mixed.Ff7!);
            Assert.True(native.Host.Execute(new(1L << 59, 0, 7, 0, new FieldPartyCommand(FieldPartyOperation.Replace, 0, 1))).Completed);
            scene.Continue(mixed with { Ff7 = native.Capture(), Mappings = CharacterMappingAssociations.Assign(mixed.Mappings, 1, 1) });
            scene.PrepareMappedCombatForSwitch();
            Ff7Session host = scene.Session!;
            var before = host.GuestFieldVitals!.ReadAll();
            AdmitEncounter(host);
            CombinedSessionSave entered = scene.Capture();
            AssertMissingBattleOwner(entered, "SharedActions");
            CrossoverMixedBattlePartySnapshot party = Assert.IsType<CrossoverMixedBattlePartySnapshot>(JsonSerializer.Deserialize<CrossoverMixedBattlePartySnapshot>(entered.MixedBattlePayload!));
            Assert.Equal(900, party.EquipmentStatBonuses!.Bonus(0, alternateWeapon, NativeEquipmentBonusStat.HitPoints));
            Assert.Equal(before.Select(guest => guest.MaximumHp), party.Guests.Select(guest => guest.Vitals.MaximumHp));
            Assert.Equal(new byte?[] { alternateWeapon, reserveWeapon }, party.Guests.Select(guest => guest.Vitals.MaximumHpWeapon));
            using MemoryStream serialized = new();
            CombinedSessionCodec.Write(serialized, entered);
            serialized.Position = 0;
            scene.Continue(CombinedSessionCodec.Read(serialized));
            Draw();
            Assert.Equal(party.Guests.Select(guest => guest.Vitals), scene.Session!.Battle!.GuestVitalsBindings);
        }

        void AdmitEncounter(Ff7Session host)
        {
            host.Host.StartEncounter(new(host.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(364)), 0);
            Draw();
            TimeSpan step = TimeSpan.FromMilliseconds(250);
            for (int frame = 1; frame <= 16 && scene.IsBattleEntryTransitionActive; frame++)
            {
                scene.Update(new GameTime(step * frame, step), default);
            }
            Assert.False(scene.IsBattleEntryTransitionActive);
            Draw();
        }

        void AssertMissingBattleOwner(CombinedSessionSave entered, string owner)
        {
            JsonObject snapshot = JsonNode.Parse(entered.MixedBattlePayload!)!.AsObject();
            Assert.True(snapshot.Remove(owner));
            CombinedSessionSave incomplete = entered with { MixedBattlePayload = JsonSerializer.SerializeToUtf8Bytes(snapshot) };
            using Ff7Session cold = Ff7Session.Restore(installation, incomplete.Ff7!);
            Assert.Throws<InvalidDataException>(() => new CrossoverMixedBattle(ff8Root!, incomplete, cold.Battle!));
        }

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new Rectangle(0, 0, 640, 480));
            device.Device.SetRenderTarget(null);
            Assert.Null(scene.Error);
        }
    }
}

internal static class Ff7ProfileTestResources
{
    internal static MenuController OpenFieldMenu(Ff7Scene scene, SpriteBatch batch, string gameDirectory, CombinedSessionSave source)
    {
        Configure(scene, gameDirectory);
        scene.ConfigureCharacterIdentity(gameDirectory);
        scene.ConfigureSharedDialogueDefaults(batch, gameDirectory, Path.Combine(TestResources.ArtifactDirectory, Guid.NewGuid().ToString("N")));
        scene.Continue(source);
        Ff7Session session = scene.Session!;
        FieldHostRequest request = new(1L << 40, session.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(9, 0));
        Assert.True(session.Host.Execute(request).Completed);
        scene.Update(new GameTime(), default);
        return Assert.IsType<MenuController>(scene.ActivePlayerMenu);
    }

    internal static void Configure(Ff7Scene scene, string gameDirectory)
    {
        string root = Path.Combine(TestResources.ArtifactDirectory, Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        ModDirectories locations = new(mods, [mods], mods, mods);
        scene.ConfigureEnemyIntegrationMods(mods, locations);
        scene.OpenOriginGameplayResources = difficulty => new(gameDirectory, root, watch: false, modLocations: locations, startupDifficulty: difficulty, waitForStartupCapture: false);
    }
}
