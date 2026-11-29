using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class GuardianForceTransferMenuTests
{
    private const string Guardian = "gf-portrait-gf-2";

    [Fact]
    public void AssignedGuardiansShowTheirOwnerAndRemainSelectable()
    {
        MenuData data = Data();
        data.Characters[0].GuardianForceIds.Add("gf-0");
        data.GuardianForces.Add(new MenuGuardianForce { Id = "gf-0", Name = "Quezacotl", NativeId = 0, Owner = new("character-4", 4, "Quistis") });
        data.GuardianForces.Add(new MenuGuardianForce { Id = "gf-1", Name = "Shiva", NativeId = 1 });
        MenuController menus = new(() => data);
        menus.Open("junction-gf");
        foreach (MenuGuardianForce force in data.GuardianForces)
        {
            string id = "gf-portrait-" + force.Id;
            menus.SelectEntry("junction-dashboard", id);
            UiButton button = Assert.IsType<UiButton>(menus.BuildView().FocusedElement);
            Assert.Equal(id, button.Id);
            Assert.True(button.Enabled);
            UiImage owner = Assert.Single(Descendants(button).OfType<UiImage>(), image => image.Id == "gf-owner-" + force.Id);
            Assert.Equal(force.Owner is { NativeId: int ownerId } ? new UiImageSource(UiImageKind.CharacterPortrait, ownerId) : (UiImageSource?)null, owner.Source);
            Assert.Equal(force.Owner is not null, owner.Visible);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TransferringRequiresExplicitYesAndRetainsBothIdentities(bool confirm)
    {
        using TransferFixture fixture = new(owner: 0);
        MenuController menus = fixture.Menus;
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("junction-dashboard", menus.ScreenId);
        UiView view = menus.BuildView();
        Assert.Equal("junction-transfer-no", view.FocusedElement?.Id);
        Assert.Equal(new UiImageSource(UiImageKind.CharacterPortrait, 0), FindImage(view, "junction-transfer-donor").Source);
        Assert.Equal(new UiImageSource(UiImageKind.CharacterPortrait, 4), FindImage(view, "junction-transfer-recipient").Source);
        Assert.Equal(new UiImageSource(UiImageKind.GuardianForcePortrait, 2), FindImage(view, "junction-transfer-guardian").Source);
        Assert.Empty(fixture.Actions);
        menus.Navigate(MenuInput.PageRight);
        Assert.Equal("character-4", menus.Character?.Id);
        if (confirm)
        {
            menus.SelectEntry("junction-dashboard", "junction-transfer-yes");
        }
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(Guardian, menus.BuildView().FocusedElement?.Id);
        if (confirm)
        {
            MenuAction action = Assert.Single(fixture.Actions);
            Assert.Equal("junction-edit", action.Kind);
            NativeJunctionEditPlan plan = JsonSerializer.Deserialize<NativeJunctionEditPlan>(action.Value)!;
            Assert.Equal(new[] { 0, 4 }, plan.Rows.Select(row => row.Record).Order());
            Assert.DoesNotContain(2, fixture.Vitals.Records[0].Junction.GuardianForceAssignments);
            Assert.Contains(2, fixture.Vitals.Records[4].Junction.GuardianForceAssignments);
        }
        else
        {
            Assert.Empty(fixture.Actions);
            Assert.Contains(2, fixture.Vitals.Records[0].Junction.GuardianForceAssignments);
            Assert.DoesNotContain(2, fixture.Vitals.Records[4].Junction.GuardianForceAssignments);
        }
    }

    [Fact]
    public void CancelAndChangedOwnershipNeverDispatchTransfer()
    {
        using TransferFixture fixture = new(owner: 0);
        MenuController menus = fixture.Menus;
        menus.Navigate(MenuInput.Confirm);
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal(Guardian, menus.BuildView().FocusedElement?.Id);
        Assert.Empty(fixture.Actions);
        menus.Navigate(MenuInput.Confirm);
        menus.SelectEntry("junction-dashboard", "junction-transfer-yes");
        fixture.Vitals = fixture.Vitals.ToggleGuardianForceJunction(0, 2);
        menus.InvalidateLiveData();
        menus.Navigate(MenuInput.Confirm);
        Assert.Empty(fixture.Actions);
        Assert.Equal(Guardian, menus.BuildView().FocusedElement?.Id);
        Assert.DoesNotContain(Descendants(menus.BuildView().Root), element => element.Id == "junction-transfer-modal");
        Assert.Contains("source changed", menus.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OwnAndFreeGuardiansKeepImmediateToggle(bool owned)
    {
        using TransferFixture fixture = new(owner: owned ? 4 : null);
        MenuController menus = fixture.Menus;
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(Guardian, menus.BuildView().FocusedElement?.Id);
        Assert.Equal("junction-edit", Assert.Single(fixture.Actions).Kind);
        Assert.Equal(!owned, fixture.Vitals.Records[4].Junction.GuardianForceAssignments.Contains(2));
    }

    [Theory]
    [InlineData(100, 24)]
    [InlineData(150, 48)]
    public void LearningHasItsOwnVisibleRowAtEveryScale(int scale, int fontSize)
    {
        MenuData data = Data();
        MenuController menus = new(() => data);
        menus.ConnectPreferences(() => new UiPreferences { UiFontSize = fontSize, TextScale = scale }, _ => { });
        menus.Open("gf-learn");
        UiElement[] elements = Descendants(menus.BuildView().Root).ToArray();
        UiLabel caption = Assert.Single(elements.OfType<UiLabel>(), label => label.Text == "Learning");
        UiLabel learning = Assert.Single(elements.OfType<UiLabel>(), label => label.Text == "SumMag+10%");
        UiElement detail = Assert.Single(elements, element => element.Children.Contains(learning));
        Assert.Equal(UiTextFlow.SingleLine, learning.TextFlow);
        Assert.True(learning.Bounds.Height > 0);
        Assert.True(learning.Bounds.Y >= caption.Bounds.Bottom);
        Assert.True(learning.Bounds.Bottom <= detail.Bounds.Bottom);
    }

    private static MenuData Data()
    {
        MenuData data = new();
        data.Characters.Add(new MenuCharacter { Id = "character-4", NativeId = 4, Name = "Quistis", InParty = true });
        MenuCharacter owner = new() { Id = "character-0", NativeId = 0, Name = "Squall", InParty = true };
        owner.GuardianForceIds.Add("gf-2");
        data.Characters.Add(owner);
        data.GuardianForces.Add(new MenuGuardianForce { Id = "gf-2", NativeId = 2, Name = "Ifrit", Learning = "SumMag+10%", Level = 1, CurrentHp = 305, MaximumHp = 305, Owner = new(owner.Id, owner.NativeId, owner.Name) });
        return data;
    }

    private static UiImage FindImage(UiView view, string id) => Assert.Single(Descendants(view.Root).OfType<UiImage>(), image => image.Id == id);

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

    private sealed class TransferFixture : IDisposable
    {
        private readonly GameAssets assets;

        public TransferFixture(int? owner)
        {
            assets = new GameAssets(TestResources.GameDirectory);
            LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
            Vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(2);
            if (owner is int row)
            {
                Vitals = Vitals.ToggleGuardianForceJunction(row, 2);
            }
            HashSet<int> visibleRows = [0, 4];
            Menus = new MenuController(() => LiveMenuData.Build(new GameState { Scene = SceneKind.Field, CharacterVitals = Vitals }, catalog: catalog, visibleCharacterRows: visibleRows), action =>
            {
                Vitals = NativeJunctionMenuInput.Apply(Vitals, NativeJunctionMenuProjection.PlayerAction(action));
                Actions.Add(action);
            });
            Menus.Open("junction-gf");
            Menus.Execute(new MenuAction("select-character", "character-4"));
            Menus.SelectEntry("junction-dashboard", Guardian);
        }

        public MenuController Menus { get; }
        public NativeCharacterVitals Vitals { get; set; }
        public List<MenuAction> Actions { get; } = [];

        public void Dispose()
        {
            assets.Dispose();
        }
    }
}
