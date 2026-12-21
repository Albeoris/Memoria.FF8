using Memoria.FF7.Resources;
using System.Text.Json;
using System.Reflection;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF7.Events;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Media;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverMixedBattleSceneTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Squall_mapping_runs_original_command_and_combined_settlement_through_the_scene(bool useLimit) => RunOpeningBattle(useLimit, useWorldSwitch: false);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void World_switch_mapping_owns_saved_gear_and_junctions_at_battle_admission(int characterId) => RunOpeningBattle(useLimit: false, useWorldSwitch: true, characterId);

    [Fact]
    public void ReassigningSquallInTheWorldEditorRestoresCloudAndRebindsBarret()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        initial.Host.Execute(new(1L << 59, 0, 7, 0, new FieldPartyCommand(FieldPartyOperation.Replace, 0, 1, 255)));
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, false);
        CombinedSessionSave outgoing = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = initial.Capture(),
            Mappings = CharacterMappingAssociations.Assign([], 0, 0),
            CharacterNameOverrides = new() { [0] = "Leon" }
        }, document);
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, outgoing, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8Root!);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.Continue(outgoing);
        Assert.Equal(0, Assert.Single(scene.Session!.GuestFieldVitals!.StoryCharacters));

        using SpriteBatch batch = new(device.Device);
        using Texture2D pixel = new(device.Device, 1, 1);
        using SystemTextRenderer text = new(device.Device);
        using MonoGameUiCanvas canvas = new(device.Device, batch, pixel, text, ff8Root!);
        using CrossoverMappingMenu menu = new(device.Device, installation, ff8Root!, outgoing.Mappings, default, default, text, canvas, () => new UiTheme(), SessionGame.Ff8, document.Characters.Records, document.Characters.ExtendedRosterEnabled);
        CharacterAppearanceMapping[]? confirmed = null;
        menu.Confirmed += selected => confirmed = selected;
        menu.Apply(MenuInput.Right);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Left);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Confirm);
        CharacterAppearanceMapping[] reassigned = Assert.IsType<CharacterAppearanceMapping[]>(confirmed);
        Assert.Equal(1, Assert.Single(reassigned).StoryCharacter);

        CombinedSessionSave away = CrossoverSaveAdapter.WithMappings(scene.Capture(), reassigned);
        WorldSwitch transaction = new(away);
        transaction.ToFf8(new(true), away.Ff7!, (_, _) => { });
        using MemoryStream save = new();
        CombinedSessionCodec.Write(save, transaction.State);
        save.Position = 0;
        WorldSwitch returning = new(Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(save)));
        returning.ToFf7(new(true), away.Ff8Payload!, CrossoverSaveAdapter.Ff8Codec, () => throw new InvalidOperationException("The away world must resume its retained session."), _ => { });
        CombinedSessionSave resumed = returning.State;
        scene.Continue(resumed);

        Assert.Null(resumed.CharacterNameOverrides);
        Assert.Equal(new Ff7MixedCombatBinding(1, 0), Assert.Single(scene.Capture().GetMixedCombatBindings()));
        Assert.Equal(1, Assert.Single(scene.Session!.GuestFieldVitals!.StoryCharacters));
        Ff7CharacterPresentationIdentity identity = Ff7CharacterPresentationIdentity.FromSave(resumed);
        Assert.Equal(new Ff7CharacterDisplayIdentity("Cloud", "Cloud", SessionGame.Ff7, 0, false), identity.Resolve(0, "Cloud"));
        Assert.Equal(SessionGame.Ff8, identity.Resolve(1, "Barret").PortraitGame);
        Assert.Equal(away.Ff8Payload, resumed.Ff8Payload);
        Assert.Equal(away.Ff7!.Progress.Party, resumed.Ff7!.Progress.Party);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllCharacterFieldRecoveryHealsMappedReserveWithoutTouchingDormantNativeRecord(bool hasActiveGuest)
    {
        const int cloud = 0;
        const int barret = 1;
        const int tifa = 2;
        const int squall = 0;
        const int zell = 1;
        const ushort poison = 2;
        const ushort reserveGuestStatus = poison | Ff7OriginSavedStatusRules.Zombie;

        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        int reserveRow = installed.FindPhysicalRow(squall);
        int otherRow = installed.FindPhysicalRow(zell);
        NativeCharacterVitals injured = installed.WithSavedHitPoints(reserveRow, 35).WithSavedHitPoints(otherRow, 70);
        injured.Records[reserveRow] = injured.Records[reserveRow] with { Status = reserveGuestStatus };
        injured.Records[otherRow] = injured.Records[otherRow] with { Status = poison };
        GameplaySaveComponentDocument origin = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(injured) };

        using Ff7Session initial = Ff7Session.NewGame(installation);
        long requestId = 1L << 59;
        Issue(initial, new FieldPartyCommand(FieldPartyOperation.Replace, cloud, barret, tifa));
        Issue(initial, new FieldPartyRecovery());
        int nativeTifaHp = ReadCharacter(initial, tifa).HitPoints;
        Issue(initial, new FieldHitPointCommand(tifa, 50, Subtract: true));
        Issue(initial, new FieldHitPointCommand(cloud, 50, Subtract: true));
        Assert.True(ReadCharacter(initial, tifa).HitPoints < nativeTifaHp);
        Issue(initial, new FieldPartyCommand(FieldPartyOperation.Replace, cloud, barret));
        CharacterAppearanceMapping[] mappings = CharacterMappingAssociations.Assign([], tifa, squall);
        if (hasActiveGuest)
        {
            mappings = CharacterMappingAssociations.Assign(mappings, barret, zell);
        }
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff7, Ff7 = initial.Capture(), Mappings = mappings }, origin);
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, source, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8Root!);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.Continue(source);
        Ff7Session session = Assert.IsType<Ff7Session>(scene.Session);
        Assert.DoesNotContain(tifa, session.Progress.Party);
        Assert.Equal(hasActiveGuest, scene.MixedCombatEnabled);
        IFf7GuestFieldEntry entry = session.BeginGuestFieldEntry!();
        int[] roster = [cloud, barret, tifa];
        IFf7GuestFieldVitals entryVitals = Assert.IsAssignableFrom<IFf7GuestFieldVitals>(entry.ForParty(roster));
        Assert.Same(entryVitals, entry.ForParty([cloud, barret, tifa]));
        var entryViews = entryVitals.ReadAll();
        ushort reserveMaximumHp = Assert.Single(entryViews, guest => guest.StoryCharacter == tifa).MaximumHp;
        Assert.Same(entryViews, entry.ForParty(roster)!.ReadAll());
        Assert.IsAssignableFrom<IFf7GuestFieldRecovery>(entryVitals).SetFieldHitPoints(tifa, 36);
        Assert.Same(entryVitals, entry.ForParty(roster));
        Assert.Equal(36, Assert.Single(entryVitals.ReadAll(), guest => guest.StoryCharacter == tifa).Hp);
        Assert.Equal(35, CrossoverSaveAdapter.ReadFf8(scene.Capture()).Characters.Records[reserveRow].HitPoints.Minimum);
        roster[2] = 255;
        Assert.Equal(hasActiveGuest ? 1 : 0, entry.ForParty(roster)?.StoryCharacters.Count ?? 0);
        Assert.Equal(hasActiveGuest ? 2 : 1, entry.ForParty([cloud, barret, tifa])!.StoryCharacters.Count);
        string dormantTifa = JsonSerializer.Serialize(ReadCharacter(session, tifa));
        int injuredCloudHp = ReadCharacter(session, cloud).HitPoints;

        Issue(session, new FieldPartyRecovery());
        Assert.True(ReadCharacter(session, cloud).HitPoints > injuredCloudHp);
        GameplaySaveComponentDocument activeOnly = CrossoverSaveAdapter.ReadFf8(scene.Capture());
        Assert.Equal(JsonSerializer.Serialize(origin.Characters.Records[reserveRow]), JsonSerializer.Serialize(activeOnly.Characters.Records[reserveRow]));
        NativeCharacterVital expectedOther = origin.Characters.Records[otherRow];
        if (hasActiveGuest)
        {
            ushort otherMaximumHp = Assert.Single(entryViews, guest => guest.StoryCharacter == barret).MaximumHp;
            expectedOther = expectedOther with { HitPoints = new(otherMaximumHp, otherMaximumHp) };
        }
        Assert.Equal(JsonSerializer.Serialize(expectedOther), JsonSerializer.Serialize(activeOnly.Characters.Records[otherRow]));
        Assert.Equal(dormantTifa, JsonSerializer.Serialize(ReadCharacter(session, tifa)));

        Issue(session, new FieldPartyRecovery(AllCharacters: true));
        CombinedSessionSave recovered = scene.Capture();
        GameplaySaveComponentDocument healed = CrossoverSaveAdapter.ReadFf8(recovered);
        NativeCharacterVital expectedReserve = origin.Characters.Records[reserveRow] with { HitPoints = new(reserveMaximumHp, reserveMaximumHp), Status = Ff7OriginSavedStatusRules.Zombie };
        Assert.Equal(JsonSerializer.Serialize(expectedReserve), JsonSerializer.Serialize(healed.Characters.Records[reserveRow]));
        NativeCharacterVital allCharactersOther = hasActiveGuest ? expectedOther with { Status = 0 } : expectedOther;
        Assert.Equal(JsonSerializer.Serialize(allCharactersOther), JsonSerializer.Serialize(healed.Characters.Records[otherRow]));
        Assert.Equal(dormantTifa, JsonSerializer.Serialize(ReadCharacter(session, tifa)));

        using MemoryStream save = new();
        CombinedSessionCodec.Write(save, recovered);
        save.Position = 0;
        scene.Continue(CombinedSessionCodec.Read(save));
        session = Assert.IsType<Ff7Session>(scene.Session);
        Assert.Equal(recovered.Ff8Payload, scene.Capture().Ff8Payload);
        Assert.Equal(dormantTifa, JsonSerializer.Serialize(ReadCharacter(session, tifa)));

        scene.SetAppearance(mappings.Where(mapping => mapping.StoryCharacter != tifa).ToArray(), null);
        byte[]? guestPayload = scene.Capture().Ff8Payload;
        Issue(session, new FieldPartyRecovery(AllCharacters: true));
        Assert.Equal(nativeTifaHp, ReadCharacter(session, tifa).HitPoints);
        Assert.Equal(guestPayload, scene.Capture().Ff8Payload);

        void Issue(Ff7Session host, FieldCommand command)
        {
            Assert.True(host.Host.Execute(new(requestId++, 0, 7, 0, command)).Completed);
        }

        static Ff7CharacterState ReadCharacter(Ff7Session host, int id)
        {
            return host.Progress.Characters.Single(character => character.Id == id);
        }
    }

    [Fact]
    public void World_switch_rejects_missing_guest_record_and_allows_clearing_the_saved_mapping()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, false);
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        CharacterAppearanceMapping[] mappings = CharacterMappingAssociations.Assign([], 0, 8);
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, Mappings = mappings };
        NotSupportedException failure = Assert.Throws<NotSupportedException>(() => CrossoverFf8BattleKit.ValidateWorldSwitchMappings(source, ff8Root!));
        Assert.Contains("extended FFVIII roster", failure.Message);

        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Texture2D pixel = new(device.Device, 1, 1);
        using SystemTextRenderer text = new(device.Device);
        using MonoGameUiCanvas canvas = new(device.Device, batch, pixel, text, ff8Root!);
        using CrossoverMappingMenu menu = new(device.Device, installation, ff8Root!, mappings, default, default, text, canvas, () => new UiTheme(), SessionGame.Ff7, document.Characters.Records, document.Characters.ExtendedRosterEnabled);
        CharacterAppearanceMapping[]? confirmed = null;
        bool cancelled = false;
        menu.Confirmed += selected => confirmed = selected;
        menu.Cancelled += () => cancelled = true;
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Cancel);
        Assert.False(cancelled);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Confirm);
        Assert.Null(confirmed);

        menu.Apply(MenuInput.Alternate);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Confirm);
        Assert.NotNull(confirmed);
        Assert.Empty(confirmed);
        CrossoverFf8BattleKit.ValidateWorldSwitchMappings(source with { Mappings = confirmed }, ff8Root!);
        CrossoverFf8BattleKit.ValidateWorldSwitchMappings(source with { Mappings = CharacterMappingAssociations.Assign([], 0, 0) }, ff8Root!);

        using CrossoverMappingMenu returning = new(device.Device, installation, ff8Root!, mappings, default, default, text, canvas, () => new UiTheme(), SessionGame.Ff8, document.Characters.Records, document.Characters.ExtendedRosterEnabled);
        returning.Confirmed += selected => confirmed = selected;
        returning.Apply(MenuInput.Down);
        returning.Apply(MenuInput.Down);
        returning.Apply(MenuInput.Down);
        returning.Apply(MenuInput.Confirm);
        Assert.Equal(mappings, confirmed);
        Assert.Equal("Cloud", Ff7CharacterPresentationIdentity.FromSave(source).Resolve(0, "Cloud").Name);
    }

    private void RunOpeningBattle(bool useLimit, bool useWorldSwitch, int characterId = 0)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets game = new(ff8Root!);
        using BattleAssets battleAssets = new(ff8Root!);
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals();
        int originRow = origin.FindPhysicalRow((byte)characterId);
        bool withGuardian = !useWorldSwitch && !useLimit;
        if (withGuardian)
        {
            origin = origin.AcquireGuardianForce(0);
            origin.GuardianForces[0] = origin.GuardianForces[0] with { Experience = 2500 };
            origin.Records[originRow] = origin.Records[originRow] with { Junction = origin.Records[originRow].Junction with { GuardianForces = 1 } };
        }
        if (useLimit)
        {
            origin = origin.WithSavedHitPoints(originRow, 60);
        }
        if (useWorldSwitch)
        {
            BattleNativePlayerStatRules rules = battleAssets.ReadPlayerNativeStatRules(origin, originRow);
            int blindSpell = Enumerable.Range(1, rules.MagicRecords.Length - 1).First(id => rules.MagicRecords[id][36] > 0 && (rules.MagicRecords[id][38] & 8) != 0);
            origin = origin.ChangeMagicStock(originRow, 1, 100, MagicOperationReason.ScriptReward, out _);
            origin = origin.ChangeMagicStock(originRow, blindSpell, 100, MagicOperationReason.ScriptReward, out _);
            byte[] junctions = origin.Records[originRow].Junction.MagicJunctions.ToArray();
            junctions[9] = 1;
            junctions[10] = (byte)blindSpell;
            NativeCharacterVital saved = origin.Records[originRow];
            origin.Records[originRow] = saved with { Weapon = characterId == 0 ? (byte)2 : saved.Weapon, Junction = saved.Junction with { MagicJunctions = junctions } };
        }
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, false) with { Characters = GameplaySaveCharacters.Capture(origin) };
        GameplaySaveProgression progression = document.Progression!;
        document = document with { Progression = progression with { Rules = progression.Rules with { Preferences = progression.Rules.Preferences with { GunbladeMode = BattleGunbladeMode.Manual } } } };
        if (useLimit)
        {
            document = document with { Limits = document.Limits with { Options = (ushort)((document.Limits.Options ?? 0) & ~0x8001) } };
        }
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff7 = initial.Capture(), Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec };
        if (withGuardian)
        {
            source = source with { GuardianExperienceRemainders = System.Collections.Immutable.ImmutableDictionary<int, decimal>.Empty.Add(0, 0.5m) };
        }
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), Movie, source, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8Root!);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.Continue(source with { MixedCombat = new(0) });
        Assert.False(scene.MixedCombatEnabled);
        using SpriteBatch batch = new(device.Device);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        ControlsProfile controls = ControlsProfile.CreateDefault()
            .WithBinding(ControlAction.RotateLeft, ControlDevice.Keyboard, new([Keys.B], []))
            .WithBinding(ControlAction.RotateRight, ControlDevice.Keyboard, new([Keys.N], []))
            .WithBinding(ControlAction.CameraLeft, ControlDevice.Keyboard, new([Keys.L], []))
            .WithBinding(ControlAction.CameraRight, ControlDevice.Keyboard, new([Keys.M], []));
        scene.ConfigureSharedControls(new KeyboardInput { Profile = controls }, new GameplayClock());
        CharacterAppearanceMapping[] mappings = CharacterMappingAssociations.Assign([], 0, characterId);
        if (useWorldSwitch)
        {
            using Texture2D pixel = new(device.Device, 1, 1);
            using SystemTextRenderer text = new(device.Device);
            using MonoGameUiCanvas canvas = new(device.Device, batch, pixel, text, ff8Root!);
            using CrossoverMappingMenu menu = new(device.Device, installation, ff8Root!, mappings, default, default, text, canvas, () => new UiTheme(), SessionGame.Ff7, document.Characters.Records, document.Characters.ExtendedRosterEnabled);
            menu.Confirmed += selectedMappings =>
            {
                Assert.Equal(mappings, selectedMappings);
                CombinedSessionSave destination = source with { Mappings = selectedMappings };
                CrossoverFf8BattleKit.ValidateWorldSwitchMappings(destination, ff8Root!);
                scene.Continue(destination);
                scene.PrepareMappedCombatForSwitch();
            };
            menu.Apply(MenuInput.Down);
            menu.Apply(MenuInput.Down);
            menu.Apply(MenuInput.Down);
            menu.Apply(MenuInput.Confirm);
        }
        else
        {
            scene.Continue(source with { Mappings = mappings, EnemyIntegration = useLimit ? new(Ff7EnemyIntegrationPreference.Disabled) : new() });
        }
        Assert.True(scene.MixedCombatEnabled);
        Ff7Session session = scene.Session!;
        Assert.True(session.Progress.FullCombatEnabled);
        ushort fieldMaximumHp = session.GuestFieldVitals!.Read().MaximumHp;
        for (int tick = 0; tick < 4500 && session.Battle is null; tick++)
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
        Assert.NotNull(session.Battle);
        FieldInfo openingField = typeof(Ff7Scene).GetField("preparedOpeningBattle", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object? opening = openingField.GetValue(scene);
        Assert.NotNull(opening);
        CrossoverMixedBattleResources.Lease openingLease = Assert.IsType<CrossoverMixedBattleResources.Lease>(opening.GetType().GetProperty("Resources")!.GetValue(opening));
        BattleAssets openingAssets = openingLease.Battle;
        uint expectedAbilityPoints = checked((uint)session.Battle.Data.Enemies.Sum(enemy => enemy.Rewards.AbilityPoints));
        using RenderTarget2D target = device.CreateTarget(320, 240);
        Draw();
        TimeSpan frameDuration = TimeSpan.FromSeconds(1d / 60);
        for (int frame = 1; frame <= 180 && scene.IsBattleEntryTransitionActive; frame++)
        {
            scene.Update(new(frame * frameDuration, frameDuration), default);
            Assert.Null(scene.Error);
        }
        Assert.False(scene.IsBattleEntryTransitionActive);
        Draw();
        Assert.Null(openingField.GetValue(scene));
        CrossoverMixedBattle openedBattle = Assert.IsType<CrossoverMixedBattle>(typeof(Ff7Scene).GetField("mixedCombat", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene));
        Assert.Same(openingLease, typeof(CrossoverMixedBattle).GetField("resources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(openedBattle));
        Assert.Same(openingAssets, typeof(CrossoverMixedBattle).GetField("assets", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(openedBattle));
        string originName = CrossoverGuestFieldVitals.ReadGuestName(document, characterId);
        Assert.Equal(originName, session.Battle!.Name(0));
        Assert.Equal((uint)Math.Min(origin.Records[originRow].HitPoints.Minimum, fieldMaximumHp), session.Battle!.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints);
        CombinedSessionSave active = scene.Capture();
        Assert.NotEmpty(active.MixedBattlePayload!);
        if (useWorldSwitch)
        {
            Assert.Equal(characterId, active.MixedCombat?.OriginCharacter);
            Assert.Equal(characterId, active.Ff7!.Battle!.GuestVitals?.OriginCharacter);
            CrossoverMixedBattleSnapshot mixed = JsonSerializer.Deserialize<CrossoverMixedBattleSnapshot>(active.MixedBattlePayload!)!;
            Assert.Equal(new Ff7GuestExperienceCurve(0, 1), mixed.ExperienceCurve);
            Assert.Equal(new Ff7GuardianExperienceCurve(0, 500), mixed.GuardianExperienceCurve);
            Assert.Equal((byte)characterId, mixed.Attack.Presentation!.Model.ModelId4);
            Assert.Equal((byte)battleAssets.WeaponDefinitions[origin.Records[originRow].Weapon].Tier, mixed.Attack.Presentation.Model.FileSelector128);
            CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(origin, battleAssets, characterId);
            Ff7BattleGuestPhysicalHit attack = CrossoverGunbladeHostAttack.ProjectContact(kit, 0);
            Assert.Equal((ushort)1, attack.Elements);
            Assert.True(attack.ElementPercent > 0);
            Assert.NotNull(attack.StatusRecord);
            Assert.NotEqual(0u, attack.StatusRecord.StatusMask & Ff7NativeBattleActionResolver.Darkness);
            ColdContinue(active);
            Assert.Equal(originName, scene.Session!.Battle!.Name(0));
            Assert.Equal(active.Ff7!.Battle!.Tick, scene.Session.Battle!.Tick);
            Assert.Equal(active.Ff7.Battle.GuestVitals, Assert.Single(scene.Session.Battle.GuestVitalsBindings));
            return;
        }
        if (useLimit)
        {
            // Choose native draws that offer Renzokuken and its finisher on the first turn.
            CrossoverMixedBattleSnapshot snapshot = JsonSerializer.Deserialize<CrossoverMixedBattleSnapshot>(active.MixedBattlePayload!)!;
            CrossoverGuestHostActionsSnapshot actions = snapshot.Actions! with { LimitSelection = new(NativeBattleRandomState.ForecastPhase(1)) };
            active = active with { MixedBattlePayload = JsonSerializer.SerializeToUtf8Bytes(snapshot with { Actions = actions }) };
        }
        scene.Continue(active);
        session = scene.Session!;
        bool submitted = false;
        bool triggered = false;
        (ushort Large, ushort Small) deliveredVibration = default;
        bool sawNativePulse = false;
        bool checkedMute = false;
        NativeVibrationSlot manualTrigger = NativeVibrationProcessState.FromColdProcess().Enqueue(VibrationProfileCatalog.BuiltIn.BattleTrigger, 3, 255).State.Slots[0];
        ControllerFeedback feedback = new((large, small) =>
        {
            deliveredVibration = (large, small);
            return true;
        });
        bool observedLimit = false;
        bool observedFinisher = false;
        int presentedContacts = 0;
        int expectedContacts = 0;
        HashSet<SceneCameraPlacement> leasedCameras = [];
        for (int frame = 0; frame < 6500 && scene.Session!.Battle is { ResultReady: false }; frame++)
        {
            Ff7BattleSession battle = scene.Session.Battle!;
            if (useLimit && battle.GuestRenderCameraOutput is { Basis: not null } lease)
            {
                leasedCameras.Add(lease);
            }
            if (useLimit && observedLimit && !observedFinisher && battle.Action?.GuestContinuation is { } continuation)
            {
                Assert.NotNull(battle.Action.GuestComposite);
                Assert.Equal(expectedContacts - 1, continuation.CompletedContacts);
                observedFinisher = true;
            }
            if (battle.ReadyPlayer == 0)
            {
                if (!submitted && useLimit)
                {
                    Ff7BattleCommandOption[] options = battle.Commands(0).Where(option => (option.CandidateTargets ?? option.ValidTargets) != 0 || option.UnsupportedReason is not null).ToArray();
                    Assert.Null(Assert.Single(options, option => option.Command == Ff7BattleCommand.Limit).UnsupportedReason);
                    Press(Keys.Right);
                    Draw();
                    Assert.Contains(scene.BattlePointerRows, pointer => pointer.Category is { Command: Ff7BattleCommand.Limit } && pointer.Argument < 0);
                    scene.Update(new(TimeSpan.Zero, TimeSpan.Zero), new KeyboardState(Keys.Right, Keys.Enter));
                    Assert.Null(scene.Error);
                    Assert.Equal(BattleWaitInteraction.Target, scene.CurrentGuestBattleInteraction);
                    Press(Keys.Enter);
                    Ff7BattleCommandQueueState queue = battle.Capture().Queue;
                    Assert.True(scene.BattleTargetConfirmationPending || queue.Ready.Any(command => command is { GuestAttack: true, CommandId: (byte)Ff7BattleCommand.Limit }), "The revealed Limit did not queue its host action or retain an in-progress target confirmation.");
                }
                else if (!scene.BattleTargetConfirmationPending)
                {
                    Press(Keys.Enter);
                    Press(Keys.Enter);
                }
                submitted = true;
            }
            if (scene.MixedTriggerWindowOpen)
            {
                if (useLimit && !observedLimit)
                {
                    Assert.NotNull(battle.Action!.GuestLimit);
                    CrossoverGuestRenzokukenHostState limit = CurrentLimit();
                    Assert.Equal((byte)0, limit.Plan.Finisher);
                    expectedContacts = (limit.Plan.Variant == 160 ? 4 : NativeBattleRenzokukenVariantProfile.ForEffect(limit.Plan.Variant).Contacts) + 1;
                    observedLimit = true;
                }
                Press(Keys.N);
                triggered = true;
            }
            scene.Update(new(TimeSpan.FromSeconds((frame + 1) / 60d), TimeSpan.FromSeconds(1d / 60)), new KeyboardState());
            Assert.Null(scene.Error);
            feedback.Update(scene.VibrationProcess, new());
            if (!sawNativePulse && scene.VibrationProcess?.Slots.Any(slot => slot.Priority == 255 && slot.A.Bytes.SequenceEqual(manualTrigger.A.Bytes) && slot.B.Bytes.SequenceEqual(manualTrigger.B.Bytes)) == true)
            {
                Assert.True(triggered);
                Assert.True(deliveredVibration.Large >= 240 * 257);
                Assert.Equal(ushort.MaxValue, deliveredVibration.Small);
                (ushort Large, ushort Small) activeOutput = deliveredVibration;
                sawNativePulse = true;
                feedback.Update(scene.VibrationProcess, new(VibrationEnabled: false));
                Assert.Equal(default, deliveredVibration);
                scene.SetFocusPaused(true);
                Assert.Null(scene.VibrationProcess);
                feedback.Update(scene.VibrationProcess, new());
                Assert.Equal(default, deliveredVibration);
                scene.SetFocusPaused(false);
                feedback.Update(scene.VibrationProcess, new());
                Assert.Equal(activeOutput, deliveredVibration);
                checkedMute = true;
            }
            Ff7BattleActionState? activeAction = scene.Session!.Battle!.Action;
            int completedContacts = activeAction?.GuestContinuation is { } parent ? parent.CompletedContacts + (activeAction.GuestComposite?.NextContact ?? 0) : activeAction?.GuestLimit?.PresentedContacts ?? 0;
            presentedContacts = Math.Max(presentedContacts, completedContacts);
            if (frame % 17 == 0)
            {
                Draw();
            }
        }
        Assert.True(submitted && triggered && sawNativePulse && checkedMute);
        Assert.Null(scene.VibrationProcess);
        Assert.Equal(default, deliveredVibration);
        if (useLimit)
        {
            Assert.True(observedLimit && observedFinisher);
            Assert.True(presentedContacts >= expectedContacts, $"Expected {expectedContacts} original Limit and finisher contacts, got {presentedContacts}.");
            Assert.True(leasedCameras.Count > 2 && leasedCameras.Select(camera => camera.FocalLength).Distinct().Count() > 1);
            Assert.Null(scene.Session!.Battle!.GuestRenderCameraOutput.Basis);
        }
        Assert.Equal(Ff7BattleOutcome.Victory, scene.Session!.Battle!.Outcome);
        Ff7BattleGuestSlotState observed = Assert.Single(scene.Session.Battle.Capture().GetGuestSlotStates());
        CombinedSessionSave? committed = null;
        scene.MixedCombatSettled += result => committed = result;
        for (int page = 0; page < 8 && scene.Session?.Battle is not null && scene.BattleResultsExitAlpha == 0; page++)
        {
            Press(Keys.Enter);
        }
        int startedFade = scene.BattleResultsExitAlpha;
        for (int frame = 1; frame <= 60 && committed is null; frame++)
        {
            scene.Update(new(frame * frameDuration, frameDuration), default);
            Assert.Null(scene.Error);
        }
        Assert.True(committed is not null, $"The victory callback did not publish settlement. Fade {startedFade}->{scene.BattleResultsExitAlpha}, outcome {scene.Session?.Battle?.Outcome}, ready {scene.Session?.Battle?.ResultReady}, active guest battle {scene.MixedCombatEnabled}, swirl {scene.IsBattleEntryTransitionActive}.");
        Assert.Null(scene.Session!.Battle);
        Assert.True(committed.GuestBattleSettlements is { Length: > 0 }, $"Mixed settlement published a field continuation without a guest receipt. Host complete count {committed.Ff7?.Progress.CompletedBattles.Length}, mixed active payload {committed.MixedBattlePayload?.Length}.");
        Assert.Equal(expectedAbilityPoints, Assert.Single(committed.Ff7!.Progress.CompletedBattles).Reward.AbilityPoints);
        Assert.Equal(2u, Assert.Single(committed.Ff7.Progress.CompletedBattles).Reward.Ff8AbilityPoints);
        NativeCharacterVital startingVitals = document.Characters.Records[originRow];
        NativeCharacterVital settledVitals = CrossoverSaveAdapter.ReadFf8(committed).Characters.Records[originRow];
        uint rawExperience = Assert.Single(committed.Ff7.Progress.CompletedBattles).Reward.Experience;
        decimal converted = rawExperience * 1000m / (characterId == 0 ? 244 : 333);
        Assert.Equal(startingVitals.Experience + (uint)converted, settledVitals.Experience);
        Assert.Equal(converted % 1, committed.GuestExperienceRemainders![characterId], 12);
        Assert.Equal(committed.GuestExperienceRemainders, scene.Capture().GuestExperienceRemainders);
        CombinedSessionSave retained = scene.RetainDormantWorld(new() { ActiveGame = SessionGame.Ff7, Ff7 = committed.Ff7 });
        Assert.Equal(committed.GuestExperienceRemainders, retained.GuestExperienceRemainders);
        if (withGuardian)
        {
            decimal guardianGain = 0.5m + rawExperience * 500m / 244;
            Assert.Equal(2500u + (uint)guardianGain, CrossoverSaveAdapter.ReadFf8(committed).Characters.GuardianForces[0].Experience);
            Assert.Equal(guardianGain % 1, committed.GuardianExperienceRemainders![0], 12);
            Assert.Equal(committed.GuardianExperienceRemainders, scene.Capture().GuardianExperienceRemainders);
            Assert.Equal(committed.GuardianExperienceRemainders, retained.GuardianExperienceRemainders);
        }
        Assert.Equal(unchecked((ushort)(startingVitals.KillCount + observed.KillsObserved)), settledVitals.KillCount);
        Assert.Equal(startingVitals.DeathCount is ushort startingDeaths ? unchecked((ushort)(startingDeaths + observed.DeathsObserved)) : (ushort?)null, settledVitals.DeathCount);
        Assert.Null(committed.MixedBattlePayload);
        Assert.True(scene.MixedCombatEnabled);
        output.WriteLine($"Guest scene rendered and settled request {committed.GuestBattleSettlements![0].RequestId}, origin HP {committed.GuestBattleSettlements[0].SettledHp}");
        if (useLimit)
        {
            return;
        }
        Press(Keys.V);
        scene.Session.AdvanceTick();
        if (!useWorldSwitch)
        {
            VerifyFieldMenu();
        }
        string dormant = JsonSerializer.Serialize(scene.Session.Progress.Characters.Single(character => character.Id == 0));
        int fieldActor = scene.Session.Host.Process.Actors.Single(actor => actor.PlayerControlled).Entity;
        scene.Session.Host.Execute(new(9000001, fieldActor, 7, 0, new FieldHitPointCommand(0, -100)));
        Assert.Equal((ushort)(committed.GuestBattleSettlements[0].SettledHp - 100), scene.Session.GuestFieldVitals!.Read().Hp);
        scene.Session.Host.Execute(new(9000002, fieldActor, 7, 0, new FieldPartyRecovery(true)));
        Assert.Equal((ushort)486, scene.Session.GuestFieldVitals.Read().Hp);
        Assert.Equal(dormant, JsonSerializer.Serialize(scene.Session.Progress.Characters.Single(character => character.Id == 0)));

        void VerifyFieldMenu()
        {
            Ff7Session field = scene.Session!;
            bool FieldMenuAvailable() => field.CanUsePlayerMenu;
            for (int tick = 0; tick < 300 && !FieldMenuAvailable(); tick++)
            {
                foreach (Ff7Dialogue dialogue in field.Host.Process.Dialogues.Where(dialogue => !dialogue.Completed))
                {
                    field.Host.CompleteDialogue(dialogue.RequestId, dialogue.FirstChoice ?? 0);
                }
                field.AdvanceTick();
            }
            Ff7FieldProcess process = field.Host.Process;
            Assert.True(FieldMenuAvailable(), $"Post-battle menu gate at {field.Field.Name}: pending={field.HasPendingTick}, command={process.GlobalCommand}, locked={process.PlayerLocked}, menuDisabled={process.MenuDisabled}, dialogues={process.Dialogues.Count(dialogue => !dialogue.Completed)}.");
            Assert.False(field.CanSave);
            scene.Update(new(TimeSpan.Zero, TimeSpan.Zero), new KeyboardState());
            if (!scene.IsPlayerMenuOpen)
            {
                Press(Keys.V);
            }
            MenuController ff7 = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
            Assert.Equal("Final Fantasy VII", ff7.CurrentScreen.Title);
            Assert.Equal(new[] { "items", "magic", "materia", "equip", "status", "order", "limit", "config", "mods", "phs", "save" }, ff7.Entries.Take(11).Select(entry => entry.Id));
            ff7.SelectEntry("main", "switch-party-menu");
            ff7.Navigate(MenuInput.Confirm);
            MenuController guestRoot = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
            guestRoot.SelectEntry("main", "switch-party-menu");
            guestRoot.Navigate(MenuInput.Confirm);
            Assert.Same(ff7, scene.ActivePlayerMenu);
            Press(Keys.N);
            MenuController ff8 = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
            Assert.Equal("Final Fantasy VIII", ff8.CurrentScreen.Title);
            Assert.Equal(characterId, Assert.Single(ff8.Data.Characters, character => character.InParty).NativeId);
            Draw();
            CombinedSessionSave before = scene.Capture();
            GameplaySaveComponentDocument beforeGuest = CrossoverSaveAdapter.ReadFf8(before);
            ff8.Execute(new MenuAction("attack-mode", Value: "SmartMagic"));
            CombinedSessionSave after = scene.Capture();
            GameplaySaveComponentDocument afterGuest = CrossoverSaveAdapter.ReadFf8(after);
            Assert.Equal(MagicAttackMode.SmartMagic, afterGuest.Characters.Restore(game.ReadNewGameCharacterVitals()).MagicSystem.AttackModes[originRow]);
            Assert.Equal(beforeGuest.Characters.CombatParty, afterGuest.Characters.CombatParty);
            Assert.Equal(JsonSerializer.Serialize(beforeGuest.Progression), JsonSerializer.Serialize(afterGuest.Progression));
            Assert.Equal(JsonSerializer.Serialize(before.Ff7), JsonSerializer.Serialize(after.Ff7));
            NativeCharacterVitals beforeSort = afterGuest.RestoreCharacterVitals(game.ReadNewGameCharacterVitals());
            MenuAction sort = Assert.IsType<MenuAction>(ff8.Data.MagicSortChoices.First().Action);
            ff8.Execute(sort);
            CombinedSessionSave sorted = scene.Capture();
            GameplaySaveComponentDocument sortedGuest = CrossoverSaveAdapter.ReadFf8(sorted);
            NativeCharacterVitals afterSort = sortedGuest.RestoreCharacterVitals(game.ReadNewGameCharacterVitals());
            Assert.Equal(beforeSort.GetMagicInventory(originRow).OrderBy(stock => stock.SpellId), afterSort.GetMagicInventory(originRow).OrderBy(stock => stock.SpellId));
            Assert.Equal(afterGuest.Characters.CombatParty, sortedGuest.Characters.CombatParty);
            Assert.Equal(JsonSerializer.Serialize(after.Ff7), JsonSerializer.Serialize(sorted.Ff7));
            Press(Keys.B);
            Assert.Same(ff7, scene.ActivePlayerMenu);
            Press(Keys.RightShift);
            Assert.Same(ff7, scene.ActivePlayerMenu);
            Press(Keys.LeftShift);
            Assert.Same(ff7, scene.ActivePlayerMenu);
            Press(Keys.M);
            Assert.Same(ff8, scene.ActivePlayerMenu);
            Press(Keys.L);
            Assert.Same(ff7, scene.ActivePlayerMenu);
            PressController(Buttons.LeftShoulder);
            Assert.Same(ff8, scene.ActivePlayerMenu);
            PressController(Buttons.RightShoulder);
            Assert.Same(ff7, scene.ActivePlayerMenu);
            PressController(Buttons.LeftTrigger);
            Assert.Same(ff8, scene.ActivePlayerMenu);
            PressController(Buttons.RightTrigger);
            Assert.Same(ff7, scene.ActivePlayerMenu);
            Press(Keys.V);
            Assert.False(scene.IsPlayerMenuOpen);
            Press(Keys.V);
            Assert.Same(ff7, scene.ActivePlayerMenu);
            Press(Keys.V);

            void PressController(Buttons button)
            {
                GameTime time = new(TimeSpan.Zero, TimeSpan.Zero);
                scene.Update(time, default, new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.None));
                scene.Update(time, default, new GamePadState(Vector2.Zero, Vector2.Zero, button == Buttons.LeftTrigger ? 1 : 0, button == Buttons.RightTrigger ? 1 : 0, button));
                Assert.Null(scene.Error);
            }
        }

        CrossoverGuestRenzokukenHostState CurrentLimit()
        {
            CrossoverMixedBattle combat = Assert.IsType<CrossoverMixedBattle>(typeof(Ff7Scene).GetField("mixedCombat", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene));
            CrossoverGuestHostActions guest = Assert.IsType<CrossoverGuestHostActions>(combat.GuestAt(0));
            return Assert.IsType<CrossoverGuestRenzokukenHostState>(typeof(CrossoverGuestHostActions).GetField("limit", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(guest));
        }

        void Press(Keys key)
        {
            scene.Update(new(TimeSpan.Zero, TimeSpan.Zero), new KeyboardState());
            scene.Update(new(TimeSpan.Zero, TimeSpan.Zero), new KeyboardState(key));
            Assert.Null(scene.Error);
        }

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new(0, 0, 320, 240));
            Assert.Null(scene.Error);
            Assert.True(GpuTestDevice.Read(target).Select(pixel => pixel.PackedValue).Distinct().Count() > 16);
        }

        void ColdContinue(CombinedSessionSave saved)
        {
            using MemoryStream standalone = new();
            CombinedSessionCodec.Write(standalone, saved);
            standalone.Position = 0;
            scene.Continue(CombinedSessionCodec.Read(standalone));
            Draw();
        }

        Ff7MovieSource Movie(int id)
        {
            Ff7MovieResources resource = Ff7MovieResources.Load(installation, id);
            Ff7MovieCameraTrack? track = resource.Cameras is { } cameras ? new(cameras) : null;
            return new(resource.Path, new MovieInformation(320, 240, 15, 120, 1800), 1800, 15) { CameraRecordCount = resource.Cameras?.Count ?? 0, SnapshotCameraFrame = track is null ? null : (frame, words) => track.SnapshotAt(frame, words) };
        }
    }
}
