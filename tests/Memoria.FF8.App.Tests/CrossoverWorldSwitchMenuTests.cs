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
