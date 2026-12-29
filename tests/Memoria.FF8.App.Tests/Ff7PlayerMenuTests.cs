using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7PlayerMenuTests
{
    [Fact]
    public void GuestPageHasOnlyUniqueFf8CommandsAndRequiresAnActivePartyBinding()
    {
        Ff7MixedCombatBinding[] bindings = [new(0, 4), new(2, 0), new(3, 1)];
        Assert.Empty(Ff7Scene.ActiveGuestCharacters(bindings, [1, 255, 255]));
        Assert.Equal(new[] { 0, 4 }, Ff7Scene.ActiveGuestCharacters(bindings, [2, 1, 0]));

        MenuData data = new();
        data.Characters.Add(new MenuCharacter { Id = "character-0", Name = "Squall", InParty = true });
        MenuController menu = new(() => data) { ShowMainScreenTitle = true };
        Ff7Scene.RegisterGuestMainMenu(menu);
        menu.Open();
        Assert.Equal("Final Fantasy VIII", menu.CurrentScreen.Title);
        Assert.Equal(new[] { "junction", "magic", "gf", "ability", "switch", "card", "status", "tutorial" }, menu.Entries.Select(entry => entry.Destination));
        menu.SelectEntry("main", "magic");
        menu.Navigate(MenuInput.Confirm);
        Assert.True(menu.IsSelectingCharacter);
    }

    [Fact]
    public void Ff7ClockTicksRefreshBothMenuReadoutsWithoutReprojectingStock()
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        Ff7Session session = (Ff7Session)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Session));
        typeof(Ff7Scene).GetProperty(nameof(Ff7Scene.Session))!.SetValue(scene, session);
        SetClock(58);

        int hostReads = 0;
        int guestReads = 0;
        int guestStock = 2;
        MenuController host = new(() =>
        {
            hostReads++;
            return new MenuData { PlayTime = TimeSpan.FromSeconds(session.Clock.ElapsedSeconds) };
        });
        MenuController guest = new(() =>
        {
            guestReads++;
            MenuData data = new() { PlayTime = TimeSpan.FromSeconds(session.Clock.ElapsedSeconds) };
            data.Items.Add(new MenuItem { Id = "item", Quantity = guestStock });
            data.SupportedActions.Add("spend-guest-stock");
            return data;
        }, _ => guestStock--);
        Ff7Scene.RegisterGuestMainMenu(guest);
        typeof(Ff7Scene).GetField("playerMenu", members)!.SetValue(scene, host);
        typeof(Ff7Scene).GetField("guestPlayerMenu", members)!.SetValue(scene, guest);
        host.Open();
        guest.Open();
        MenuData oldHost = host.Data;
        MenuData oldGuest = guest.Data;
        UiView hostView = host.BuildView();
        UiView guestView = guest.BuildView();

        RefreshAt(59);
        Assert.Equal(TimeSpan.FromSeconds(59), host.Data.PlayTime);
        Assert.Equal(TimeSpan.FromSeconds(59), guest.Data.PlayTime);
        Assert.Same(hostView, host.BuildView());
        Assert.Same(guestView, guest.BuildView());

        RefreshAt(60);
        Assert.Equal(TimeSpan.FromMinutes(1), host.Data.PlayTime);
        Assert.Equal(TimeSpan.FromMinutes(1), guest.Data.PlayTime);
        Assert.NotSame(hostView, host.BuildView());
        UiView guestMinuteView = guest.BuildView();
        Assert.NotSame(guestView, guestMinuteView);
        Assert.Same(oldHost, host.Data);
        Assert.Same(oldGuest, guest.Data);
        Assert.Equal(1, hostReads);
        Assert.Equal(1, guestReads);

        guest.Execute(new("spend-guest-stock"));
        Assert.NotSame(oldGuest, guest.Data);
        Assert.NotSame(guestMinuteView, guest.BuildView());
        Assert.Equal(TimeSpan.FromMinutes(1), guest.Data.PlayTime);
        Assert.Equal(1, Assert.Single(guest.Data.Items).Quantity);
        Assert.Equal(2, guestReads);
        Assert.Equal(1, hostReads);

        void SetClock(uint seconds)
        {
            Ff7Progress progress = new()
            {
                InitialKernelData = [1],
                Characters = [],
                Party = [255, 255, 255],
                Inventory = [],
                Materia = [],
                Clock = new Ff7ClockState(seconds)
            };
            typeof(Ff7Session).GetProperty(nameof(Ff7Session.Progress))!.SetValue(session, progress);
        }

        void RefreshAt(uint seconds)
        {
            SetClock(seconds);
            typeof(Ff7Scene).GetField("playerMenuClockChanged", members)!.SetValue(scene, true);
            typeof(Ff7Scene).GetMethod("RefreshPlayerMenuPresentation", members)!.Invoke(scene, null);
        }
    }

    [Fact]
    public void MenuStatPublicationLeavesDormantFf7GuestGearOutsideTheNativePartyCalculation()
    {
        byte[] native = new byte[132];
        Array.Fill(native, byte.MaxValue, 64, 64);
        byte[] dormant = native.ToArray();
        dormant[64] = 0;
        Ff7Progress progress = new() { InitialKernelData = [1], Characters = [new(0, "Cloud", 6, 100, 314, 54, dormant), new(1, "Barret", 7, 120, 400, 30, native)], Party = [0, 1, 255], Inventory = [], Materia = [] };
        short[] modifiers = new short[17 * 8];
        Assert.Throws<InvalidDataException>(() => Ff7NativePartyRecovery.Publish(progress, [], modifiers));

        Ff7PartyRecoveryResult published = Ff7NativePartyRecovery.Publish(progress, [], modifiers, [0]);
        Assert.Same(progress.Characters[0], published.Progress.Characters[0]);
        Assert.NotSame(progress.Characters[1], published.Progress.Characters[1]);
        Assert.Equal(progress.Party, published.Progress.Party);
        Assert.False(published.Underwater);
    }

    [Fact]
    public void OrdinaryFieldMenuDoesNotRequireSavePermissionAndRejectsNativeInteractions()
    {
        Ff7FieldProcess idle = new();
        Assert.True(Ff7Session.CanOpenFieldPlayerMenu(idle));
        Assert.False(Ff7Session.CanOpenFieldPlayerMenu(idle with { MenuDisabled = true }));
        Assert.False(Ff7Session.CanOpenFieldPlayerMenu(idle with { PlayerLocked = true }));
        Assert.False(Ff7Session.CanOpenFieldPlayerMenu(idle with { GlobalCommand = Ff7GlobalCommand.Menu }));
        Assert.False(Ff7Session.CanOpenFieldPlayerMenu(idle with { Dialogues = [new(1, 0, 0, null, null, 0)] }));
    }

    [Fact]
    public void FieldLocationUsesAssignedNativeTextAndKeepsAmbiguousLegacyZeroUnknown()
    {
        ReadOnlyMemory<byte>[] texts = [new byte[] { 0x29, 0x4E, 0x4E }, new byte[] { 0x34, 0x4F, 0x57, 0x45, 0x52, 0xE7, 0x27, 0x41, 0x54, 0x45 }, new byte[] { 0xEA }];
        Ff7FieldProcess legacy = JsonSerializer.Deserialize<Ff7FieldProcess>("{\"MapName\":0}")!;
        Assert.Null(Ff7PlayerMenuProjection.FieldLocationName(legacy, texts));
        Assert.Equal("Inn", Ff7PlayerMenuProjection.FieldLocationName(legacy with { MapNameAssigned = true }, texts));
        Assert.Equal("Tower Gate", Ff7PlayerMenuProjection.FieldLocationName(legacy with { MapName = 1 }, texts));
        Assert.Null(Ff7PlayerMenuProjection.FieldLocationName(legacy with { MapName = 2 }, texts));
        Assert.Null(Ff7PlayerMenuProjection.FieldLocationName(legacy with { MapName = 3 }, texts));
    }

    [Fact]
    public void WorldMenuKeepsNativeModelTerrainControlAndFadeGatesWithoutRequiringTheSaveBit()
    {
        Ff7WorldProcess idle = new(0, 0, 1, null!, [new(0)], 0, true, 0, 0, null, [], -1, new(), 0, 0, MainState: 1, FadeAlpha: 0, FadeDisplayedAlpha: 0);
        string before = JsonSerializer.Serialize(idle);
        Assert.True(Ff7Session.CanOpenWorldPlayerMenu(idle));
        Assert.False(Ff7Session.CanOpenWorldPlayerMenu(idle with { MovementEnabled = false }));
        Assert.True(Ff7Session.CanOpenWorldPlayerMenu(idle with { ControlLock = 1 }));
        Assert.True(Ff7Session.CanOpenWorldPlayerMenu(idle with { ControlLock = 3 }));
        Assert.False(Ff7Session.CanOpenWorldPlayerMenu(idle with { ControlLock = 3, MovementEnabled = false }));
        Assert.False(Ff7Session.CanOpenWorldPlayerMenu(idle with { Entities = [new(0, Terrain: 14)] }));
        Assert.False(Ff7Session.CanOpenWorldPlayerMenu(idle with { ControlledModel = 4, Entities = [new(4)] }));
        Assert.False(Ff7Session.CanOpenWorldPlayerMenu(idle with { ControlledModel = 13, Entities = [new(13)] }));
        Assert.True(Ff7Session.CanOpenWorldPlayerMenu(idle with { ControlledModel = 6, Entities = [new(6)] }));
        Assert.False(Ff7Session.CanOpenWorldPlayerMenu(idle with { FadeDisplayedAlpha = 1 }));
        Assert.False(Ff7Session.CanOpenWorldPlayerMenu(idle with { Dialogue = new(1, 0, 0, null, null, 0) }));
        Assert.Equal(before, JsonSerializer.Serialize(idle));
    }

    [Fact]
    public void InventoryAndMappedPartyProjectionPreservesNativeProgressAndMainPartyOrder()
    {
        Ff7Progress progress = new() { InitialKernelData = [1], Characters = [new(0, "Cloud", 6, 100, 314, 54, new byte[132]), new(1, "Barret", 7, 120, 400, 30, new byte[132])], Party = [1, 0, 255], Inventory = [new(0, 3), new(1, 0)], Materia = [], Gil = 240 };
        string before = JsonSerializer.Serialize(progress);
        Ff7CharacterPresentationIdentity identity = new([new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)]);
        MenuData menu = Ff7PlayerMenuProjection.Create(progress, progress.Party, identity, new Dictionary<int, string> { [0] = "Potion" }, new Dictionary<int, string> { [0] = "Restores HP by 100" }, "field", TimeSpan.FromSeconds(12), false, value => new(value.PortraitGame == SessionGame.Ff8 ? UiImageKind.CharacterPortrait : UiImageKind.HostArtwork, value.PortraitCharacter));
        Assert.Equal(new[] { "Barret", "Squall" }, menu.Characters.Select(character => character.Name));
        Assert.Equal(new UiImageSource(UiImageKind.CharacterPortrait, 0), menu.Characters[1].Portrait);
        Assert.Equal("Potion", Assert.Single(menu.Items).Name);
        Assert.Equal("Restores HP by 100", menu.Items[0].Description);
        Assert.Equal(3, menu.Items[0].Quantity);
        Assert.False(menu.SaveAvailable);
        Assert.False(menu.ShowSeeDRank);
        Assert.True(new MenuData().ShowSeeDRank);
        Assert.DoesNotContain("item-use", menu.SupportedActions);
        Assert.Equal(before, JsonSerializer.Serialize(progress));
    }

    [Fact]
    public void MappedGuestsKeepPresentationNamesAndUseOriginVitals()
    {
        Ff7Progress progress = new() { InitialKernelData = [1], Characters = [new(0, "Cloud", 6, 100, 314, 54, new byte[132]), new(1, "Custom", 7, 120, 400, 30, new byte[132])], Party = [0, 1, 255], Inventory = [], Materia = [] };
        CharacterAppearanceMapping[] mappings =
        [
            new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion),
            new(SessionGame.Ff7, 1, SessionGame.Ff8, 1, Ff7ModelAppearance.GeneralFieldProfileVersion)
        ];
        Ff7CharacterPresentationIdentity identity = new(mappings, new Dictionary<int, string> { [0] = "Leon" });
        MenuData menu = Ff7PlayerMenuProjection.Create(progress, progress.Party, identity, new Dictionary<int, string>(), new Dictionary<int, string>(), "field", TimeSpan.Zero, false,
            value => new(UiImageKind.CharacterPortrait, value.PortraitCharacter), [new(0, "Squall", 13, 790, 1000), new(1, "Zell", 14, 890, 1100)]);

        Assert.Equal(new[] { "Leon", "Custom" }, menu.Characters.Select(character => character.Name));
        Assert.Equal(new int?[] { 13, 14 }, menu.Characters.Select(character => character.Level));
        Assert.Equal(new int?[] { 790, 890 }, menu.Characters.Select(character => character.CurrentHp));
    }

    [Fact]
    public void NativeStatusPageShowsSavedGuestExperienceAndNativeMpOnly()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select installed original FFVIII resources.");
        using GameAssets assets = new(root!);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false) with { Characters = GameplaySaveCharacters.Capture(vitals) };
        NativeCharacterVital[] characters = document.Characters.Records.ToArray();
        characters[0] = characters[0] with { Experience = 123456 };
        document = document with { Characters = document.Characters with { Records = characters } };
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        CombinedSessionSave envelope = new() { ActiveGame = SessionGame.Ff8, Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, MixedCombat = new(0, 0) };
        CrossoverSuspendedGuestState owner = new(envelope);
        CrossoverGuestFieldVitals guests = new(owner, envelope.GetMixedCombatBindings(), () => vitals);
        Ff7Progress progress = new() { InitialKernelData = [1], Characters = [new(0, "Cloud", 6, 100, 314, 54, new byte[132]), new(1, "Barret", 7, 120, 400, 30, new byte[132])], Party = [0, 1, 255], Inventory = [], Materia = [] };
        Ff7CharacterPresentationIdentity identity = new([new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)], new Dictionary<int, string> { [0] = "Leon" });
        MenuData data = Ff7PlayerMenuProjection.Create(progress, progress.Party, identity, new Dictionary<int, string>(), new Dictionary<int, string>(), "field", TimeSpan.Zero, false,
            value => new(UiImageKind.CharacterPortrait, value.PortraitCharacter), guests.ReadAll());
        MenuController menu = new(() => data);
        menu.Register(new() { Id = "main", Title = "Final Fantasy VII", Help = "Select a command.", Entries = _ => [new("status", "Status", "", "ff7-status")] });
        Ff7Scene.RegisterStatusMenu(menu, member => new Ff7CharacterSheet(member, []));
        menu.Open();
        menu.SelectEntry("main", "status");
        menu.Navigate(MenuInput.Confirm);

        Assert.Equal("ff7-status", menu.ScreenId);
        Assert.Equal(123456L, data.Characters[0].Experience);
        Assert.StartsWith("Leon   Lv", menu.Entries[0].Label);
        Assert.Equal("EXP 123456", menu.Entries[0].Help);
        Assert.Equal("MP 30   EXP 120", menu.Entries[1].Help);
        Assert.Equal(0, owner.Revision);
    }

    [Fact]
    public void FlashbackPartyProjectsLogicalNamesAndPortraitsWithPhysicalVitals()
    {
        byte[] young = new byte[132];
        byte[] sephiroth = new byte[132];
        young[32] = 1;
        sephiroth.AsSpan(16, 12).Fill(byte.MaxValue);
        for (int index = 0; index < "Sephiroth".Length; index++)
        {
            sephiroth[16 + index] = (byte)("Sephiroth"[index] - 0x20);
        }
        Ff7Progress progress = new()
        {
            InitialKernelData = [1],
            Characters = [new(0, "Neo", 6, 100, 314, 54, new byte[132]), new(6, "Cait Sith", 8, 120, 400, 30, young), new(7, "Vincent", 50, 900, 3150, 225, sephiroth)],
            Party = [9, 10, 255],
            AvailableCharacters = 1 << 6 | 1 << 7,
            Inventory = [],
            Materia = []
        };
        progress.Validate();
        string before = JsonSerializer.Serialize(progress);
        Ff7CharacterPresentationIdentity identities = new(CharacterMappingAssociations.Assign(CharacterMappingAssociations.Assign([], 0, 0), 6, 4));
        MenuData data = Ff7PlayerMenuProjection.Create(progress, progress.Party, identities, new Dictionary<int, string>(), new Dictionary<int, string>(), "field", TimeSpan.Zero, false,
            identity => new(identity.PortraitGame == SessionGame.Ff7 ? UiImageKind.HostArtwork : UiImageKind.CharacterPortrait, identity.PortraitCharacter), [new(6, "Rinoa", 13, 790, 1000)]);

        Assert.Equal(new[] { "ff7-character/9", "ff7-character/10" }, data.Characters.Select(character => character.Id));
        Assert.Equal(new[] { "Neo", "Sephiroth" }, data.Characters.Select(character => character.Name));
        Assert.Equal(new int?[] { 400, 3150 }, data.Characters.Select(character => character.CurrentHp));
        Assert.Equal(new[] { new UiImageSource(UiImageKind.HostArtwork, 9), new UiImageSource(UiImageKind.HostArtwork, 10) }, data.Characters.Select(character => character.Portrait!.Value));
        Assert.All(data.Characters, character => Assert.True(character.InParty));
        IReadOnlyList<MenuEntry> order = Ff7Scene.ReadNativeOrderEntries(data.Characters, progress, 9);
        Assert.Equal("Neo   Front", order[0].Label);
        Assert.Equal("Sephiroth   Back", order[1].Label);
        Assert.Equal(before, JsonSerializer.Serialize(progress));
    }

    [Fact]
    public void MappedGuestsUseOriginExperienceAndHaveNoFf7MagicPoints()
    {
        byte[] record = new byte[132];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(58), 65);
        Ff7Progress progress = new() { InitialKernelData = [1], Characters = [new(0, "Cloud", 6, 100, 314, 54, record), new(1, "Barret", 7, 120, 400, 30, record)], Party = [0, 1, 255], Inventory = [], Materia = [] };
        Ff7CharacterPresentationIdentity identity = new([new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.GeneralFieldProfileVersion)]);
        Ff7GuestFieldVitalsView guest = new(0, "Squall", 11, 350, 500) { Experience = 3_000_004_000 };
        MenuData Project(Ff7GuestFieldVitalsView vitals) => Ff7PlayerMenuProjection.Create(progress, progress.Party, identity, new Dictionary<int, string>(), new Dictionary<int, string>(), "field", TimeSpan.Zero, false, value => new(value.PortraitGame == SessionGame.Ff8 ? UiImageKind.CharacterPortrait : UiImageKind.HostArtwork, value.PortraitCharacter), [vitals]);

        MenuCharacter[] characters = Project(guest).Characters.ToArray();
        Assert.Equal(3_000_004_000L, characters[0].Experience);
        Assert.Equal(350, characters[0].CurrentHp);
        Assert.Equal(500, characters[0].MaximumHp);
        Assert.Equal(new UiImageSource(UiImageKind.CharacterPortrait, 0), characters[0].Portrait);
        Assert.Null(characters[0].Ff7LimitLevel);
        Assert.Null(characters[0].Ff7LimitGauge);
        Assert.Null(characters[0].Ff7LevelProgress);
        Assert.DoesNotContain("MP", characters[0].Stats.Keys);
        Assert.DoesNotContain("Max MP", characters[0].Stats.Keys);
        Assert.Equal(120L, characters[1].Experience);
        Assert.Equal(30, characters[1].Stats["MP"]);
        Assert.Equal(65, characters[1].Stats["Max MP"]);
        Assert.Null(Project(guest with { Experience = null }).Characters[0].Experience);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic, 960, 720)]
    [InlineData(MenuPresentation.Vector, 1280, 720)]
    public void Ff7MainPartyCardsShowAvailableMagicPointsOnlyOnActiveResidents(MenuPresentation presentation, int width, int height)
    {
        MenuData data = new();
        MenuCharacter resident = new() { Id = "ff7-character/0", Name = "Cloud", InParty = true, CurrentHp = 314, MaximumHp = 318 };
        resident.Stats["MP"] = 54;
        resident.Stats["Max MP"] = 57;
        MenuCharacter guest = new() { Id = "ff7-character/1", Name = "Squall", InParty = true, CurrentHp = 185, MaximumHp = 200 };
        MenuCharacter noKnownMaximum = new() { Id = "ff7-character/2", Name = "Barret", InParty = true, CurrentHp = 342, MaximumHp = 394 };
        noKnownMaximum.Stats["MP"] = 0;
        MenuCharacter reserve = new() { Id = "ff7-character/3", Name = "Aerith", CurrentHp = 242, MaximumHp = 268 };
        reserve.Stats["MP"] = 70;
        data.Characters.AddRange([resident, guest, noKnownMaximum, reserve]);
        MenuController menu = new(() => data) { Presentation = presentation, Ff7Settings = true };
        menu.Open();
        UiView view = menu.BuildView();
        view.Resize(width, height);
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, menu.CreateTheme());

        var readouts = canvas.TextDraws.Where(draw => draw.Text.StartsWith("MP ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[] { "MP 54/57", "MP 0" }, readouts.Select(draw => draw.Text));
        foreach (var readout in readouts)
        {
            Assert.True(readout.Bounds.Width > 0 && readout.Bounds.Height > 0);
        }
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void ActivePartyUsesPhysicalSlotsNativeGrowthAndLiveSeconds(MenuPresentation presentation)
    {
        byte[] record = new byte[132];
        record[14] = 2;
        record[15] = 127;
        record[32] = 1;
        record[33] = 30;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(128), 321);
        Ff7Progress progress = new()
        {
            InitialKernelData = [1],
            Characters = [new(0, "First", 12, 1320, 100, 54, record), new(1, "Second", 10, 1120, 250, 44, new byte[132]), new(2, "Reserve", 1, 0, 50, 0, new byte[132])],
            Party = [0, 255, 1],
            AvailableCharacters = 7,
            Inventory = [],
            Materia = []
        };
        MenuData data = Ff7PlayerMenuProjection.Create(progress, progress.Party, new([]), new Dictionary<int, string>(), new Dictionary<int, string>(), "Station", TimeSpan.FromSeconds(59), true, _ => new(UiImageKind.HostArtwork, 0));
        Assert.Equal(321, data.Characters[0].NextLevelExperience);
        Assert.Equal((byte)30, data.Characters[0].Ff7LevelProgress);
        Assert.Equal((byte)127, data.Characters[0].Ff7LimitGauge);
        Assert.Equal((byte)2, data.Characters[0].Ff7LimitLevel);
        Assert.False(data.Characters[0].Ff7BackRow);
        Assert.True(data.Characters[1].Ff7BackRow);
        MenuController menu = new(() => data) { Presentation = presentation, Ff7Settings = true };
        menu.Open();
        UiView view = menu.BuildView();
        view.Resize(2560, 1080);
        Assert.Equal(UiViewportMode.Fit, view.ViewportMode);
        Assert.Equal(4f / 3, view.DesignWidth / view.DesignHeight);
        UiElement[] elements = Descendants(view.Root).ToArray();
        UiElement first = Assert.Single(elements, item => item.Id == "portrait-ff7-character/0");
        UiElement last = Assert.Single(elements, item => item.Id == "portrait-ff7-character/1");
        Assert.True(last.Bounds.Y > first.Bounds.Bottom + first.Bounds.Height);
        Assert.True(first.Bounds.X > last.Bounds.X);
        Assert.DoesNotContain(elements, item => item.Id is "party-status-1" or "portrait-ff7-character/2");
        Assert.Contains(elements, item => item.Id == "ff7-gauge-limit");
        Assert.Contains(elements.OfType<UiLabel>(), label => label.Text == "00:00:59");
        menu.RefreshCachedPlayTime(TimeSpan.FromSeconds(60));
        Assert.Same(view, menu.BuildView());
        Assert.Contains(elements.OfType<UiLabel>(), label => label.Text == "00:01:00");

        static IEnumerable<UiElement> Descendants(UiElement element)
        {
            yield return element;
            foreach (UiElement child in element.Children.SelectMany(Descendants))
            {
                yield return child;
            }
        }
    }

    [Fact]
    public void Ff7ClassicWindowsRespectSelectedPresetsAndOtherGames()
    {
        UiPreferences preferences = new() { MenuPresentation = MenuPresentation.Classic };
        MenuController menu = new(() => new MenuData()) { Presentation = MenuPresentation.Classic, Ff7Settings = true };
        menu.ConnectPreferences(() => preferences);
        menu.Open();
        Assert.IsType<Ff7WindowTheme>(menu.CreateTheme());
        menu.Open("config");
        Assert.IsType<Ff7WindowTheme>(menu.CreateTheme());
        preferences = preferences with { SelectedAppearancePresetId = "slate-blue" };
        Assert.IsNotType<Ff7WindowTheme>(menu.CreateTheme());
        preferences = preferences with { SelectedAppearancePresetId = UiPreferences.GraphiteId };
        menu.Presentation = MenuPresentation.Vector;
        Assert.IsType<VectorUiTheme>(menu.CreateTheme());
        MenuController other = new(() => new MenuData()) { Presentation = MenuPresentation.Classic };
        other.ConnectPreferences(() => preferences);
        other.Open();
        Assert.IsNotType<Ff7WindowTheme>(other.CreateTheme());
    }

    [Fact]
    public void GuestTutorialExplainsWhySeeDTestsAreUnavailable()
    {
        const string reason = "Return to the FFVIII world to take a SeeD test.";
        MenuData guest = new() { SeeDTestUnavailableReason = reason };
        MenuController menu = new(() => guest);
        menu.Open("tutorial");
        MenuEntry seed = Assert.Single(menu.Entries, entry => entry.Id == "tutorial-seed");
        Assert.False(seed.Enabled);
        Assert.Equal(reason, seed.DisabledReason);
        menu.SelectEntry("tutorial", "tutorial-seed", allowDisabled: true);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("tutorial", menu.ScreenId);
        Assert.Equal(seed.DisabledReason, menu.Message);
        Assert.Contains(menu.Entries, entry => entry.Id == "tutorial-menu" && entry.Enabled);

        MenuController native = new(() => new MenuData());
        native.Open("tutorial");
        Assert.True(Assert.Single(native.Entries, entry => entry.Id == "tutorial-seed").Enabled);
        native.SelectEntry("tutorial", "tutorial-seed");
        native.Navigate(MenuInput.Confirm);
        Assert.Equal("tutorial-seed", native.ScreenId);
    }

    [Fact]
    public void SharedSettingsProjectionReadsCurrentValuesAndBrowsingNeverWrites()
    {
        UiPreferences preferences = new() { FieldMovementSpeedPercent = 170, WorldMovementSpeedPercent = 180, FieldFps = 60, MenuPresentation = MenuPresentation.Vector };
        int writes = 0;
        MenuData data = new();
        MenuController menu = new(() => data, _ => writes++);
        menu.ConnectPreferences(() => preferences, _ => writes++);
        menu.PopulateHostSettingValues(data, ["Field movement speed", "World movement speed", "Field FPS", "UI presentation", "Anti-aliasing"]);
        Assert.Equal("170%", data.Settings["Field movement speed"]);
        Assert.Equal("180%", data.Settings["World movement speed"]);
        Assert.Equal("60", data.Settings["Field FPS"]);
        Assert.Equal("Vector", data.Settings["UI presentation"]);
        Assert.Equal(0, writes);
        Assert.Contains("config:Field movement speed", data.SupportedActions);
    }

    [Fact]
    public void ReserveMembershipAndMaximumHpUseSavedNativeOwners()
    {
        byte[] record = new byte[132];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(56), 432);
        Ff7Progress progress = new() { InitialKernelData = [1], Characters = [new(0, "Cloud", 6, 100, 314, 54, record), new(1, "Barret", 7, 120, 400, 30, record), new(2, "Tifa", 1, 0, 100, 20, record)], Party = [0, 255, 255], Inventory = [], Materia = [], AvailableCharacters = 2 };
        MenuData data = Ff7PlayerMenuProjection.Create(progress, progress.Party, new([]), new Dictionary<int, string>(), new Dictionary<int, string>(), "field", TimeSpan.Zero, false, _ => new(UiImageKind.HostArtwork, 0));
        Assert.Equal(new[] { "Cloud", "Barret" }, data.Characters.Select(character => character.Name));
        Assert.True(data.Characters[0].InParty);
        Assert.False(data.Characters[1].InParty);
        Assert.All(data.Characters, character => Assert.Equal(432, character.MaximumHp));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(56), ushort.MaxValue);
        MenuData uncached = Ff7PlayerMenuProjection.Create(progress, progress.Party, new([]), new Dictionary<int, string>(), new Dictionary<int, string>(), "field", TimeSpan.Zero, false, _ => new(UiImageKind.HostArtwork, 0));
        Assert.All(uncached.Characters, character => Assert.Null(character.MaximumHp));
    }

    [Fact]
    public void SelectedKernelLabelsUseOriginalItemAndEquipmentText()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII kernel menu resources.");
        Ff7KernelTextResources text = Ff7KernelTextResources.Load(Ff7Installation.Discover(root!));
        Assert.Equal("Potion", text.ItemNames[0]);
        Assert.Equal("Restores HP by 100", text.ItemDescriptions[0]);
        Assert.False(string.IsNullOrWhiteSpace(text.ItemNames[128]));
        Assert.False(string.IsNullOrWhiteSpace(text.ItemDescriptions[128]));
    }

    [Fact]
    public void SelectedInstallationSuppliesTheTwoOriginalFlashbackPortraits()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII menu resources.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        Ff7MenuPortrait young = installation.GetMenuPortrait(9);
        Ff7MenuPortrait sephiroth = installation.GetMenuPortrait(10);
        Assert.True(young.Width > 0);
        Assert.True(sephiroth.Width > 0);
        Assert.False(young.Pixels.Span.SequenceEqual(installation.GetMenuPortrait(0).Pixels.Span));
        Assert.False(sephiroth.Pixels.Span.SequenceEqual(installation.GetMenuPortrait(7).Pixels.Span));
    }
}
