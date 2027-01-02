using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossWorldSessionTests
{
    [Fact]
    public void SameSlotNumbersBelongToDifferentWorlds()
    {
        CharacterAppearanceMapping[] roles = [];
        foreach (SessionGame host in CrossWorldSession.Worlds)
        {
            int role = 0;
            foreach (SessionGame origin in CrossWorldSession.Worlds.Where(source => source != host))
            {
                roles = CharacterMappingAssociations.Assign(roles, host, role++, origin, 0);
            }
        }
        CombinedSessionSave all = RoundTrip(new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff9Payload = [9],
            Ff8Payload = [8],
            Ff8PayloadFormat = "test",
            Ff7 = CrossoverSaveAdapterTests.Ff7Fixture(),
            Mappings = roles
        });
        Assert.Equal(2, all.Version);
        Assert.Equal(6, all.Mappings.Length);
        Assert.Single(all.Ff8GuestsInFf7);
        foreach (SessionGame host in CrossWorldSession.Worlds)
        {
            Assert.Equal(2, all.MappingsFor(host).Length);
        }
        CharacterAppearanceMapping[] moved = CharacterMappingAssociations.Assign(all.Mappings, SessionGame.Ff9, 3, SessionGame.Ff7, 0);
        Assert.Equal(6, moved.Length);
        Assert.Contains(moved, m => m.StoryGame == SessionGame.Ff9 && m.StoryCharacter == 3 && m.AppearanceGame == SessionGame.Ff7);
        Assert.Equal(5, CrossoverSaveAdapter.WithoutExtendedRosterMappings(CharacterMappingAssociations.Assign(roles, SessionGame.Ff7, 0, SessionGame.Ff8, 8)).Length);
        Assert.Throws<InvalidDataException>(() => WorldRoster.Validate([.. roles, new(SessionGame.Ff9, 5, SessionGame.Ff7, 0, CharacterMappingAssociations.GuestProfile)]));
        Assert.Throws<NotSupportedException>(() => WorldRoster.Validate([new(SessionGame.Ff9, 0, SessionGame.Ff9, 1, CharacterMappingAssociations.GuestProfile)]));
    }

    [Fact]
    public void CurrentEnvelopeRejectsDuplicateGuestsWithoutUpgradingAnUnknownVersion()
    {
        CombinedSessionSave one = new() { ActiveGame = SessionGame.Ff9, Ff9Payload = [9] };
        CharacterAppearanceMapping first = CharacterMappingAssociations.Assign([], 0, 0).Single();
        Assert.Throws<InvalidDataException>(() => RoundTrip(one with { Mappings = [first, first with { StoryCharacter = 1 }] }));
        Assert.Throws<InvalidDataException>(() => RoundTrip(one with { Version = 3 }));
    }

    [Fact]
    public void OneSourceIsPreservedAcrossRemappingAndReload()
    {
        CombinedSessionSave home = new() { ActiveGame = SessionGame.Ff9, Ff9Payload = [9] };
        CombinedSessionSave source = new() { ActiveGame = SessionGame.Ff7, Ff7 = CrossoverSaveAdapterTests.Ff7Fixture() };
        CombinedSessionSave linked = RoundTrip(CrossWorldSession.AttachSource(home, source));
        Assert.Equal(1, RoundTrip(source).Version);
        Assert.True(linked.ImportedSource);
        Assert.Equal(source.Ff7!.Progress.Gil, linked.Ff7!.Progress.Gil);
        Assert.Equal(home.Ff9Payload, linked.Ff9Payload);
        Assert.Null(home.Ff7);
        Assert.Null(source.Ff9Payload);
        Assert.Throws<InvalidOperationException>(() => CrossWorldSession.AttachSource(home, home));
        Assert.Throws<InvalidOperationException>(() => CrossWorldSession.AttachSource(linked, new() { Ff8Payload = [8], Ff8PayloadFormat = "test" }));
        Assert.Throws<InvalidDataException>(() => CrossoverSaveAdapter.SelectWorld(linked, SessionGame.Ff8));
        Assert.Equal(SessionGame.Ff7, CrossoverSaveAdapter.SelectWorld(linked, SessionGame.Ff7).ActiveGame);
        Assert.Equal(SessionGame.Ff9, linked.ActiveGame);
        Assert.Throws<InvalidDataException>(() => (linked with { Ff9Payload = [] }).Validate());
    }

    [Theory]
    [InlineData(true, SessionGame.Ff8)]
    [InlineData(false, SessionGame.Ff8)]
    [InlineData(true, SessionGame.Ff9)]
    [InlineData(false, SessionGame.Ff9)]
    public void AttachingAWorldKeepsSevensCombatSettingsWithoutRecordingTravel(bool turnBased, SessionGame origin)
    {
        CombinedSessionSave home = new() { ActiveGame = SessionGame.Ff7, Ff7 = CrossoverSaveAdapterTests.Ff7Fixture(), EnemyIntegration = new(), TurnBasedBattle = turnBased };
        CombinedSessionSave source = origin == SessionGame.Ff8
            ? new() { ActiveGame = origin, Ff8Payload = [8], Ff8PayloadFormat = "test" }
            : new() { ActiveGame = origin, Ff9Payload = [9] };
        CombinedSessionSave edited = RoundTrip(WorldSwitch.Prepare(CrossWorldSession.AttachSource(home, source), SessionGame.Ff7));
        Assert.Equal(turnBased ? BattleAtbMode.TurnBased : BattleAtbMode.Normal, Ff7Scene.ReadBattleAtbMode(edited.TurnBasedBattle));
        Assert.Equal(home.EnemyIntegration, edited.EnemyIntegration);
        Assert.False(edited.EnemyIntegration!.Effective);
    }

    [Fact]
    public void AutomaticIntegrationRequiresTravelFromEightAndRemembersItAfterPartyEdits()
    {
        CombinedSessionSave journey = new() { ActiveGame = SessionGame.Ff9, Ff9Payload = [9], Ff8Payload = [8], Ff8PayloadFormat = "test", Ff7 = CrossoverSaveAdapterTests.Ff7Fixture(), EnemyIntegration = new() };
        CombinedSessionSave fromNine = WorldSwitch.Prepare(journey, SessionGame.Ff7);
        Assert.False(fromNine.EnemyIntegration!.Effective);
        CombinedSessionSave fromEight = WorldSwitch.Prepare(WorldSwitch.Prepare(fromNine, SessionGame.Ff8), SessionGame.Ff7);
        Assert.True(fromEight.EnemyIntegration!.Effective);
        Assert.True(RoundTrip(WorldSwitch.Prepare(fromEight, SessionGame.Ff7)).EnemyIntegration!.Effective);
    }

    [Fact]
    public void SharedQuickSaveCanBeReadButNotPrunedByAnotherWorld()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(temp.FullName, "quick-0000000001.json");
            CombinedSessionSave save = new() { ActiveGame = SessionGame.Ff9, Ff9Payload = [1], Ff7 = CrossoverSaveAdapterTests.Ff7Fixture() };
            CombinedSessionCodec.Save(path, save);
            PlayerSaveStore store = new(Path.Combine(temp.FullName, "other"), temp.FullName, discoverOriginalSaves: false, game: SessionGame.Ff7);
            Assert.Equal(SessionGame.Ff7, store.LoadFf7(0).ActiveGame);
            store.SetQuickSaveCount(1);
            store.SaveFf7(0, CrossoverSaveAdapter.SelectWorld(save, SessionGame.Ff7));
            Assert.Equal(SessionGame.Ff9, CrossoverSaveAdapter.ReadEnvelope(path)!.ActiveGame);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Fact]
    public void InventoryArithmeticClampsBeforeNarrowing()
    {
        GameProgress progress = new() { Gil = 920 };
        progress.ChangeGil(int.MaxValue);
        progress.AddItem(3, 5);
        progress.AddItem(3, int.MaxValue);
        Assert.Equal(9999999, progress.Gil);
        Assert.Equal(99, progress.ItemCount(3));
    }

    [Fact]
    public void InvalidRosterCannotPartiallyRebindEventsOrCorruptTheNextWorld()
    {
        LaunchOptions options = new();
        Assert.SkipUnless(CrossWorldSession.Installed(options, SessionGame.Ff9), "Select an installed FFIX.");
        using Ff9GameStart start = new(options.Ff9GameDirectory!, "US", "");
        Ff9Session session = Ff9Session.NewGame(start.Resources);
        int[] before = [.. session.Machine.PartyIds];
        Assert.Throws<ArgumentException>(() => session.Machine.BindParty([1, 2, 3, 4, 5]));
        Assert.Equal(before, session.Machine.PartyIds);
        session.Progress.Inventory[1] = -1;
        Assert.Throws<InvalidDataException>(() => Ff9Session.Restore(start.Resources, session.Capture()));
        session.Progress.Inventory[1] = 0;
        session.Progress.Party = null!;
        Assert.Throws<InvalidDataException>(() => Ff9Session.Restore(start.Resources, session.Capture()));
    }

    [Fact]
    public void CrossWorldPickerCannotRemapAnOngoingBattleInsideAnEnvelope()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(temp.FullName, "battle.ffsave");
            byte[] header = """{"Version":2,"Language":"US"}"""u8.ToArray();
            CombinedSessionCodec.Save(path, new() { ActiveGame = SessionGame.Ff9, Ff9Payload = header });
            Assert.Throws<InvalidOperationException>(() => CrossWorldSession.ReadSource(path, new()));
            Assert.Equal(header, CrossoverSaveAdapter.ReadEnvelope(path)!.Ff9Payload);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Fact]
    public void MissingGuestInstallationKeepsTheOriginalTitleLanguageAndAllowsRetry()
    {
        LaunchOptions options = new();
        Assert.SkipUnless(CrossWorldSession.Installed(options, SessionGame.Ff9), "Select an installed FFIX.");
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(temp.FullName, "party.ffsave");
            using Ff9GameStart original = new(options.Ff9GameDirectory!, "US", path);
            CharacterAppearanceMapping[] roles = CharacterMappingAssociations.Assign([], SessionGame.Ff9, 0, SessionGame.Ff7, 0);
            CombinedSessionSave save = new() { ActiveGame = SessionGame.Ff9, Mappings = roles, Ff7 = CrossoverSaveAdapterTests.Ff7Fixture(), Ff9Payload = original.Open(null, true).Capture() };
            CombinedSessionCodec.Save(path, save);
            using Ff9GameStart start = new(options.Ff9GameDirectory!, "FR", path);
            var prior = start.Resources;
            start.PrepareGuests = (_, envelope) =>
            {
                using CrossoverAppearance? appearance = CrossoverAppearance.Create(envelope, options with { Ff7GameDirectory = null });
            };
            Assert.Null(start.UpdateTitle(new() { MenuVertical = 1, Confirm = true }));
            Assert.NotNull(start.Notice);
            Assert.Null(start.Envelope);
            Assert.Same(prior, start.Resources);
            Assert.Equal("FR", start.Resources.Language);
            start.PrepareGuests = null;
            Assert.NotNull(start.UpdateTitle(new() { Confirm = true }));
            Assert.Equal("US", start.Resources.Language);
            Assert.NotNull(start.Envelope);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    [Fact]
    public void InstalledThreeWorldSaveResumesEachNativeOwner()
    {
        LaunchOptions options = new();
        Assert.SkipUnless(CrossWorldSession.Worlds.All(game => CrossWorldSession.Installed(options, game)), "Select all three installed games.");
        CharacterAppearanceMapping[] roles = CharacterMappingAssociations.Assign([], SessionGame.Ff9, 0, SessionGame.Ff8, 0);
        roles = CharacterMappingAssociations.Assign(roles, SessionGame.Ff9, 1, SessionGame.Ff7, 0);
        CombinedSessionSave original = CrossWorldSession.Prepare(new() { ActiveGame = SessionGame.Ff9 }, SessionGame.Ff9, roles, options);
        using Ff9GameStart start = new(options.Ff9GameDirectory!, "FR", "");
        Ff9Session ninth = start.RestoreCombined(RoundTrip(original), true);
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(original, options);
        CrossoverFf9Host host = CrossoverFf9Host.Attach(ninth, original, options, appearance);
        Assert.Equal(9, ninth.Progress.Party.Members.Length);
        Assert.NotEmpty(ninth.CharacterName(ninth.Progress.Party.Members[0]));
        Assert.NotEmpty(ninth.CharacterName(ninth.Progress.Party.Members[1]));
        ninth.Tick(default);
        ninth.Progress.ChangeGil(23);
        int gil = ninth.Progress.Gil;
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(temp.FullName, "worlds.ffsave");
            CrossWorldSession.WriteFf9(path, ninth, host);
            CombinedSessionSave saved = CrossWorldSession.ReadSource(path, options);
            CombinedSessionSave eighth = CrossWorldSession.Prepare(saved, SessionGame.Ff8, roles, options);
            PreparedCrossover loaded = Program.PrepareCombined(options, eighth);
            Assert.Equal("start0", loaded.Ff8.FieldName);
            Assert.NotNull(loaded.Ff8.CharacterVitals);
            GameplaySaveComponentDocument document = CrossoverSaveAdapter.ReadFf8(eighth);
            NativeCharacterVitals before = loaded.Ff8.CharacterVitals!;
            Assert.False(before.IsGuardianAvailable(2));
            NativeCharacterVitals acquired = before.AcquireGuardianForce(2);
            eighth = CrossoverSaveAdapter.WithFf8(eighth, document with { Characters = GameplaySaveCharacters.Capture(acquired), Economy = document.Economy with { Gil = 591 } });
            CombinedSessionSave seventh = CrossWorldSession.Prepare(RoundTrip(eighth), SessionGame.Ff7, roles, options);
            Assert.Equal(591u, Program.PrepareCombined(options, seventh).Ff8.Economy!.Gil);
            Assert.Equal(original.Ff7!.Vm.Tick, seventh.Ff7!.Vm.Tick);
            CombinedSessionSave returned = CrossWorldSession.Prepare(RoundTrip(seventh), SessionGame.Ff9, roles, options);
            Ff9Session resumed = start.RestoreCombined(returned, true);
            Assert.Equal(gil, resumed.Progress.Gil);
            Assert.Equal(ninth.Progress.Ticks, resumed.Progress.Ticks);
            resumed.Tick(default);
            Assert.True(resumed.Progress.Ticks > ninth.Progress.Ticks);
            Assert.Equal(591u, CrossoverSaveAdapter.ReadFf8(returned).Economy.Gil);
            Assert.True(CrossoverSaveAdapter.ReadFf8(returned).RestoreCharacterVitals(before).IsGuardianAvailable(2));
            Assert.False(CrossoverSaveAdapter.ReadFf8(original).RestoreCharacterVitals(before).IsGuardianAvailable(2));
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private static CombinedSessionSave RoundTrip(CombinedSessionSave save)
    {
        using MemoryStream data = new();
        CombinedSessionCodec.Write(data, save);
        data.Position = 0;
        return CombinedSessionCodec.Read(data);
    }
}
