using System.Reflection;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverWorldSwitchMenuTests
{
    internal static LaunchOptions InstalledOptions()
    {
        string root = TestResources.ArtifactFile("mods-" + Guid.NewGuid().ToString("N"));
        return new LaunchOptions { IsolatedMods = true, ModsDirectory = root, ModLocations = new(root, [root], root, root) };
    }

    [Theory]
    [InlineData(MenuPresentation.Vector)]
    [InlineData(MenuPresentation.Classic)]
    public void BattleRequestCanBeCancelledAndOpensOnceAfterSettlementInTheSameSession(MenuPresentation presentation)
    {
        MenuController menu = new(() => new(), _ => Assert.Fail("Unexpected gameplay action")) { Presentation = presentation };
        object owner = new();
        int opened = 0;
        bool fighting = true;
        WorldSwitchRequest<object> request = new();
        request.Connect(menu, () => fighting ? owner : null, () => fighting ? "Battle in progress" : null,
            () => opened++, _ => menu.Close(), (_, fallback) => fallback);

        void Choose()
        {
            menu.Open("debug-room", demo: true);
            menu.SelectEntry("debug-room", "world-switch");
            menu.Navigate(MenuInput.Confirm);
        }

        Choose();
        Assert.False(menu.IsOpen);
        Assert.True(request.Pending);
        Assert.False(request.TakeWhenReady(owner, false));
        Choose();
        Assert.False(request.Pending);
        Choose();
        Assert.False(request.TakeWhenReady(new(), true));
        Assert.False(request.Pending);
        Choose();
        Assert.Equal(0, opened);
        fighting = false;
        Assert.True(request.TakeWhenReady(owner, true));
        Assert.False(request.TakeWhenReady(owner, true));
        Choose();
        Assert.Equal(1, opened);
    }

    [Theory]
    [InlineData(MenuPresentation.Vector)]
    [InlineData(MenuPresentation.Classic)]
    public void TitleAndDebugRoomOpenTheSameEditorButOnlyLivePlayNeedsSavePermission(MenuPresentation presentation)
    {
        MenuData data = new();
        data.SupportedActions.UnionWith(["new-game-crossworld", "new-game-start"]);
        int opened = 0;
        bool playing = false;
        MenuController menu = new(() => data, _ => Assert.Fail("Unexpected gameplay action")) { Presentation = presentation };
        menu.ConnectWorldSwitch(() => playing ? null : "No active session", () => opened++);
        menu.Open("new-game-options");
        menu.SelectEntry("new-game-options", "cross-world");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(1, opened);
        Assert.Equal("new-game-options", menu.ScreenId);
        playing = true;
        menu.Open("debug-room", demo: true);
        menu.SelectEntry("debug-room", "world-switch");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal(2, opened);
    }

    [Fact]
    public void RosterPreviewShowsSavedGuestNamesWithoutAssigningThem()
    {
        LaunchOptions options = InstalledOptions();
        Assert.SkipUnless(Directory.Exists(options.GameDirectory) && Directory.Exists(options.Ff9GameDirectory), "Select installed FFVIII and FFIX resources.");
        using GameAssets assets = new(options.GameDirectory);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff9 }, document);
        using GpuTestDevice device = new();
        CombinedSessionSave? accepted = null;
        using CrossWorldMenu menu = new(device.Device, options, source, default, value => accepted = value, () => Assert.Fail("Unexpected cancellation"), starting: true);
        Rectangle bounds = device.Device.Viewport.Bounds;
        menu.Apply(MenuInput.Tab);
        WaitForPreparation(menu, bounds);
        Assert.StartsWith("Semantic · ", menu.Notice);
        menu.Apply(MenuInput.PageDown);
        menu.Apply(MenuInput.Confirm);
        WaitForPreparation(menu, bounds);
        Assert.NotNull(accepted);
        Assert.Empty(accepted.Mappings);
        Assert.Null(accepted.Ff7);
        Assert.Same(source.Ff8Payload, accepted.Ff8Payload);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlySwitchingFromLiveEightRecordsAnEntryIntoSeven(bool starting)
    {
        LaunchOptions options = InstalledOptions();
        Assert.SkipUnless(Directory.Exists(options.GameDirectory) && Directory.Exists(options.Ff7GameDirectory), "Select installed FFVII and FFVIII resources.");
        using GameAssets assets = new(options.GameDirectory);
        CombinedSessionSave source = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff8 }, GameplaySaveSessionLoaderTests.Document(assets, world: false));
        using GpuTestDevice device = new();
        CombinedSessionSave? accepted = null;
        using CrossWorldMenu menu = new(device.Device, options, source, default, value => accepted = value, () => Assert.Fail("Unexpected cancellation"), starting: starting);
        if (starting)
        {
            menu.Apply(MenuInput.Left);
        }
        menu.Apply(MenuInput.PageDown);
        menu.Apply(MenuInput.Confirm);
        WaitForPreparation(menu, device.Device.Viewport.Bounds);
        Assert.NotNull(accepted);
        Assert.Equal(SessionGame.Ff7, accepted.ActiveGame);
        Assert.Equal(!starting, accepted.EnemyIntegration?.EnteredFromFf8 ?? false);
        Assert.Same(source.Ff8Payload, accepted.Ff8Payload);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheEditedGuestWorldSurvivesRosterPreview(bool previewFirst)
    {
        LaunchOptions options = InstalledOptions();
        Assert.SkipUnless(CrossWorldSession.Worlds.All(game => CrossWorldSession.Installed(options, game)), "Select all three installed games.");
        CharacterAppearanceMapping[] roles = CharacterMappingAssociations.Assign([], SessionGame.Ff7, 0, SessionGame.Ff9, 0);
        CombinedSessionSave source = CrossWorldSession.Prepare(new() { ActiveGame = SessionGame.Ff7 }, SessionGame.Ff7, roles, options);
        using CrossoverFf9Guest original = new(options.Ff9GameDirectory, source.Ff9Payload!, options);
        using GpuTestDevice device = new();
        CombinedSessionSave? accepted = null;
        using CrossWorldMenu menu = new(device.Device, options, source, default, value => accepted = value, () => Assert.Fail("Unexpected cancellation"), starting: true);
        Rectangle bounds = device.Device.Viewport.Bounds;

        void PreviewRoster()
        {
            menu.Apply(MenuInput.Tab);
            WaitForPreparation(menu, bounds);
            menu.Apply(MenuInput.Cancel);
        }

        if (previewFirst)
        {
            PreviewRoster();
        }
        menu.Apply(MenuInput.PageDown);
        menu.Apply(MenuInput.Up);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Up);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Cancel);
        menu.Apply(MenuInput.Cancel);
        if (!previewFirst)
        {
            PreviewRoster();
        }
        menu.Apply(MenuInput.PageDown);
        menu.Apply(MenuInput.Confirm);
        WaitForPreparation(menu, bounds);
        Assert.NotNull(accepted);
        using CrossoverFf9Guest edited = new(options.Ff9GameDirectory, accepted.Ff9Payload!, options);
        Assert.NotEqual(original.Member(0).Row, edited.Member(0).Row);
        Assert.Equal(roles, accepted.Mappings);
        Assert.Null(accepted.Ff8Payload);
        Assert.Null(accepted.Ff8PayloadFormat);
    }

    private static void WaitForPreparation(CrossWorldMenu menu, Rectangle bounds)
    {
        Assert.True(SpinWait.SpinUntil(() =>
        {
            menu.Update(default, default, bounds, false);
            return !menu.Busy;
        }, TimeSpan.FromSeconds(30)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreviewingInventoryBeforeFirstVisitDoesNotLinkAnUnusedWorld(bool isolated)
    {
        LaunchOptions options = isolated ? InstalledOptions() : new();
        Assert.SkipUnless(Directory.Exists(options.Ff7GameDirectory) && Directory.Exists(options.Ff9GameDirectory), "Select installed FFVII and FFIX resources.");
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        Rectangle bounds = device.Device.Viewport.Bounds;
        CombinedSessionSave? accepted = null;
        using CrossWorldMenu menu = new(device.Device, options, new() { ActiveGame = SessionGame.Ff9 }, default, value => accepted = value, () => Assert.Fail("Unexpected cancellation"), starting: true);

        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Right);
        menu.Apply(MenuInput.PageDown);
        menu.Apply(MenuInput.Up);
        menu.Apply(MenuInput.Confirm);
        WaitForPreparation(menu, bounds);
        menu.Draw(batch, bounds, "Arial");
        menu.Apply(MenuInput.Confirm);
        menu.Draw(batch, bounds, "Arial");
        menu.Apply(MenuInput.Cancel);
        menu.Apply(MenuInput.Cancel);
        menu.Apply(MenuInput.PageUp);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.PageDown);
        menu.Apply(MenuInput.Confirm);
        WaitForPreparation(menu, bounds);
        Assert.Null(menu.Notice);
        Assert.NotNull(accepted);
        Assert.Empty(accepted.Mappings);
        Assert.Null(accepted.Ff7);
        Assert.True(CrossWorldSession.CanImport(accepted));
    }

    [Fact]
    public void FreshSevenLoadsBothOriginsAndRetainsEightNewGameRules()
    {
        LaunchOptions options = InstalledOptions();
        Assert.SkipUnless(CrossWorldSession.Worlds.All(game => CrossWorldSession.Installed(options, game)), "Select all three installed games.");
        CharacterAppearanceMapping[] roles = CharacterMappingAssociations.Assign([], SessionGame.Ff7, 0, SessionGame.Ff8, 0);
        roles = CharacterMappingAssociations.Assign(roles, SessionGame.Ff7, 1, SessionGame.Ff9, 1);
        GameplayPreferences preferences = new() { SharedMagicStock = true, AtbMode = BattleAtbMode.TurnBased };
        CombinedSessionSave target = CrossWorldSession.Prepare(new() { ActiveGame = SessionGame.Ff8 }, SessionGame.Ff7, roles, options, preferences: preferences);
        Assert.False(target.EnemyIntegration?.EnteredFromFf8 ?? false);
        PreparedCrossover prepared = Program.PrepareCombined(options, target);
        Assert.True(prepared.Ff8.GameplayPreferences.SharedMagicStock);
        Assert.Equal(BattleAtbMode.TurnBased, prepared.Ff8.GameplayPreferences.AtbMode);
        Ff7Installation installation = Ff7Installation.Discover(options.Ff7GameDirectory!);
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using GameResourceHost host = GameResourceHost.OpenForPlayerLoad(options);
        using Ff7Scene scene = new(device.Device, installation, "", new(native.FieldNearPlane, native.FieldFarPlane), null, target, audioEnabled: false, isolatedSettingsDirectory: TestResources.ArtifactDirectory, appearanceOptions: options);
        scene.Ff9GameDirectory = options.Ff9GameDirectory;
        scene.UseSharedOriginGameplayResources(host);
        scene.PrepareMappedAppearance(options.GameDirectory, host);
        scene.ConfigureCharacterIdentity(options.GameDirectory);
        scene.ConfigureSharedDialogueDefaults(batch, options.GameDirectory, TestResources.ArtifactDirectory);
        scene.Continue(target);
        Assert.NotNull(scene.Session);
        scene.Update(new GameTime(), default);
        Assert.Null(scene.Error);
        CombinedSessionSave captured = scene.Capture();
        Assert.Equal(roles, captured.Mappings);
        Assert.Equal(target.Ff9Payload, captured.Ff9Payload);
        Assert.True(CrossoverSaveAdapter.ReadFf8(captured).Progression!.Rules.Preferences.SharedMagicStock);
        CombinedSessionSave? requested = null;
        scene.WorldSwitchRequested += value => requested = value;
        scene.Update(new GameTime(), new KeyboardState(Keys.F2));
        MenuController menu = Assert.IsType<MenuController>(scene.ActiveDebugRoom);
        menu.SelectEntry("debug-room", "world-switch");
        menu.Navigate(MenuInput.Confirm);
        Assert.NotNull(requested);
        Assert.Equal(roles, requested.Mappings);
        Assert.Equal(captured.Ff9Payload, requested.Ff9Payload);
    }

    [Fact]
    public void PortraitPickerSelectsBarretForSteinerAndCancelsWithoutChangingOtherRoles()
    {
        LaunchOptions options = InstalledOptions();
        Assert.SkipUnless(CrossWorldSession.Worlds.All(game => CrossWorldSession.Installed(options, game)), "Select all three installed games.");
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(1280, 720);
        CombinedSessionSave? accepted = null;
        using CrossWorldMenu menu = new(device.Device, options, new() { ActiveGame = SessionGame.Ff9 }, default, value => accepted = value, () => Assert.Fail("Unexpected cancellation"), starting: true);
        for (int i = 0; i < 6; i++)
        {
            menu.Apply(MenuInput.Down);
        }
        menu.Apply(MenuInput.Confirm);
        Assert.True(SpinWait.SpinUntil(() => menu.PortraitsReady, TimeSpan.FromSeconds(30)));
        menu.Apply(MenuInput.PageDown);
        menu.Apply(MenuInput.Right);
        device.Device.SetRenderTarget(target);
        menu.Draw(batch, target.Bounds, "Arial");
        Assert.Null(menu.Notice);
        Assert.True(GpuTestDevice.Read(target).Distinct().Count() > 1000);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Confirm);
        menu.Apply(MenuInput.Left);
        menu.Apply(MenuInput.Cancel);
        menu.Apply(MenuInput.PageDown);
        menu.Apply(MenuInput.Confirm);
        WaitForPreparation(menu, target.Bounds);
        Assert.NotNull(accepted);
        Assert.Equal(new CharacterAppearanceMapping(SessionGame.Ff9, 3, SessionGame.Ff7, 1, CharacterMappingAssociations.GuestProfile), Assert.Single(accepted.Mappings));
    }

    [Fact]
    public void OneEditorAcceptsMixedOriginsAndPreservesThemWhileInspectingAnotherWorld()
    {
        LaunchOptions options = InstalledOptions();
        Assert.SkipUnless(CrossWorldSession.Worlds.All(game => CrossWorldSession.Installed(options, game)), "Select all three installed games.");
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        Rectangle bounds = device.Device.Viewport.Bounds;
        CombinedSessionSave? accepted = null;
        using CrossWorldMenu menu = new(device.Device, options, new() { ActiveGame = SessionGame.Ff9 }, default, value => accepted = value, () => Assert.Fail("Unexpected cancellation"), starting: true);
        menu.Draw(batch, bounds, "Arial");
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Right);
        menu.Apply(MenuInput.Down);
        menu.Apply(MenuInput.Left);
        menu.Apply(MenuInput.PageDown);
        menu.Apply(MenuInput.Confirm);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            menu.Update(default, default, bounds, false);
            return accepted != null;
        }, TimeSpan.FromSeconds(30)));
        Assert.NotNull(accepted);
        Assert.Equal(SessionGame.Ff9, accepted.ActiveGame);
        Assert.Equal(0, Assert.Single(accepted.MappingsFor(SessionGame.Ff9, SessionGame.Ff7)).StoryCharacter);
        Assert.Equal(1, Assert.Single(accepted.MappingsFor(SessionGame.Ff9, SessionGame.Ff8)).StoryCharacter);

        bool cancelled = false;
        using CrossWorldMenu switching = new(device.Device, options, accepted, default, _ => Assert.Fail("Unconfirmed switch"), () => cancelled = true);
        switching.Apply(MenuInput.Tab);
        switching.Draw(batch, bounds, "Arial");
        switching.Apply(MenuInput.Cancel);
        Assert.False(cancelled);
        switching.Apply(MenuInput.Cancel);
        Assert.True(cancelled);
        Assert.Equal(2, accepted.Mappings.Length);
    }

    [Fact]
    public void MissingFf8RejectsAMixedSlotAndAllowsLoadingANormalSlotFromTheSameMenu()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_GRAPHICS_HOST_TEST") == "1", "Select the installed-game graphics host diagnostic.");
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root), "Select an installed FFVII game.");
        string path = TestResources.FixturePath("App.Tests.CrossoverWorldSwitchMenuTests.SavePoint");
        CombinedSessionSave source = Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(path));
        CombinedSessionSave standalone = new() { ActiveGame = SessionGame.Ff7, Ff7 = source.Ff7 };
        using GameAssets assets = new(TestResources.GameDirectory);
        CombinedSessionSave mixed = CrossoverSaveAdapter.WithFf8(standalone, GameplaySaveSessionLoaderTests.Document(assets, world: false));
        string directory = TestResources.ArtifactFile(Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        LaunchOptions options = new() { GameDirectory = string.Empty, Ff7GameDirectory = ff7Root, SettingsDirectory = directory, ControlDirectory = directory, ControlExclusive = true, MuteAudio = true, Width = 640, Height = 480, ResolutionSpecified = true, SavePath = Path.Combine(directory, "unused.ffsave"), CrossoverStatePath = path };
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
        using Ff7Game host = new(installation, "", options.SavePath, new(native.FieldNearPlane, native.FieldFarPlane), null, options, standalone);
        host.RunOneFrame();
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        T Field<T>(string name) => Assert.IsType<T>(typeof(Ff7Game).GetField(name, members)!.GetValue(host));
        PlayerSaveStore store = Field<PlayerSaveStore>("playerSaves");
        PlayerSaveMenu menu = Field<PlayerSaveMenu>("saveMenu");
        Ff7Scene scene = Field<Ff7Scene>("scene");
        Ff7Session original = Assert.IsType<Ff7Session>(scene.Session);
        store.SaveFf7(1, mixed);
        store.SaveFf7(2, standalone);
        Action<InputFrame> input = typeof(Ff7Game).GetMethod("HandlePlayerSaveInput", members)!.CreateDelegate<Action<InputFrame>>(host);
        input(default(InputFrame) with { LoadMenu = true });
        menu.SelectSlot(1);
        input(new InputFrame(0, 0, true, false, false, false));
        Assert.True(menu.IsOpen);
        Assert.Contains("Final Fantasy VIII", menu.Message);
        Assert.Contains("restart", menu.Message);
        Assert.DoesNotContain("--game-dir", menu.Message);
        Assert.Same(original, scene.Session);
        Assert.Null(scene.Error);
        menu.SelectSlot(2);
        input(new InputFrame(0, 0, true, false, false, false));
        Assert.False(menu.IsOpen);
        Assert.NotSame(original, scene.Session);
        Assert.Equal(original.Field.Name, scene.Session?.Field.Name);
        Assert.Null(scene.Error);
    }

    [Fact]
    public void MissingFf8KeepsTheFf7MenuAndSessionOpenAtTheSavePoint()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root), "Select an installed FFVII game.");
        string path = TestResources.FixturePath("App.Tests.CrossoverWorldSwitchMenuTests.SavePoint");
        CombinedSessionSave source = Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(path));
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(native.FieldNearPlane, native.FieldFarPlane), null, audioEnabled: false, isolatedSettingsDirectory: TestResources.ArtifactDirectory);
        scene.ConfigureSharedDialogueDefaults(batch, "", TestResources.ArtifactDirectory);
        scene.ConfigureCharacterIdentity(null);
        scene.Continue(new CombinedSessionSave { ActiveGame = SessionGame.Ff7, Ff7 = source.Ff7 });
        Ff7Session session = Assert.IsType<Ff7Session>(scene.Session);
        scene.CheckWorldSwitchInstallation = () => GameInstallationCheck.RequireFf8(new LaunchOptions { GameDirectory = "" }, "Switching worlds requires Final Fantasy VIII.");
        scene.WorldSwitchRequested += _ => Assert.Fail("The association editor must stay closed.");
        scene.Update(new GameTime(), default);
        scene.Update(new GameTime(), new KeyboardState(Keys.V));
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        menu.SelectEntry("main", "world");
        menu.Navigate(MenuInput.Confirm);
        Assert.Same(menu, scene.ActivePlayerMenu);
        Assert.Contains("Final Fantasy VIII", menu.Message);
        Assert.Same(session, scene.Session);
        Assert.Null(scene.Error);
        Assert.True(scene.CanSave);
        menu.SelectEntry("main", "status");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("ff7-status", menu.ScreenId);
    }

    [Fact]
    public void Ff7ReturnStillRequiresNativeSavePermission()
    {
        CombinedSessionSave outgoing = new() { ActiveGame = SessionGame.Ff7, Ff7 = CrossoverSaveAdapterTests.Ff7Fixture() };

        Assert.Throws<InvalidOperationException>(() => CrossoverSaveAdapter.PrepareFf8WorldSwitch(outgoing, canSave: false));
        Assert.Same(outgoing, CrossoverSaveAdapter.PrepareFf8WorldSwitch(outgoing, canSave: true));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Ff7SavePointOpensWorldSwitchWithNoExistingAssociations(bool hasSuspendedFf8, bool chooseAssociation)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7Root), "Select an installed FFVII game.");
        string ff8Root = TestResources.GameDirectory;
        string path = TestResources.FixturePath("App.Tests.CrossoverWorldSwitchMenuTests.SavePoint");
        CombinedSessionSave source = Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(path));
        CombinedSessionSave outgoing = new() { ActiveGame = SessionGame.Ff7, Ff7 = source.Ff7 };
        if (hasSuspendedFf8)
        {
            using GameAssets assets = new(ff8Root);
            outgoing = CrossoverSaveAdapter.WithFf8(outgoing, GameplaySaveSessionLoaderTests.Document(assets, world: false));
        }

        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(native.FieldNearPlane, native.FieldFarPlane), null, audioEnabled: false, isolatedSettingsDirectory: TestResources.ArtifactDirectory);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root, TestResources.ArtifactDirectory);
        scene.Continue(outgoing);
        Assert.True(scene.CanSave);
        CombinedSessionSave? requested = null;
        scene.WorldSwitchRequested += saved => requested = saved;

        scene.Update(new GameTime(), default);
        scene.Update(new GameTime(), new KeyboardState(Keys.V));
        MenuController menu = Assert.IsType<MenuController>(scene.ActivePlayerMenu);
        Assert.True(Assert.Single(menu.Entries, entry => entry.Id == "world").Enabled);
        menu.SelectEntry("main", "world");
        menu.Navigate(MenuInput.Confirm);

        CombinedSessionSave captured = Assert.IsType<CombinedSessionSave>(requested);
        Assert.Empty(captured.Mappings);
        Assert.Null(scene.ActivePlayerMenu);
        using CrossoverMappingMenu associations = scene.CreateMappingMenu(ff8Root, default, default);
        CharacterAppearanceMapping[]? confirmed = null;
        associations.Confirmed += mappings => confirmed = mappings;
        if (chooseAssociation)
        {
            associations.Apply(MenuInput.Confirm);
            associations.Apply(MenuInput.Confirm);
        }
        for (int row = 0; row < 3; row++)
        {
            associations.Apply(MenuInput.Down);
        }
        associations.Apply(MenuInput.Confirm);

        CharacterAppearanceMapping[] mappings = Assert.IsType<CharacterAppearanceMapping[]>(confirmed);
        Assert.Equal(chooseAssociation ? 1 : 0, mappings.Length);
        CombinedSessionSave destination = CrossoverSaveAdapter.PrepareFf8WorldSwitch(CrossoverSaveAdapter.WithMappings(captured, mappings), scene.CanSave);
        PreparedCrossover prepared = Program.PrepareCombined(new() { GameDirectory = ff8Root, Ff7GameDirectory = ff7Root }, destination, openFf8Title: !hasSuspendedFf8);
        Assert.Equal(SessionGame.Ff8, prepared.Envelope.ActiveGame);
        Assert.Same(captured.Ff7, prepared.Envelope.Ff7);
        Assert.Equal(mappings, prepared.Envelope.Mappings);
        if (hasSuspendedFf8)
        {
            Assert.Equal(outgoing.Ff8Payload, prepared.Envelope.Ff8Payload);
            Assert.Equal(SceneKind.Field, prepared.Ff8.Scene);
        }
        else
        {
            Assert.Null(prepared.Envelope.Ff8Payload);
            Assert.Equal(SceneKind.Title, prepared.Ff8.Scene);
        }
    }

    [Theory]
    [InlineData(MenuPresentation.Vector, false)]
    [InlineData(MenuPresentation.Vector, true)]
    [InlineData(MenuPresentation.Classic, false)]
    [InlineData(MenuPresentation.Classic, true)]
    public void DisabledWorldSwitchShowsTheInstallationIssueInTheRightPanel(MenuPresentation presentation, bool missingDirectory)
    {
        string? directory = missingDirectory ? Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")) : null;
        string issue = Assert.IsType<string>(RecreateGame.GetFf7InstallationIssue(directory));
        Assert.StartsWith(missingDirectory ? "The selected FF7 resource root does not exist." : "No FINAL FANTASY VII folder was selected.", issue);
        Assert.Contains("launcher's FINAL FANTASY VII tab", issue);

        bool opened = false;
        MenuController menu = new() { Presentation = presentation };
        menu.ConnectWorldSwitch(() => issue, () => opened = true);
        menu.Open("debug-room", demo: true);
        Assert.Equal("world-switch", menu.Entries[0].Id);
        Assert.Equal("quit", menu.Entries[^1].Id);
        menu.SelectEntry("debug-room", "world-switch", allowDisabled: true);
        Assert.False(menu.SelectedEntry!.Enabled);
        UiLabel explanation = Assert.Single(Descendants(menu.BuildView().Root).OfType<UiLabel>(), label => label.Id == "world-switch-explanation");
        Assert.Equal(issue, explanation.Text);
        Assert.Equal(UiTextFlow.Wrap, explanation.TextFlow);
        menu.Navigate(MenuInput.Confirm);
        Assert.False(opened);
        menu.Navigate(MenuInput.Down);
        Assert.DoesNotContain(Descendants(menu.BuildView().Root), element => element.Id == "world-switch-explanation");
    }

    private static IEnumerable<UiElement> Descendants(UiElement root)
    {
        yield return root;
        foreach (UiElement child in root.Children)
        {
            foreach (UiElement element in Descendants(child))
            {
                yield return element;
            }
        }
    }
}
