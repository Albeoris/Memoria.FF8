using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class FieldSpringImportSelectionTests
{
    private const string Geometry = "object:field/sample/0";

    [Fact]
    public void TogglingTheGeometryClearsItsDependentSpringsAndLeavesIndependentSpringsSelected()
    {
        ModelBrowserController browser = CreateBrowser(reviewRestRotation: false);
        Assert.True(browser.SelectedAssets.SetEquals([Geometry, "left", "right", "independent"]));
        browser.ToggleAsset(Geometry);
        Assert.Equal("independent", Assert.Single(browser.SelectedAssets));
        browser.ToggleAsset("right");
        Assert.True(browser.SelectedAssets.SetEquals([Geometry, "right", "independent"]));
        browser.ToggleAsset("right");
        Assert.True(browser.SelectedAssets.SetEquals([Geometry, "independent"]));
    }

    [Fact]
    public void ReviewedRestGeometryRequiresItsOwnExplicitSelectionBeforeSpringsCanBeSelected()
    {
        ModelBrowserController browser = CreateBrowser(reviewRestRotation: true);
        Assert.Equal("independent", Assert.Single(browser.SelectedAssets));
        browser.ToggleAsset("left");
        Assert.Equal("independent", Assert.Single(browser.SelectedAssets));
        browser.SelectAssets(visibleOnly: false);
        Assert.Equal("independent", Assert.Single(browser.SelectedAssets));
        browser.ToggleGroup("Geometry");
        browser.ToggleGroup("Dependent springs");
        Assert.Equal("independent", Assert.Single(browser.SelectedAssets));
        browser.ToggleAsset(Geometry);
        browser.ToggleGroup("Dependent springs");
        Assert.True(browser.SelectedAssets.SetEquals([Geometry, "left", "right", "independent"]));
        browser.ToggleAsset(Geometry);
        Assert.Equal("independent", Assert.Single(browser.SelectedAssets));
    }

    private static ModelBrowserController CreateBrowser(bool reviewRestRotation)
    {
        ModelBrowserController browser = new([], () => { }, (_, _) => { }, (_, _) => { });
        browser.AddAsset(new(Geometry, "Clothing", "Geometry", false) { RequiresExplicitSelection = reviewRestRotation });
        foreach (string side in new[] { "left", "right" })
        {
            browser.AddAsset(new(side, side, "Dependent springs", false, DefaultSelected: browser.SelectedAssets.Contains(Geometry)) { IsSpring = true, RequiredGeometry = Geometry });
        }
        browser.AddAsset(new("independent", "Native chain", "Spring Bones", false) { IsSpring = true });
        browser.OpenAssetPanel(importing: true);
        return browser;
    }
}
