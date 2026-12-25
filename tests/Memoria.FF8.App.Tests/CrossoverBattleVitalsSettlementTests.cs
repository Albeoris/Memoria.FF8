using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Memoria.FF7.Resources;
using Memoria.FF7.Events;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverBattleVitalsSettlementTests(ITestOutputHelper output)
{
    [Fact]
    public void TerminalDefeatRetainsDormantRowAndStatusWhileScriptedDefeatPublishesThem()
    {
        byte[] record = new byte[132];
        Ff7CharacterState dormant = new(0, "Cloud", 7, 0, 100, 50, record);
        Ff7BattleAiActor battleRow = new(0, Ff7NativeBattleStatuses.Fury, 0x48, 0, 0, 0, 100);
        string original = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(dormant)));
        Assert.Equal(original, CrossoverBattleVitalsSettlement.ExpectedCharacterHash(dormant, battleRow, publishHostVitals: false));
        Assert.NotEqual(original, CrossoverBattleVitalsSettlement.ExpectedCharacterHash(dormant, battleRow));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 5)]
    public void Mixed_reward_preview_uses_guest_junction_edits_admitted_to_the_battle(bool convert, int shown)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root) && Directory.Exists(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        using Ff7Session session = Ff7Session.NewGame(installation);
        session.SetFullCombatEnabled(true);
        session.Host.StartEncounter(new(session.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(303)), 0);
        Ff7BattleSession host = Assert.IsType<Ff7BattleSession>(session.Battle);
        NativeCharacterVitals starting = game.ReadNewGameCharacterVitals().AcquireGuardianForce(0);
        NativeStatCurve curve = starting.Definitions.GuardianForces[0];
        byte nextLevel = checked((byte)(NativeStatDefinitions.Level(starting.GuardianForces[0].Experience, curve) + 1));
        starting.GuardianForces[0] = starting.GuardianForces[0] with { Experience = NativeStatDefinitions.ExperienceForLevel(nextLevel, curve) - 1 };
        NativeGuardianForceAbility learning = starting.GuardianForceAbilities(0).First(ability => !ability.Learned && ability.RequiredPoints > 1);
        starting = starting.SelectGuardianForceLearning(0, learning.Ability).AwardGuardianForceAbilityPoints(0, checked((ushort)(learning.RequiredPoints - 1)));
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(starting) };
        CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff7, Ff7 = session.Capture(), MixedCombat = new(0, 0) }, document);
        CrossoverSuspendedGuestState guests = new(envelope);
        NativeCharacterVitals edited = guests.ReadFieldVitals(game.ReadNewGameCharacterVitals, game).DeepCopy();
        int row = edited.FindPhysicalRow(0);
        Assert.Equal(0u, edited.Records[row].Junction.GuardianForces);
        edited.Records[row] = edited.Records[row] with { Junction = edited.Records[row].Junction with { GuardianForces = 1 } };
        guests.Commit(guests.Revision, guests.Read() with { Characters = GameplaySaveCharacters.Capture(edited) });
        Assert.Equal(0u, CrossoverSaveAdapter.ReadFf8(envelope).Characters.Records[row].Junction.GuardianForces);

        CombinedSessionSave admitted = guests.Capture(envelope) with { GuestExperienceRemainders = ImmutableDictionary<int, decimal>.Empty.Add(0, 0.95m) };
        using CrossoverMixedBattleResources resources = new(ff8Root!, null, null);
        using CrossoverMixedBattle mixed = new(resources.Acquire(), admitted, host, originDocument: guests.Read(), experienceCurve: convert ? new(0, 1) : null, guardianExperienceCurve: convert ? new(0, 500) : null);
        Ff7BattleReward reward = new(0, 1, 19, []) { Ff8AbilityPoints = 4 };
        string before = JsonSerializer.Serialize(guests.Read());
        byte[] mixedBefore = mixed.Capture();
        CrossoverGuestBattleRewardPreview preview = mixed.PreviewRewards(reward);
        Ff7BattleReward largerReward = reward with { Experience = 28 };
        Assert.Equal(convert ? 3 : 2, Assert.Single(mixed.PreviewRewards(largerReward).Guardians).Level);
        Assert.Equal(4, preview.GuardianAbilityPoints);
        Assert.Equal($"Semantic   +{shown} EXP", Assert.Single(preview.CharacterRows));
        if (convert)
        {
            Assert.Equal("Semantic   +500 EXP   Lv 7 → 8", Assert.Single(mixed.PreviewRewards(reward with { Experience = 122 }).CharacterRows));
        }
        Ff7GuardianResultRow guardian = Assert.Single(preview.Guardians);
        Assert.Equal(game.ReadNameDefault(GameNames.GuardianForceSubject(0)), guardian.Name);
        Assert.Equal(nextLevel, guardian.Level);
        Assert.True(guardian.LeveledUp);
        Assert.Equal(learning.Ability, Assert.Single(guardian.LearnedAbilities));
        Assert.Null(guardian.AbilityPoints);
        Assert.Equal(before, JsonSerializer.Serialize(guests.Read()));
        Assert.Equal(mixedBefore, mixed.Capture());

        CombinedSessionSave saved = admitted with { Ff7 = session.Capture(), MixedBattlePayload = mixed.Capture() };
        using Ff7Session reopened = Ff7Session.Restore(installation, saved.Ff7!);
        using CrossoverMixedBattle cold = new(resources.Acquire(), saved, reopened.Battle!, experienceCurve: convert ? null : new(0, 1), guardianExperienceCurve: convert ? null : new(0, 500));
        CrossoverGuestBattleRewardPreview restored = cold.PreviewRewards(reward);
        Assert.Equal(convert ? 3 : 2, Assert.Single(cold.PreviewRewards(largerReward).Guardians).Level);
        Assert.Equal(JsonSerializer.Serialize(preview), JsonSerializer.Serialize(restored));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Mixed_battle_uses_saved_dress_and_effective_weapon_across_admission_and_private_restore(bool foreignStyle, bool editedGeometry)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        using BattleAssets assets = new(ff8Root!);
        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        int row = installed.FindPhysicalRow(0);
        const byte dress = 1;
        byte weapon = foreignStyle ? checked((byte)assets.WeaponDefinitions.First(definition => definition.CharacterId == 2).Id) : (byte)2;
        GameState nativeState = new()
        {
            CharacterVitals = installed,
            CharacterAppearance = game.ReadNewGameCharacterAppearance().SetDressAtRow(checked((byte)row), dress),
            BattleLoadouts = new() { Characters = ImmutableSortedDictionary<int, BattleCharacterLoadoutOverride>.Empty.Add(0, new() { WeaponId = weapon }) }
        };
        BattleCombatantDefinition control = Assert.Single(BattlePartyProjection.Create(nativeState, null, LiveMenuCatalog.ReadInstalled(game), assets, [checked((byte)row)]));
        Assert.Equal((int)dress, control.Costume);
        Assert.Equal((int)weapon, control.WeaponId);
        BattleModel body = assets.LoadPlayerForWeapon(0, control.Costume, weapon);
        Assert.NotEqual(assets.LoadPlayer(0).Name, body.Name);
        IModelOverrideSource? overrides = editedGeometry ? new TestBattleGeometryOverride(body.Name) : null;
        BattleModel nativeWeapon = Assert.IsType<BattleModel>(assets.ResolvePlayerRenderWeapon(0, weapon, body));

        GameplaySaveComponentDocument defaults = GameplaySaveSessionLoaderTests.Document(game, world: false);
        GameplaySaveProgression progression = defaults.Progression!;
        GameplaySaveComponentDocument document = defaults with
        {
            Characters = GameplaySaveCharacters.Capture(installed),
            BattleLoadouts = nativeState.BattleLoadouts,
            Progression = progression with { Collections = progression.Collections with { Dresses = nativeState.CharacterAppearance!.Records.Select(appearance => appearance.Dress).ToArray() } }
        };
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        using Ff7Session original = Ff7Session.NewGame(installation);
        original.SetRandomEncountersEnabled(false);
        original.SetFullCombatEnabled(true);
        for (int tick = 0; tick < 4500 && original.Battle is null; tick++)
        {
            StepOpening(original, tick);
        }
        Ff7BattleSession host = Assert.IsType<Ff7BattleSession>(original.Battle);
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff7 = original.Capture(), Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, MixedCombat = new(0, 0) };
        CrossoverFf8BattleKit projected = CrossoverFf8BattleKit.Read(installed, assets, 0, source: document);
        Assert.Equal(control.NativeAttack!.RawRecord.ToArray(), projected.Attack.RawRecord.ToArray());
        Assert.Equal(control.Hit, projected.Stats.Hit);
        Assert.Equal(control.NativeAttack.Power, projected.Attack.Power);
        Assert.Equal(control.WeaponProfile, projected.WeaponProfile);
        Assert.Equal(!foreignStyle, projected.HasGunblade);
        Assert.Null(projected.AttackLoadoutUnsupportedReason);
        using CrossoverMixedBattle mixed = new(ff8Root!, source, host, originModelOverrides: overrides);
        mixed.Actions.ReprojectWorkingKit();
        AssertEquipment(mixed);

        CrossoverMixedBattleSnapshot saved = JsonSerializer.Deserialize<CrossoverMixedBattleSnapshot>(mixed.Capture())!;
        Assert.NotNull(saved.RewardGrowth);
        CombinedSessionSave retained = source with { Ff7 = original.Capture(), MixedBattlePayload = JsonSerializer.SerializeToUtf8Bytes(saved with { RewardGrowth = null }) };
        using Ff7Session cold = Ff7Session.Restore(installation, retained.Ff7!);
        using CrossoverMixedBattle restored = new(ff8Root!, retained, cold.Battle!, originModelOverrides: overrides);
        AssertEquipment(restored);

        CrossoverGunbladeHostSnapshot oldSnapshot = mixed.Attack.Capture() with { Equipment = null, UsesEffectiveEquipment = false };
        CrossoverFf8BattleKit legacy = CrossoverFf8BattleKit.Read(installed, assets, 0, row, document, oldSnapshot);
        Assert.Equal((byte)0, legacy.Costume);
        Assert.Equal(installed.GetBattleWeapon(row), legacy.Weapon);

        if (foreignStyle)
        {
            CrossoverGunbladeHostSnapshot oldStyle = oldSnapshot with { Equipment = new(dress, installed.GetBattleWeapon(row)) };
            CrossoverFf8BattleKit retainedLegacy = CrossoverFf8BattleKit.Read(installed, assets, 0, row, document, oldStyle);
            Assert.Equal(installed.GetBattleWeapon(row), retainedLegacy.Weapon);
            Assert.NotNull(retainedLegacy.AttackLoadoutUnsupportedReason);
            Ff7BattleSession battle = restored.Host;
            for (int tick = 0; tick < 2000 && battle.ReadyPlayer != 0; tick++)
            {
                battle.Advance();
            }
            Assert.Equal(0, battle.ReadyPlayer);
            int target = battle.Actors.First(actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints != 0).Actor.Slot;
            Assert.True(battle.SubmitGuestAttack(0, target));
            for (int tick = 0; tick < 2000 && restored.Attack.Invocation is null; tick++)
            {
                battle.Advance();
            }
            Assert.NotNull(restored.Attack.Invocation);
            CombinedSessionSave inFlight = retained with { Ff7 = cold.Capture(), MixedBattlePayload = restored.Capture() };
            using Ff7Session restoredAttackHost = Ff7Session.Restore(installation, inFlight.Ff7!);
            using CrossoverMixedBattle restoredAttack = new(ff8Root!, inFlight, restoredAttackHost.Battle!);
            Assert.Equal(restored.Attack.Invocation, restoredAttack.Attack.Invocation);
            uint hpBefore = restoredAttack.Host.Actors.Single(actor => actor.Actor.Slot == target).Actor.HitPoints;
            for (int tick = 0; tick < 2000 && restoredAttack.Attack.Invocation is not null; tick++)
            {
                Assert.False(restoredAttack.Attack.TriggerWindowOpen);
                restoredAttack.Host.Advance();
            }
            Assert.Null(restoredAttack.Attack.Invocation);
            Assert.True(restoredAttack.Host.Actors.Single(actor => actor.Actor.Slot == target).Actor.HitPoints < hpBefore);
        }

        void AssertEquipment(CrossoverMixedBattle battle)
        {
            Assert.Equal(new CrossoverGuestEquipment(dress, weapon), battle.Attack.Capture().Equipment);
            var visual = Assert.IsType<CrossoverFf8BattleActorVisual>(battle.Attack.Visual);
            Assert.Equal(body.Name, visual.Body.Name);
            Assert.Equal(nativeWeapon.Name, visual.Weapon!.Name);
            Assert.Equal(dress, visual.Model.FileSelector129);
            Assert.Equal(assets.ReadWeaponProfile(weapon).Tier, visual.Model.FileSelector128.GetValueOrDefault());
            if (editedGeometry)
            {
                Assert.NotNull(visual.Body.EditableOverride);
                Assert.All(visual.Body.Meshes.SelectMany(mesh => mesh.Vertices), vertex => Assert.NotNull(vertex.NativePosition));
                Assert.NotEqual(body.Meshes.Sum(mesh => mesh.Faces.Count), visual.Body.Meshes.Sum(mesh => mesh.Faces.Count));
                var geometry = CrossoverFf8BattleActorRenderer.CaptureActorGeometry(visual);
                Assert.NotEmpty(geometry.GuestFaces);
                Vector3 center = geometry.GuestRoot!.Value;
                TestBattleGeometryDraw draw = new();
                CrossoverFf8BattleActorRenderer.Draw(draw, visual, point => point - center + new Vector3(0, 0, 5000), 640, 480, 400);
                Assert.True(draw.Triangles > 0);
            }
        }
    }

    private sealed class TestBattleGeometryDraw : ITriangleRenderer
    {
        public int Triangles { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Triangles++;
        }

        public void End()
        {
        }
    }

    private sealed class TestBattleGeometryOverride(string selectedBody) : IModelOverrideSource
    {
        public FieldModel Apply(string modelId, FieldModel original) => original;
        public BattleStage Apply(string modelId, BattleStage original) => original;
        public WorldStaticModel Apply(string modelId, WorldStaticModel original) => original;

        public BattleModel Apply(string modelId, BattleModel original)
        {
            if (original.Name != selectedBody)
            {
                return original;
            }
            EditableModel source = ModelExchange.FromBattle(original);
            EditableModel edited = source with { Meshes = source.Meshes.Select((mesh, index) => index == 0 ? mesh with { Indices = mesh.Indices.Skip(3).ToArray() } : mesh).ToArray() };
            ImmutableArray<byte> bytes = NativeBattleModelGeometryWriter.Encode(edited, source).ToImmutableArray();
            return ModelExchange.ToBattle(edited, original) with
            {
                NativeControlMeshes = original.NativeControlMeshes ?? original.Meshes,
                NativeGeometryBytes = bytes,
                NativeRenderGeometry = NativeBattleRawGeometryReader.Read(bytes.ToArray(), original.Bones.Count)
            };
        }
    }

    [Fact]
    public void GuestRewardsHonorSavedExperienceChoiceAndNewGamePlusRates()
    {
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff8Root), "Select an original FFVIII installation.");
        using GameAssets game = new(ff8Root!);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals().AcquireGuardianForce(0).AcquireGuardianForce(1);
        NativeGuardianForceVital rewardedGuardian = vitals.GuardianForces[0];
        vitals.GuardianForces[0] = rewardedGuardian with { HitPoints = 1, LearnedBank = rewardedGuardian.LearnedBank with { High = rewardedGuardian.LearnedBank.High | (1UL << (91 - 64)) } };
        vitals.GuardianForces[1] = vitals.GuardianForces[1] with { HitPoints = 1 };
        for (int id = 0; id < 2; id++)
        {
            vitals = vitals.SelectGuardianForceLearning(id, vitals.GuardianForceAbilities(id).First(ability => !ability.Learned).Ability);
        }
        byte squall = checked((byte)vitals.FindPhysicalRow(0));
        byte zell = checked((byte)vitals.FindPhysicalRow(1));
        byte quistis = checked((byte)vitals.FindPhysicalRow(4));
        NativeCharacterVital[] records = vitals.Records.ToArray();
        records[squall] = records[squall] with { Junction = records[squall].Junction with { GuardianForces = 3 } };
        records[zell] = records[zell] with { Status = 1 };
        vitals = vitals with { Records = records };
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { NewGamePlusRewards = new() { ExperienceTenths = 15, AbilityPointTenths = 15 } };
        GameplayTuning tuning = new() { UseSavedExperienceSetting = true, ExperienceMultiplier = 99, GuardianExperienceMultiplier = 99, ApMultiplier = 99 };
        GameplaySaveProgression progression = document.Progression!;
        NativeInputConfiguration input = game.ReadNewGameInputConfiguration();
        GameplaySaveInputOptions options = new(input.WithExperienceDisabled(false).Options, input.ButtonMap, null, null, null, null);
        document = document with { Progression = progression with { Rules = progression.Rules with { Input = options } } };
        Ff7BattleReward victory = new(25, 7, 71, []) { Ff8AbilityPoints = 3 };
        CrossoverGuestBattleRewards allowed = CrossoverGuestBattleRewards.Project(victory, false, document, tuning, vitals, [squall, zell]);
        Assert.Equal((ushort)11, allowed.Experience.Characters[squall]);
        Assert.DoesNotContain(zell, allowed.Experience.Characters.Keys);
        Assert.DoesNotContain(quistis, allowed.Experience.Characters.Keys);
        Assert.Equal(new ushort[] { 5, 5 }, allowed.Experience.GuardianForces.Values);
        Assert.Equal((ushort)5, allowed.AbilityPoints);
        Assert.Equal(new ushort[] { 5, 5 }, allowed.GuardianAbilityPoints.Values);
        CrossoverGuestBattleRewards noAp = CrossoverGuestBattleRewards.Project(victory with { Ff8AbilityPoints = 0 }, false, document, tuning, vitals, [squall, zell]);
        Assert.Empty(noAp.GuardianAbilityPoints);
        Assert.Equal(allowed.Experience.Characters[squall], noAp.Experience.Characters[squall]);

        NativeCharacterVitals withoutLearning = vitals.DeepCopy();
        for (int id = 0; id < 2; id++)
        {
            NativeGuardianForceVital guardian = withoutLearning.GuardianForces[id];
            withoutLearning.GuardianForces[id] = guardian with { Learning = 0, LastProjection = guardian.LastProjection is { } projection ? projection with { Learning = 0 } : null };
        }
        CrossoverGuestBattleRewards apOnly = CrossoverGuestBattleRewards.Project(victory with { Experience = 0 }, false, document, tuning, withoutLearning, [squall, zell]);
        Assert.False(apOnly.Preview(withoutLearning, apOnly.Apply(withoutLearning, game, [squall, zell], tuning.PermanentStatIncrement), [], id => $"Guardian {id}").HasGuardianPage);

        CrossoverGuestBattleRewards noEligibleGuardian = CrossoverGuestBattleRewards.Project(victory, false, document, tuning, vitals, [zell]);
        Assert.Empty(noEligibleGuardian.GuardianAbilityPoints);
        Assert.Equal((ushort)0, noEligibleGuardian.AbilityPoints);
        Assert.False(noEligibleGuardian.Preview(vitals, vitals, [], _ => throw new InvalidOperationException()).HasGuardianPage);

        GuardianForceGrowthRule growth = new(91, RespectSavedExperienceSetting: true);
        CrossoverGuestBattleRewards boosted = CrossoverGuestBattleRewards.Project(victory, false, document, tuning, vitals, [squall, zell], growth);
        Assert.Equal((ushort)9, boosted.Experience.GuardianForces[0]);
        Assert.Equal((ushort)5, boosted.Experience.GuardianForces[1]);
        Assert.Equal((ushort)10, boosted.GuardianAbilityPoints[0]);
        Assert.Equal((ushort)5, boosted.GuardianAbilityPoints[1]);
        NativeCharacterVitals afterBoost = boosted.Apply(vitals, game, [squall, zell], tuning.PermanentStatIncrement);
        CrossoverGuestBattleRewardPreview boostedPreview = boosted.Preview(vitals, afterBoost, [], id => $"Guardian {id}");
        Assert.Equal(5, boostedPreview.GuardianAbilityPoints);
        Assert.Equal((ushort)10, Assert.Single(boostedPreview.Guardians, guardian => guardian.Id == 0).AbilityPoints);
        Assert.DoesNotContain(boostedPreview.Guardians, guardian => guardian.Id == 1 && guardian.AbilityPoints.HasValue);

        progression = document.Progression!;
        document = document with { Progression = progression with { Rules = progression.Rules with { Input = options with { Options = input.WithExperienceDisabled(true).Options } } } };
        CrossoverGuestBattleRewards disabled = CrossoverGuestBattleRewards.Project(victory, false, document, tuning, vitals, [squall, zell]);
        Assert.Empty(disabled.Experience.Characters);
        Assert.Equal(allowed.Experience.GuardianForces.ToArray(), disabled.Experience.GuardianForces.ToArray());
        Assert.Equal(allowed.AbilityPoints, disabled.AbilityPoints);
        CrossoverGuestBattleRewards growthNoExperience = CrossoverGuestBattleRewards.Project(victory, false, document, tuning, vitals, [squall, zell], growth);
        Assert.Empty(growthNoExperience.Experience.Characters);
        Assert.Empty(growthNoExperience.Experience.GuardianForces);
        Assert.Equal(boosted.GuardianAbilityPoints.ToArray(), growthNoExperience.GuardianAbilityPoints.ToArray());
        CrossoverGuestBattleRewards suppressed = CrossoverGuestBattleRewards.Project(victory, true, document, tuning, vitals, [squall, zell]);
        Assert.Empty(suppressed.Experience.Characters);
        Assert.Empty(suppressed.Experience.GuardianForces);
        Assert.Equal((ushort)0, suppressed.AbilityPoints);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Field_guest_recovery_publishes_once_and_updates_only_the_selected_origin_rows(bool levelBased)
    {
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff8Root), "Select the original FFVIII installation.");
        using GameAssets game = new(ff8Root!);
        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        int squall = installed.FindPhysicalRow(0);
        int zell = installed.FindPhysicalRow(1);
        NativeCharacterVitals injured = installed.WithSavedHitPoints(squall, 35).WithSavedHitPoints(zell, 70);
        injured = injured with { LevelBasedStatBonuses = levelBased };
        injured.Records[zell] = injured.Records[zell] with { Junction = injured.Records[zell].Junction with { Abilities = 65 } };
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(injured) };
        GameplaySaveProgression progress = document.Progression!;
        document = document with { Progression = progress with { Rules = progress.Rules with { Preferences = progress.Rules.Preferences with { Tuning = progress.Rules.Preferences.Tuning with { LevelBasedStatBonuses = levelBased } } } } };
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        CombinedSessionSave envelope = new() { ActiveGame = SessionGame.Ff8, Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, MixedCombatBindings = [new(0, 0), new(1, 1)] };
        using MemoryStream combined = new();
        CombinedSessionCodec.Write(combined, envelope);
        combined.Position = 0;
        envelope = CombinedSessionCodec.Read(combined);
        Assert.Null(envelope.MixedCombat);
        Assert.Equal(new Ff7MixedCombatBinding[] { new(0, 0), new(1, 1) }, envelope.GetMixedCombatBindings());
        Assert.Throws<InvalidDataException>(() => (envelope with { MixedCombatBindings = [new(0, 0), new(1, 0)] }).Validate());
        Assert.Throws<InvalidDataException>(() => (envelope with { MixedCombat = new(0, 0) }).Validate());
        CrossoverSuspendedGuestState owner = new(envelope);
        CrossoverGuestFieldVitals field = new(owner, envelope.GetMixedCombatBindings(), () => installed);
        Assert.Equal(new[] { (0, 35), (1, 70) }, field.ReadAll().Select(guest => (guest.StoryCharacter, (int)guest.Hp)));
        field.AddHitPoints(1, -10);
        field.AddHitPoints(2, -10);
        Assert.Equal(1, owner.Revision);
        Assert.Equal(new[] { (0, 35), (1, 60) }, field.ReadAll().Select(guest => (guest.StoryCharacter, (int)guest.Hp)));
        field.RecoverCharacters([1], false);
        Assert.Equal(2, owner.Revision);
        Assert.Equal(new[] { (0, 35), (1, (int)injured.GetMagicMaximumHitPoints(zell)) }, field.ReadAll().Select(guest => (guest.StoryCharacter, (int)guest.Hp)));
        field.AddHitPoints(1, -10);
        field.RecoverCharacters([0, 1], true);
        Assert.Equal(4, owner.Revision);
        Assert.All(field.ReadAll(), guest => Assert.Equal(guest.MaximumHp, guest.Hp));
        GameplaySaveComponentDocument settled = CrossoverSaveAdapter.ReadFf8(owner.Capture(envelope));
        NativeCharacterVital[] originalRows = (NativeCharacterVital[])settled.Characters.Records.Clone();
        originalRows[squall] = document.Characters.Records[squall];
        originalRows[zell] = document.Characters.Records[zell];
        Assert.Equal(JsonSerializer.Serialize(document), JsonSerializer.Serialize(settled with { Characters = settled.Characters with { Records = originalRows } }));
    }

    [Fact]
    public void Opening_MP_damage_recovery_and_victory_preserve_Cloud_and_update_the_exact_Squall_payload()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        using BattleAssets assets = new(ff8Root!);
        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        NativeCharacterVitals withGuardianForces = installed;
        for (int id = 0; id < 4; id++)
        {
            withGuardianForces = withGuardianForces.AcquireGuardianForce(id);
            withGuardianForces.GuardianForces[id] = withGuardianForces.GuardianForces[id] with { HitPoints = 1 };
        }
        NativeGuardianForceVital boostedGuardian = withGuardianForces.GuardianForces[1];
        withGuardianForces.GuardianForces[1] = boostedGuardian with { LearnedBank = boostedGuardian.LearnedBank with { High = boostedGuardian.LearnedBank.High | (1UL << (91 - 64)) } };
        int squallRow = withGuardianForces.FindPhysicalRow(0);
        int zellRow = withGuardianForces.FindPhysicalRow(1);
        byte[][] personalFieldMasks = withGuardianForces.MagicSystem.PersonalFieldMasks.Select(mask => mask.ToArray()).ToArray();
        byte[] sharedFieldMasks = withGuardianForces.MagicSystem.SharedFieldMasks.ToArray();
        personalFieldMasks[squallRow][21] = 0b0101;
        personalFieldMasks[zellRow][22] = 0b0110;
        sharedFieldMasks[23] = 0b1010;
        withGuardianForces = withGuardianForces with { MagicSystem = withGuardianForces.MagicSystem with { HistoriesInitialized = true, PersonalFieldMasks = personalFieldMasks, SharedFieldMasks = sharedFieldMasks } };
        NativeCharacterVital[] junctioned = withGuardianForces.Records.ToArray();
        junctioned[squallRow] = junctioned[squallRow] with { Junction = junctioned[squallRow].Junction with { GuardianForces = 7 } };
        junctioned[zellRow] = junctioned[zellRow] with { Junction = junctioned[zellRow].Junction with { GuardianForces = 8 } };
        withGuardianForces = withGuardianForces with { Records = junctioned };
        withGuardianForces.GuardianForces[2] = withGuardianForces.GuardianForces[2] with { HitPoints = 0 };
        NativeGuardianForceAbility learning = withGuardianForces.GuardianForceAbilities(0).First(ability => !ability.Learned && ability.RequiredPoints > 1);
        withGuardianForces = withGuardianForces.SelectGuardianForceLearning(0, learning.Ability).AwardGuardianForceAbilityPoints(0, checked((ushort)(learning.RequiredPoints - 1)));
        NativeGuardianForceAbility secondLearning = withGuardianForces.GuardianForceAbilities(1).First(ability => !ability.Learned && ability.RequiredPoints > 1);
        withGuardianForces = withGuardianForces.SelectGuardianForceLearning(1, secondLearning.Ability);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with
        {
            Characters = GameplaySaveCharacters.Capture(withGuardianForces),
            Economy = GameplaySaveEconomy.Capture(game.ReadNewGameEconomy()),
            Limits = GameplaySaveLimitProgress.Capture(game.ReadNewGameLimitProgress())
        };
        using MemoryStream originalPayload = new();
        GameplaySaveCodec.Write(originalPayload, document);
        byte[] sourcePayload = originalPayload.ToArray();
        using Ff7Session host = Ff7Session.NewGame(installation);
        Ff7EnemyExtensionCatalog catalog = new([new(1, "test.guardian-rewards", [new() { EnemyId = 16, Ff8AbilityPoints = 7 }])]);
        host.ConfigureEnemyExtensions(catalog.GuestRewardsOnly(), enabled: true);
        host.SetRandomEncountersEnabled(false);
        host.SetFullCombatEnabled(true);
        for (int tick = 0; tick < 4500 && host.Battle is null; tick++)
        {
            StepOpening(host, tick);
        }
        Ff7BattleSession battle = Assert.IsType<Ff7BattleSession>(host.Battle);
        Assert.Equal((300, 0L), (battle.Formation.FormationId, battle.Tick));
        Assert.True(host.Host.HasUnfinishedBattle);
        string originalCloud = JsonSerializer.Serialize(host.Progress.Characters.Single(character => character.Id == 0));
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff7 = host.Capture(), Ff8Payload = sourcePayload, Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec };
        CheckNativeOnlyBattleMemoization(installation, host, battle, source);
        CrossoverBattleRoster roster = CrossoverBattleRoster.Create(Guid.NewGuid(), battle.Capture(), [new(0, 0, 0)], []);
        Ff7BattleGuestVitalsBinding binding = CrossoverBattleVitalsSettlement.ReadBinding(source, roster, installed, assets);
        NativeCharacterVital original = document.Characters.Records[binding.OriginRow];
        Assert.Equal((486, 486, 24, 17), ((int)binding.InitialHp, (int)binding.MaximumHp, (int)binding.Defense, (int)binding.MagicDefense));
        battle.BindGuestVitals(binding);
        Assert.Equal((uint)binding.InitialHp, GuestHp(battle));
        Assert.Throws<InvalidDataException>(() => battle.BindGuestVitals(binding with { EncounterId = Guid.NewGuid() }));
        for (int tick = 0; tick < 2000 && battle.LastHit is null; tick++)
        {
            host.AdvanceTick();
        }
        Ff7BattleHit incoming = Assert.IsType<Ff7BattleHit>(battle.LastHit);
        Assert.Equal((4, 0, 273), (incoming.Source, incoming.Target, (int)incoming.AttackId));
        Assert.Equal((uint)(binding.InitialHp - incoming.Damage.Damage), GuestHp(battle));
        Assert.Equal(7, incoming.Damage.Damage);
        Assert.Equal(originalCloud, JsonSerializer.Serialize(host.Progress.Characters.Single(character => character.Id == 0)));
        Assert.Equal((byte)0, battle.Actors.Single(actor => actor.Actor.Slot == 0).LimitGauge);
        using Ff7Session cold = Ff7Session.Restore(installation, RoundTrip(host.Capture()));
        battle = Assert.IsType<Ff7BattleSession>(cold.Battle);
        battle.BindGuestVitals(binding);
        Assert.Equal(479U, GuestHp(battle));
        using (Ff7Session defeated = Ff7Session.Restore(installation, RoundTrip(cold.Capture())))
        {
            Ff7BattleSession lethal = Assert.IsType<Ff7BattleSession>(defeated.Battle);
            for (int tick = 0; tick < 60000 && !lethal.ResultReady; tick++)
            {
                defeated.AdvanceTick();
            }
            Assert.Equal(Ff7BattleOutcome.Defeat, lethal.Outcome);
            Assert.Equal((0U, 1U), (GuestHp(lethal), lethal.Actors.Single(actor => actor.Actor.Slot == 0).Actor.Statuses));
            Assert.False(defeated.ConfirmBattleDefeat());
            Assert.Equal(originalCloud, JsonSerializer.Serialize(defeated.Progress.Characters.Single(character => character.Id == 0)));
            Assert.Throws<InvalidOperationException>(() => CrossoverBattleVitalsSettlement.PrepareVictory(source with { Ff7 = defeated.Capture() }, installation, game));
            CrossoverBattleVitalsSettlementResult loss = CrossoverBattleVitalsSettlement.PrepareResult(source with { Ff7 = defeated.Capture() }, installation, game);
            Assert.Equal(Ff7BattleOutcome.Defeat, loss.Receipt.Outcome);
            NativeCharacterVital expectedDefeat = original with { HitPoints = new(0, 0), Status = 1, DeathCount = unchecked((ushort)(original.DeathCount!.Value + 1)) };
            Assert.Equal(expectedDefeat, CrossoverSaveAdapter.ReadFf8(loss.Save).Characters.Records[binding.OriginRow]);
            Assert.Equal(JsonSerializer.Serialize(document.Characters.GuardianForces), JsonSerializer.Serialize(CrossoverSaveAdapter.ReadFf8(loss.Save).Characters.GuardianForces));
            Assert.Same(loss.Save, CrossoverBattleVitalsSettlement.PrepareResult(loss.Save, installation, game).Save);
            GameplaySaveComponentDocument paid = CrossoverSaveAdapter.ReadFf8(loss.Save);
            CombinedSessionSave progressed = CrossoverSaveAdapter.WithFf8(loss.Save with { ActiveGame = SessionGame.Ff8, Mappings = CharacterMappingAssociations.Assign([], 0, 0) }, paid with { Economy = paid.Economy with { Gil = paid.Economy.Gil + 1 } });
            WorldSwitch retryWithoutRestart = new(progressed);
            retryWithoutRestart.ToFf7(new(true), progressed.Ff8Payload!, CrossoverSaveAdapter.Ff8Codec, () => throw new InvalidOperationException("The world switch already has a retained FFVII campaign."), _ => { });
            Assert.Same(loss.Save.Ff7, retryWithoutRestart.State.Ff7);
            Assert.Throws<InvalidDataException>(() => CrossoverBattleVitalsSettlement.PrepareResult(retryWithoutRestart.State, installation, game));
            using (GpuTestDevice device = new())
            using (Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false))
            {
                Ff7ProfileTestResources.Configure(scene, ff8Root!);
                scene.ConfigureCharacterIdentity(ff8Root!);
                int handoffs = 0;
                scene.MixedOriginResumeRequested += _ => handoffs++;
                scene.Continue(retryWithoutRestart.State);
                Assert.True(scene.IsTitle);
                Assert.True(scene.CanResumeMixedOrigin);
                scene.PrepareMappedCombatForSwitch();
                Assert.Same(loss.Save.Ff7, scene.CaptureTransferState().Ff7);
                Assert.Equal(progressed.Ff8Payload, scene.CaptureTransferState().Ff8Payload);
                Assert.Equal(0, handoffs);

                scene.StartNewGame();
                Assert.False(scene.IsTitle);
                Assert.Null(scene.Error);
                CombinedSessionSave restarted = scene.Capture();
                Assert.Null(restarted.Ff7!.Battle);
                Assert.Null(restarted.GuestBattleSettlements);
                Assert.Equal(progressed.Ff8Payload, restarted.Ff8Payload);
                Assert.Equal(progressed.Mappings, restarted.Mappings);
                Assert.Equal(0, handoffs);

                using Ff7Session nativeDefeat = Ff7Session.Restore(installation, source.Ff7!);
                Ff7BattleSession nativeBattle = Assert.IsType<Ff7BattleSession>(nativeDefeat.Battle);
                for (int tick = 0; tick < 60000 && !nativeBattle.ResultReady; tick++)
                {
                    nativeDefeat.AdvanceTick();
                }
                Assert.Equal(Ff7BattleOutcome.Defeat, nativeBattle.Outcome);
                scene.Continue(progressed with { ActiveGame = SessionGame.Ff7, Ff7 = nativeDefeat.Capture(), GuestBattleSettlements = null });
                scene.ConfigureAutoPlayCheckpoint(Path.Combine(TestResources.ArtifactDirectory, "native-title.ffsave"));
                scene.ApplyAutoPlayCommand("start");
                scene.Update(new Microsoft.Xna.Framework.GameTime(), default);
                Assert.True(scene.IsTitle);
                Assert.False(scene.AutoPlayRunning);
                Assert.Null(scene.Error);
                Assert.Equal(0, handoffs);
            }
            Ff7SessionSave terminalLoss = defeated.Capture();
            using Ff7Session returning = Ff7Session.Restore(installation, terminalLoss with { Battle = terminalLoss.Battle! with { RequestMode = 1 } });
            CombinedSessionSave returningSource = source with { Ff7 = returning.Capture() };
            CrossoverSuspendedGuestState returningGuest = new(returningSource);
            long revision = returningGuest.Revision;
            CrossoverBattleSettlementHost owners = new(returning, returningGuest.Read(), (candidate, metadata) => returningGuest.Prepare(revision, candidate, metadata.Ff8Payload).Commit, () => returningGuest.RequireRevision(revision));
            CrossoverBattleVitalsSettlementResult returned = CrossoverBattleVitalsSettlement.PrepareResult(returningSource, installation, game, presentations: [], live: owners);
            Assert.Null(returning.Battle);
            Assert.Null(returned.Save.Ff7!.Battle);
            Assert.Equal(Ff7BattleOutcome.Defeat, Assert.Single(returned.Save.Ff7.Progress.FieldBattleResults!).Outcome);
            Assert.Equal(returned.Save.Ff8Payload, returningGuest.Capture(returningSource).Ff8Payload);
            Assert.Equal(expectedDefeat, CrossoverSaveAdapter.ReadFf8(returned.Save).Characters.Records[binding.OriginRow]);
        }
        for (int tick = 0; tick < 2000 && battle.ReadyPlayer != 0; tick++)
        {
            cold.AdvanceTick();
        }
        Assert.Equal(0, battle.ReadyPlayer);
        Assert.False(battle.Submit(0, Ff7BattleCommand.Attack, 0, 16));
        int potionBefore = battle.Capture().Inventory.Single(item => item.ItemId == 0).Quantity;
        Assert.True(battle.Submit(0, Ff7BattleCommand.Item, 0, 1));
        for (int tick = 0; tick < 2000 && battle.LastHit is not { Source: 0, Target: 0, AttackId: 0 }; tick++)
        {
            cold.AdvanceTick();
        }
        Assert.Equal((uint)binding.MaximumHp, GuestHp(battle));
        Assert.Equal(potionBefore - 1, battle.Capture().Inventory.SingleOrDefault(item => item.ItemId == 0)?.Quantity ?? 0);
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(document.Characters.Restore(installed), assets, 0);
        CrossoverGunbladeHostAttack gunblade = new(roster, kit, assets, game, game.ReadNewGameGlobalRandom(), () => battle.Data.Cameras[0], _ => 128);
        battle.BindGuestAttack(gunblade);
        HashSet<int> creditedEnemySlots = [];
        for (int tick = 0; tick < 6500 && !battle.ResultReady; tick++)
        {
            if (battle.ReadyPlayer == 0)
            {
                Ff7BattleActorState? enemy = battle.Actors.FirstOrDefault(actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints != 0);
                if (enemy is not null)
                {
                    Assert.True(battle.SubmitGuestAttack(0, enemy.Actor.Slot));
                }
            }
            if (gunblade.TriggerWindowOpen)
            {
                gunblade.PressTrigger();
            }
            cold.AdvanceTick();
            if (battle.LastHit is { Source: 0, Target: >= 4, Damage: { Missed: false, Damage: > 0 } } hit && hit.Tick == battle.Tick && battle.Actors.Single(actor => actor.Actor.Slot == hit.Target).Actor.HitPoints == 0)
            {
                creditedEnemySlots.Add(hit.Target);
            }
        }
        Assert.Equal(Ff7BattleOutcome.Victory, battle.Outcome);
        Assert.True(battle.ResultReady);
        Assert.Equal(new[] { 4, 5 }, creditedEnemySlots.Order());
        ushort expectedKills = unchecked((ushort)(original.KillCount + creditedEnemySlots.Count));
        Ff7BattleReward expectedReward = battle.PreviewVictory();
        Assert.Equal(14u, expectedReward.Ff8AbilityPoints);
        Assert.Equal(4u, expectedReward.AbilityPoints);
        int potionDrops = expectedReward.Items.Where(item => item.ItemId == 0).Sum(item => item.Quantity);
        Assert.False(cold.ConfirmBattleVictory());
        ushort expectedHp = checked((ushort)GuestHp(battle));
        Assert.InRange(expectedHp, 1, binding.InitialHp - 1);
        CombinedSessionSave terminal = source with { Ff7 = cold.Capture() };
        CheckTerminalStatusSettlement(terminal, installation, game, binding, gunblade.Capture(), expectedReward, expectedKills);
        string before = JsonSerializer.Serialize(terminal);
        byte[] wrongOrigin = (byte[])sourcePayload.Clone();
        wrongOrigin[^1] ^= 1;
        Assert.Throws<InvalidOperationException>(() => CrossoverBattleVitalsSettlement.PrepareVictory(terminal with { Ff8Payload = wrongOrigin }, installation, game));
        CrossoverBattleVitalsSettlementResult staged = CrossoverBattleVitalsSettlement.PrepareVictory(terminal, installation, game, presentation: gunblade.Capture());
        Assert.Equal(before, JsonSerializer.Serialize(terminal));
        Assert.True(cold.Host.HasUnfinishedBattle);
        Assert.Equal((uint)expectedHp, GuestHp(battle));
        Assert.Equal((expectedHp, roster.EncounterId), (staged.Receipt.SettledHp, staged.Receipt.EncounterId));
        Assert.Null(staged.Save.Ff7!.Battle);
        Assert.Equal(expectedReward.Items, Assert.Single(staged.Save.Ff7.Progress.CompletedBattles).Reward.Items);
        Assert.Equal(originalCloud, JsonSerializer.Serialize(staged.Save.Ff7.Progress.Characters.Single(character => character.Id == 0)));
        Assert.Equal(Math.Min(99, potionBefore - 1 + potionDrops), staged.Save.Ff7.Progress.Inventory.SingleOrDefault(item => item.ItemId == 0)?.Quantity ?? 0);
        GameplaySaveComponentDocument updated = CrossoverSaveAdapter.ReadFf8(staged.Save);
        GameplaySaveMagic recoveredMagic = updated.Characters.Magic;
        Assert.Equal((byte)0b0100, recoveredMagic.PersonalFieldMasks[squallRow][21]);
        Assert.Equal((byte)0b0100, recoveredMagic.PersonalFieldMasks[zellRow][22]);
        Assert.Equal((byte)0b1000, recoveredMagic.SharedFieldMasks[23]);
        Assert.Equal($"mixed:{roster.EncounterId:N}", Assert.Single(recoveredMagic.RecoveredResultIds));
        byte rewardRow = checked((byte)binding.OriginRow);
        ushort experience = checked((ushort)expectedReward.Experience);
        ushort guardianShare = checked((ushort)(experience / 3));
        NativeCharacterVitals expectedProgress = document.RestoreCharacterVitals(installed).AwardBattleExperience(new Dictionary<byte, ushort> { [rewardRow] = experience }, new Dictionary<byte, ushort> { [0] = guardianShare, [1] = guardianShare }, game.ReadNativeBattleExperienceDefinition(), [rewardRow]).AwardGuardianForceAbilityPoints(0, checked((ushort)expectedReward.Ff8AbilityPoints)).AwardGuardianForceAbilityPoints(1, checked((ushort)expectedReward.Ff8AbilityPoints));
        GameplaySaveCharacters expectedCharacters = GameplaySaveCharacters.Capture(expectedProgress);
        Assert.Equal(JsonSerializer.Serialize(expectedCharacters.GuardianForces), JsonSerializer.Serialize(updated.Characters.GuardianForces));
        NativeCharacterVitals rewarded = updated.Characters.Restore(installed);
        CrossoverBattleVitalsSettlementResult converted = CrossoverBattleVitalsSettlement.PrepareResult(terminal, installation, game, [gunblade.Capture()], profile: new CrossoverMixedBattleProfile { ExperienceCurve = new(0, 1) });
        GameplaySaveCharacters convertedCharacters = CrossoverSaveAdapter.ReadFf8(converted.Save).Characters;
        decimal convertedGain = expectedReward.Experience * 1000m / 244;
        Assert.Equal(original.Experience + (uint)convertedGain, convertedCharacters.Records[rewardRow].Experience);
        Assert.Equal(convertedGain % 1, converted.Save.GuestExperienceRemainders![binding.OriginCharacter], 12);
        Assert.Equal(JsonSerializer.Serialize(updated.Characters.GuardianForces), JsonSerializer.Serialize(convertedCharacters.GuardianForces));
        Assert.Equal(expectedReward.Experience, Assert.Single(converted.Save.Ff7!.Progress.CompletedBattles).Reward.Experience);
        using MemoryStream convertedStream = new();
        CombinedSessionCodec.Write(convertedStream, converted.Save);
        convertedStream.Position = 0;
        CombinedSessionSave loaded = CombinedSessionCodec.Read(convertedStream);
        Assert.Equal(converted.Save.GuestExperienceRemainders, loaded.GuestExperienceRemainders);
        Assert.Same(loaded, CrossoverBattleVitalsSettlement.PrepareVictory(loaded, installation, game, converted.Receipt).Save);
        Assert.Throws<InvalidDataException>(() => (loaded with { GuestExperienceRemainders = loaded.GuestExperienceRemainders!.SetItem(0, 1m) }).Validate());
        Assert.Throws<InvalidDataException>(() => (loaded with { GuestExperienceRemainders = loaded.GuestExperienceRemainders!.SetItem(11, 0.1m) }).Validate());
        Assert.True(rewarded.GuardianForceAbilities(0).Single(ability => ability.Ability == learning.Ability).Learned);
        Assert.NotEqual(learning.Ability, rewarded.GuardianForces[0].Learning);
        Assert.Equal((int)expectedReward.Ff8AbilityPoints, rewarded.GuardianForceAbilities(1).Single(ability => ability.Ability == secondLearning.Ability).Progress);
        GuardianForceGrowthRule packageGrowth = ReadFixtureGuardianGrowth(ff8Root!);
        Assert.False(packageGrowth.AppliesTo(withGuardianForces.GuardianForces[0]));
        Assert.True(packageGrowth.AppliesTo(withGuardianForces.GuardianForces[1]));
        CrossoverBattleVitalsSettlementResult boosted = CrossoverBattleVitalsSettlement.PrepareResult(terminal, installation, game, [gunblade.Capture()], profile: new CrossoverMixedBattleProfile { RewardGrowth = new(packageGrowth) });
        NativeCharacterVitals boostedRewards = CrossoverSaveAdapter.ReadFf8(boosted.Save).Characters.Restore(installed);
        Assert.Equal((int)(2 * expectedReward.Ff8AbilityPoints), boostedRewards.GuardianForceAbilities(1).Single(ability => ability.Ability == secondLearning.Ability).Progress);
        Assert.Equal(withGuardianForces.GuardianForces[1].Experience + 2u * guardianShare, boostedRewards.GuardianForces[1].Experience);
        Assert.Equal(rewarded.GuardianForces[0].Experience, boostedRewards.GuardianForces[0].Experience);
        CrossoverBattleVitalsSettlementResult personal = CrossoverBattleVitalsSettlement.PrepareResult(terminal, installation, game, [gunblade.Capture()], profile: new CrossoverMixedBattleProfile { RewardGrowth = new(packageGrowth), GuardianExperienceCurve = new(0, 500) });
        NativeCharacterVitals personalRewards = CrossoverSaveAdapter.ReadFf8(personal.Save).Characters.Restore(installed);
        Assert.Equal(boostedRewards.Records[rewardRow].Experience, personalRewards.Records[rewardRow].Experience);
        for (int id = 0; id < 4; id++)
        {
            NativeGuardianForceVital guardian = personalRewards.GuardianForces[id];
            NativeGuardianForceVital previous = boostedRewards.GuardianForces[id];
            Assert.Equal(previous.AbilityProgress.ToArray(), guardian.AbilityProgress.ToArray());
            Assert.Equal(previous.LearnedBank, guardian.LearnedBank);
            Assert.Equal(previous.Learning, guardian.Learning);
            Assert.Equal(previous.HitPoints, guardian.HitPoints);
            if (id < 2)
            {
                Assert.True(guardian.Experience > previous.Experience);
                Assert.True(guardian.MaximumHitPoints > previous.MaximumHitPoints);
            }
            else
            {
                Assert.Equal(JsonSerializer.Serialize(previous), JsonSerializer.Serialize(guardian));
            }
        }
        Assert.Equal(new[] { 0, 1 }, personal.Save.GuardianExperienceRemainders!.Keys.Order());
        using MemoryStream personalStream = new();
        CombinedSessionCodec.Write(personalStream, personal.Save);
        personalStream.Position = 0;
        CombinedSessionSave reloaded = CombinedSessionCodec.Read(personalStream);
        Assert.Equal(personal.Save.GuardianExperienceRemainders, reloaded.GuardianExperienceRemainders);
        Assert.Same(reloaded, CrossoverBattleVitalsSettlement.PrepareVictory(reloaded, installation, game, personal.Receipt).Save);
        Assert.Throws<InvalidDataException>(() => (reloaded with { GuardianExperienceRemainders = reloaded.GuardianExperienceRemainders!.SetItem(0, 1m) }).Validate());
        Assert.Throws<InvalidDataException>(() => (reloaded with { GuardianExperienceRemainders = reloaded.GuardianExperienceRemainders!.SetItem(16, 0.1m) }).Validate());
        Assert.Same(boosted.Save, CrossoverBattleVitalsSettlement.PrepareResult(boosted.Save, installation, game).Save);
        Assert.Equal(JsonSerializer.Serialize(document.Characters.GuardianForces[2]), JsonSerializer.Serialize(updated.Characters.GuardianForces[2]));
        Assert.Equal(JsonSerializer.Serialize(document.Characters.GuardianForces[3]), JsonSerializer.Serialize(updated.Characters.GuardianForces[3]));
        NativeCharacterVital changed = updated.Characters.Records[binding.OriginRow];
        Assert.Equal(expectedCharacters.Records[binding.OriginRow] with { HitPoints = new(expectedHp, expectedHp), KillCount = expectedKills, DeathCount = original.DeathCount }, changed);
        NativeCharacterVital[] reverted = (NativeCharacterVital[])updated.Characters.Records.Clone();
        reverted[binding.OriginRow] = original;
        Assert.Equal(gunblade.Capture().GlobalRandom, updated.Progression!.Clocks.GlobalRandom);
        Assert.NotEqual(document.Progression!.Clocks.GlobalRandom, updated.Progression.Clocks.GlobalRandom);
        Assert.Equal(JsonSerializer.Serialize(document), JsonSerializer.Serialize(updated with { Characters = updated.Characters with { Records = reverted, GuardianForces = document.Characters.GuardianForces, Magic = document.Characters.Magic }, Progression = updated.Progression with { Clocks = updated.Progression.Clocks with { GlobalRandom = document.Progression.Clocks.GlobalRandom } } }));
        GameState restoredOrigin = GameplaySaveSessionLoader.Restore(updated, ff8Root!, sharedAssets: game);
        Assert.Equal(new NativeHpWord(expectedHp, expectedHp), restoredOrigin.CharacterVitals!.Records[binding.OriginRow].HitPoints);
        Assert.Equal(gunblade.Capture().GlobalRandom, restoredOrigin.GlobalRandom);
        using MemoryStream combined = new();
        CombinedSessionCodec.Write(combined, staged.Save);
        combined.Position = 0;
        CombinedSessionSave settled = CombinedSessionCodec.Read(combined);
        CrossoverBattleVitalsSettlementResult retry = CrossoverBattleVitalsSettlement.PrepareVictory(settled, installation, game, RoundTrip(staged.Receipt));
        Assert.Same(settled, retry.Save);
        Assert.Equal(JsonSerializer.Serialize(recoveredMagic), JsonSerializer.Serialize(CrossoverSaveAdapter.ReadFf8(retry.Save).Characters.Magic));
        Assert.Same(settled, CrossoverBattleVitalsSettlement.PrepareVictory(settled, installation, game).Save);
        Assert.Equal(JsonSerializer.Serialize(updated.Characters.GuardianForces), JsonSerializer.Serialize(CrossoverSaveAdapter.ReadFf8(retry.Save).Characters.GuardianForces));
        Assert.Single(settled.GuestBattleSettlements!);
        Assert.Throws<InvalidDataException>(() => (settled with { GuestBattleSettlements = [staged.Receipt, staged.Receipt] }).Validate());
        Assert.Throws<InvalidDataException>(() => (settled with { GuestBattleSettlements = [staged.Receipt with { RequestId = staged.Receipt.RequestId + 1 }] }).Validate());
        CrossoverBattleVitalsSettlementResult independent = CrossoverBattleVitalsSettlement.PrepareVictory(terminal, installation, game, presentation: gunblade.Capture());
        Assert.Equal(JsonSerializer.Serialize(staged), JsonSerializer.Serialize(independent));
        CrossoverGunbladeHostSnapshot[] presentations = [gunblade.Capture()];
        int published = 0;
        bool reject = true;
        Action PrepareGuest(GameplaySaveComponentDocument result, CombinedSessionSave metadata)
        {
            Assert.NotNull(cold.Battle);
            Assert.Equal(staged.Receipt.EncounterId, Assert.Single(metadata.GuestBattleSettlements!).EncounterId);
            Assert.Equal(checked((ushort)GuestHp(battle)), result.Characters.Records[binding.OriginRow].HitPoints.Minimum);
            return () =>
            {
                Assert.Null(cold.Battle);
                published++;
            };
        }
        void CheckOwner()
        {
            if (reject)
            {
                throw new InvalidOperationException("The selected guest revision has changed.");
            }
        }
        CrossoverBattleSettlementHost live = new(cold, document, PrepareGuest, CheckOwner);
        Assert.Throws<InvalidOperationException>(() => CrossoverBattleVitalsSettlement.PrepareResult(terminal, installation, game, presentations, live: live));
        Assert.Equal(0, published);
        Assert.Same(battle, cold.Battle);
        Assert.Equal(JsonSerializer.Serialize(terminal.Ff7), JsonSerializer.Serialize(cold.Capture()));
        reject = false;
        Ff7Session.PreparedBattleResult stale = cold.PrepareBattleResult(battle);
        CrossoverBattleVitalsSettlementResult accepted = CrossoverBattleVitalsSettlement.PrepareResult(terminal, installation, game, presentations, live: live);
        Assert.Equal(1, published);
        Assert.Equal(JsonSerializer.Serialize(staged), JsonSerializer.Serialize(accepted));
        Assert.Throws<InvalidOperationException>(() => stale.Commit());
        Assert.Same(accepted.Save, CrossoverBattleVitalsSettlement.PrepareResult(accepted.Save, installation, game).Save);
        using (Ff7Session escapeSession = Ff7Session.Restore(installation, settled.Ff7!))
        {
            escapeSession.AdvanceTick();
            long request = escapeSession.Progress.NextEncounterRequestId;
            int entity = escapeSession.Host.Process.Actors.Single(actor => actor.PlayerControlled).Entity;
            escapeSession.Host.StartEncounter(new(request, entity, 7, 0, new FieldBattleCommand(301)), 0);
            Ff7BattleSession escaping = Assert.IsType<Ff7BattleSession>(escapeSession.Battle);
            CombinedSessionSave escapeSource = settled with { Ff7 = escapeSession.Capture() };
            CrossoverBattleRoster nextRoster = CrossoverBattleRoster.Create(Guid.NewGuid(), escaping.Capture(), [new(0, 0, 0)], []);
            Ff7BattleGuestVitalsBinding nextBinding = CrossoverBattleVitalsSettlement.ReadBinding(escapeSource, nextRoster, installed, assets);
            escaping.BindGuestVitals(nextBinding);
            for (int tick = 0; tick < 6000 && !escaping.ResultReady; tick++)
            {
                escapeSession.AdvanceTick(advanceClock: false, escapeBattleHeld: true);
            }
            Assert.Equal(Ff7BattleOutcome.Escaped, escaping.Outcome);
            Assert.False(escapeSession.ConfirmBattleEscape());
            CrossoverBattleVitalsSettlementResult escaped = CrossoverBattleVitalsSettlement.PrepareResult(escapeSource with { Ff7 = escapeSession.Capture() }, installation, game);
            Assert.Equal(Ff7BattleOutcome.Escaped, escaped.Receipt.Outcome);
            Assert.Null(escaped.Save.Ff7!.Battle);
            Assert.Equal((ushort)1, escaped.Save.Ff7.Progress.BattleEscapes);
            Assert.Single(escaped.Save.Ff7.Progress.CompletedBattles);
            ushort escapeHp = checked((ushort)GuestHp(escaping));
            NativeCharacterVital expectedEscape = expectedCharacters.Records[binding.OriginRow] with { HitPoints = new(escapeHp, escapeHp), KillCount = expectedKills, DeathCount = original.DeathCount };
            Assert.Equal(expectedEscape, CrossoverSaveAdapter.ReadFf8(escaped.Save).Characters.Records[binding.OriginRow]);
            Assert.Equal(JsonSerializer.Serialize(recoveredMagic), JsonSerializer.Serialize(CrossoverSaveAdapter.ReadFf8(escaped.Save).Characters.Magic));
            Assert.Equal(JsonSerializer.Serialize(updated.Characters.GuardianForces), JsonSerializer.Serialize(CrossoverSaveAdapter.ReadFf8(escaped.Save).Characters.GuardianForces));
            Assert.Equal(originalCloud, JsonSerializer.Serialize(escaped.Save.Ff7.Progress.Characters.Single(character => character.Id == 0)));
            Assert.Same(escaped.Save, CrossoverBattleVitalsSettlement.PrepareResult(escaped.Save, installation, game).Save);
        }
        output.WriteLine($"Squall HP {binding.InitialHp} -> {binding.InitialHp - incoming.Damage.Damage} -> {binding.MaximumHp} -> {expectedHp}; native opening result {staged.Receipt.RequestId}");
    }

    private static GuardianForceGrowthRule ReadFixtureGuardianGrowth(string installation)
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("ff8-mixed-guardian-growth-");
        try
        {
            string mods = Path.Combine(temp.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "Fixture");
            string payload = Path.Combine(package, GuardianForceRules.PayloadPath);
            Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"mixed-guardian-fixture","name":"Guardian growth fixture","package":"Fixtures","description":{"en":"Test guardian growth."}}""");
            File.WriteAllText(payload, """{"schemaVersion":1,"growthBonus":{"abilityId":91,"sharedExperienceMultiplier":2,"abilityPointMultiplier":2},"abilities":[]}""");
            using GameResourceHost resources = new(installation, Path.Combine(temp.FullName, "Application"), watch: false, modsDirectory: mods);
            return Assert.IsType<GuardianForceGrowthRule>(resources.GuardianRules.GrowthBonus);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static void CheckNativeOnlyBattleMemoization(Ff7Installation installation, Ff7Session host, Ff7BattleSession battle, CombinedSessionSave source)
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        int reserve = Enumerable.Range(0, 9).First(id => !host.Progress.Party.Contains(id));
        CombinedSessionSave reserveMapping = source with { Mappings = CharacterMappingAssociations.Assign([], reserve, 0) };
        Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        PropertyInfo sessionProperty = typeof(Ff7Scene).GetProperty(nameof(Ff7Scene.Session))!;
        sessionProperty.SetValue(scene, host);
        FieldInfo envelope = typeof(Ff7Scene).GetField("envelope", privateInstance)!;
        envelope.SetValue(scene, reserveMapping);
        typeof(Ff7Scene).GetField("suspendedGuests", privateInstance)!.SetValue(scene, new CrossoverSuspendedGuestState(reserveMapping));
        MethodInfo admit = typeof(Ff7Scene).GetMethod("EnsureMixedBattle", privateInstance)!;
        admit.Invoke(scene, [battle]);
        CombinedSessionSave resolved = Assert.IsType<CombinedSessionSave>(envelope.GetValue(scene));
        Assert.Empty(resolved.GetMixedCombatBindings());
        Assert.Empty(battle.GuestVitalsBindings);
        admit.Invoke(scene, [battle]);
        Assert.Same(resolved, envelope.GetValue(scene));

        using Ff7Session replacement = Ff7Session.Restore(installation, host.Capture());
        sessionProperty.SetValue(scene, replacement);
        Ff7BattleSession replacementBattle = Assert.IsType<Ff7BattleSession>(replacement.Battle);
        admit.Invoke(scene, [replacementBattle]);
        Assert.NotSame(resolved, envelope.GetValue(scene));
        Assert.Empty(replacementBattle.GuestVitalsBindings);
    }

    private static void CheckTerminalStatusSettlement(CombinedSessionSave terminal, Ff7Installation installation, GameAssets game, Ff7BattleGuestVitalsBinding binding, CrossoverGunbladeHostSnapshot presentation, Ff7BattleReward reward, ushort expectedKills)
    {
        Ff7SessionSave host = terminal.Ff7!;
        Ff7BattleSnapshot battle = host.Battle!;
        Ff7BattleActorState guest = battle.Actors.Single(actor => actor.Actor.Slot == binding.HostSlot);
        uint statuses = Ff7NativeBattleActionResolver.Poison | Ff7NativeBattleStatuses.Sadness | Ff7NativeBattleStatuses.Paralysis | Ff7NativeBattleStatuses.LuckyGirl;
        CombinedSessionSave WithActor(Ff7BattleAiActor actor, ushort? originSavedStatuses = null)
        {
            return terminal with { Ff7 = host with { Battle = battle with { Actors = battle.Actors.Select(candidate => candidate.Actor.Slot == binding.HostSlot ? candidate with { Actor = actor, OriginSavedStatuses = originSavedStatuses } : candidate).ToArray() } } };
        }
        CombinedSessionSave carrying = WithActor(guest.Actor with { Statuses = statuses }, Ff7OriginSavedStatusRules.Zombie);
        string before = JsonSerializer.Serialize(carrying);
        CrossoverBattleVitalsSettlementResult settled = CrossoverBattleVitalsSettlement.PrepareVictory(carrying, installation, game, presentation: presentation);
        Assert.Equal(before, JsonSerializer.Serialize(carrying));
        NativeCharacterVital origin = CrossoverSaveAdapter.ReadFf8(terminal).Characters.Records[binding.OriginRow];
        NativeCharacterVital changed = CrossoverSaveAdapter.ReadFf8(settled.Save).Characters.Records[binding.OriginRow];
        Assert.Equal(origin with { HitPoints = new(checked((ushort)guest.Actor.HitPoints), checked((ushort)guest.Actor.HitPoints)), Status = (ushort)((origin.Status & ~Ff7GuestBattleStatuses.SupportedOrigin) | Ff7OriginSavedStatusRules.Zombie | 2), Experience = origin.Experience + reward.Experience, KillCount = expectedKills }, changed);
        Assert.Equal(Ff7NativeBattleActionResolver.Poison, Ff7GuestBattleStatuses.FromOrigin(changed.Status));
        Ff7CharacterState originalHost = host.Progress.Characters.Single(character => character.Id == binding.StoryCharacter);
        Ff7CharacterState expectedHost = Ff7NativeBattlePartyRecord.ProjectStatusesAndRow(originalHost, guest.Actor with { Statuses = statuses });
        Assert.Equal(JsonSerializer.Serialize(expectedHost), JsonSerializer.Serialize(settled.Save.Ff7!.Progress.Characters.Single(character => character.Id == binding.StoryCharacter)));
        Assert.Equal(Ff7NativeBattleStatuses.Sadness, (uint)(expectedHost.NativeRecord[31] & 0x30));
        Assert.Equal(JsonSerializer.Serialize(reward), JsonSerializer.Serialize(Assert.Single(settled.Save.Ff7.Progress.CompletedBattles).Reward));
        Assert.Single(settled.Save.GuestBattleSettlements!);
        Assert.Same(settled.Save, CrossoverBattleVitalsSettlement.PrepareVictory(settled.Save, installation, game).Save);
        Assert.Single(settled.Save.Ff7.Progress.CompletedBattles);
        Ff7BattleActorState absent = guest with
        {
            Actor = guest.Actor with { HitPoints = 0, Statuses = 0, Conditions = 0 },
            RemovedFromParty = true,
            AwaitingTurn = false,
            Gauge = 0,
            Timers = default
        };
        Ff7BattleSnapshot retired = battle with { Actors = battle.Actors.Select(actor => actor == guest ? absent : actor).ToArray(), AiMasks = null };
        foreach (Ff7BattleOutcome outcome in new[] { Ff7BattleOutcome.Victory, Ff7BattleOutcome.Escaped })
        {
            CombinedSessionSave result = terminal with { Ff7 = host with { Battle = retired with { Outcome = outcome } } };
            CombinedSessionSave returned = CrossoverBattleVitalsSettlement.PrepareResult(result, installation, game, presentation: presentation).Save;
            NativeCharacterVital removed = CrossoverSaveAdapter.ReadFf8(returned).Characters.Records[binding.OriginRow];
            Assert.Equal(1, removed.Status & 1);
            Assert.Equal(new NativeHpWord(0, 0), removed.HitPoints);
        }
        foreach (Ff7BattleAiActor invalid in new[]
        {
            guest.Actor with { Statuses = statuses | Ff7NativeBattleStatuses.Manipulate },
            guest.Actor with { Statuses = statuses | 1 },
            guest.Actor with { Statuses = statuses, HitPoints = 0 },
            guest.Actor with { Statuses = statuses, MaxHitPoints = guest.Actor.MaxHitPoints + 1 }
        })
        {
            CombinedSessionSave rejected = WithActor(invalid);
            string rejectedBefore = JsonSerializer.Serialize(rejected);
            Assert.Throws<InvalidDataException>(() => CrossoverBattleVitalsSettlement.PrepareVictory(rejected, installation, game, presentation: presentation));
            Assert.Equal(rejectedBefore, JsonSerializer.Serialize(rejected));
            Assert.Empty(rejected.Ff7!.Progress.CompletedBattles);
            Assert.Empty(rejected.GuestBattleSettlements ?? []);
        }
    }

    private static uint GuestHp(Ff7BattleSession battle) => battle.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints;

    private static T RoundTrip<T>(T source) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(source))!;

    private static void StepOpening(Ff7Session session, int tick)
    {
        if (session.Host.Process.Movie is { Playing: true } movie)
        {
            session.Host.PublishMovieFrame(Math.Min(movie.Frame + tick % 2, 1799), movie.Frame >= 1799);
        }
        if (tick % 30 == 0)
        {
            foreach (Ff7Dialogue dialogue in session.Host.Process.Dialogues.Where(dialogue => !dialogue.Completed))
            {
                session.Host.CompleteDialogue(dialogue.RequestId, dialogue.FirstChoice ?? 0);
            }
        }
        if (tick >= 4110 && !session.Host.Process.PlayerLocked)
        {
            session.MovePlayer(0, -1, true);
        }
        session.AdvanceTick();
    }
}
