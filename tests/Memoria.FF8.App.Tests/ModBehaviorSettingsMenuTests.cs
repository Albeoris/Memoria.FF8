using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class ModBehaviorSettingsMenuTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ff8-mod-settings-menu-" + Guid.NewGuid().ToString("N"));
    private const string PackageId = "Memoria/balance";
    private const string VitalityId = "mod-setting-status/balance/Vit0/Vitality";
    private const string SpiritId = "mod-setting-status/balance/Vit0/Spirit";
    private const string SpiritDescriptionId = "mod-setting-description-status/balance/Vit0/Spirit";
    private string SettingsPath => Path.Combine(root, "Mods", "Memoria", "memoria-settings.json");

    [Fact]
    public void KeyboardChangesApplyImmediatelyAndSurviveGoingBack()
    {
        using ModRuntime runtime = Runtime();
        MenuController menu = Menu(runtime);
        menu.Execute(new("mod-settings-open", PackageId));
        Assert.Equal("Mods · Balance · Settings", menu.CurrentScreen.Title);
        UiNumericSlider slider = Assert.IsType<UiNumericSlider>(Element(menu, VitalityId));
        Assert.Equal(0, slider.Min);
        Assert.Equal(100, slider.Max);
        Assert.Equal(1, slider.Step);
        Assert.Equal("0'%'", slider.ValueFormat);
        Assert.Equal("Vitality reduction", slider.Text);
        UiNumericSlider spirit = Assert.IsType<UiNumericSlider>(Element(menu, SpiritId));
        Assert.Equal("Spirit", spirit.Text);
        Assert.Equal(25, spirit.Value);
        Assert.Equal(1, spirit.Step);
        Assert.Equal(10, spirit.Min);
        Assert.Equal(90, spirit.Max);
        UiLabel description = Assert.IsType<UiLabel>(Element(menu, SpiritDescriptionId));
        Assert.Equal("Reduces magical defense while the status is active.", description.Text);
        Assert.True(description.Muted);
        menu.NavigateHorizontal(1, 1, 1, TimeSpan.Zero);
        Assert.Equal(51, Assert.IsType<UiNumericSlider>(Element(menu, VitalityId)).Value);
        Assert.Equal(51, runtime.ReadBehaviorSettings(PackageId)[0].Value);
        menu.NavigateHorizontal(0, 0, 1, TimeSpan.FromMilliseconds(499));
        Assert.Equal(51, runtime.ReadBehaviorSettings(PackageId)[0].Value);
        menu.NavigateHorizontal(0, 0, 1, TimeSpan.FromMilliseconds(500));
        Assert.Equal(52, runtime.ReadBehaviorSettings(PackageId)[0].Value);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Right);
        Assert.Equal(26, Assert.IsType<UiNumericSlider>(Element(menu, SpiritId)).Value);
        Assert.Equal(26, runtime.ReadBehaviorSettings(PackageId)[1].Value);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("mods", menu.ScreenId);
        menu.Execute(new("mod-settings-open", PackageId));
        Assert.Equal(26, Assert.IsType<UiNumericSlider>(Element(menu, SpiritId)).Value);
        Assert.Equal(52, Assert.IsType<UiNumericSlider>(Element(menu, VitalityId)).Value);
        Assert.True(runtime.IsReloadPending);
    }

    [Fact]
    public void PointerChangesPersistAndNavigationStaysOnSettings()
    {
        using ModRuntime runtime = Runtime();
        MenuController menu = Menu(runtime);
        menu.Execute(new("mod-settings-open", PackageId));
        UiView view = menu.BuildView();
        view.Resize(1280, 720);
        UiNumericSlider slider = Assert.IsType<UiNumericSlider>(Assert.Single(Descendants(view.Root), element => element.Id == VitalityId));
        float trackX = slider.ValueBounds.X + 2;
        float trackY = slider.ValueBounds.Y + slider.ValueBounds.Height / 2;
        Assert.Same(slider, view.Root.HitTest(trackX, trackY));
        view.Pointer(trackX, trackY, pressed: true);
        view.Pointer(trackX, trackY, pressed: false);
        int value = (int)Assert.IsType<UiNumericSlider>(Element(menu, VitalityId)).Value;
        Assert.NotEqual(50, value);
        Assert.Equal(value, runtime.ReadBehaviorSettings(PackageId)[0].Value);
        menu.Navigate(MenuInput.Down);
        Assert.Equal(SpiritId, menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Right);
        Assert.Equal(26, Assert.IsType<UiNumericSlider>(Element(menu, SpiritId)).Value);
        menu.Navigate(MenuInput.Down);
        Assert.Equal(SpiritId, menu.SelectedEntry?.Id);
        Assert.Equal("mod-settings", menu.ScreenId);
        Assert.DoesNotContain(Descendants(menu.BuildView().Root), element => element.Id is "save" or "cancel");
        Assert.Equal(26, runtime.ReadBehaviorSettings(PackageId)[1].Value);
        Assert.True(runtime.IsReloadPending);
        Assert.True(File.Exists(SettingsPath));
        using ModRuntime reopened = new(root, watch: false, debounce: TimeSpan.Zero);
        Assert.True(reopened.PreparePending(force: true));
        Assert.True(reopened.CommitPending());
        Assert.Equal(new[] { value, 26 }, reopened.ReadBehaviorSettings(PackageId).Select(setting => setting.Value));
    }

    [Fact]
    public void FailedChangeKeepsSavedValueAndShowsErrorUntilRetrySucceeds()
    {
        using ModRuntime runtime = Runtime();
        MenuController menu = Menu(runtime);
        menu.Execute(new("mod-settings-open", PackageId));
        string config = SettingsPath;
        Directory.CreateDirectory(config);
        menu.Navigate(MenuInput.Right);
        Assert.Equal("mod-settings", menu.ScreenId);
        Assert.NotEmpty(menu.Message);
        Assert.Equal(50, Assert.IsType<UiNumericSlider>(Element(menu, VitalityId)).Value);
        Assert.False(runtime.IsReloadPending);
        Directory.Delete(config);
        menu.Navigate(MenuInput.Right);
        Assert.Empty(menu.Message);
        Assert.Equal(51, runtime.ReadBehaviorSettings(PackageId)[0].Value);
    }

    [Fact]
    public void LockedOptionsExplainHardcoreAndRejectPointerAndKeyboardWrites()
    {
        using ModRuntime runtime = Runtime();
        LockedMods service = new(runtime);
        MenuController menu = Menu(service);
        menu.Execute(new("mod-settings-open", PackageId));
        foreach (string id in new[] { VitalityId, SpiritId })
        {
            UiNumericSlider slider = Assert.IsType<UiNumericSlider>(Element(menu, id));
            Assert.False(slider.Enabled);
            Assert.True(slider.ReadOnly);
            float before = slider.Value;
            slider.Pointer(slider.Bounds.X + slider.Bounds.Width * 0.72f, slider.Bounds.Y + slider.Bounds.Height / 2);
            slider.Key(UiKey.Right);
            Assert.Equal(before, slider.Value);
        }
        Assert.Equal(LockedMods.Reason, Assert.IsType<UiLabel>(Element(menu, "mod-settings-help")).Text);
        menu.Navigate(MenuInput.Right);
        Assert.Equal(0, service.Writes);
        Assert.False(runtime.IsReloadPending);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("mods", menu.ScreenId);
    }

    [Fact]
    public void StatusSettingsExpansionFollowsToggleAndPreservesAppliedValue()
    {
        WriteBundled("Meltdown/mod.ini", "enabled=0");
        WriteStatusMod("Meltdown", "memoria-meltdown");
        using ModRuntime runtime = new(root, watch: false, debounce: TimeSpan.Zero);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        MenuController menu = Menu(runtime, ModRuntime.MemoriaPackageId);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("mod-settings", menu.BuildView().FocusedElement?.Id);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Down);
        string toggleId = Assert.Single(menu.Entries, entry => entry.Label == "Meltdown").Id;
        Assert.Equal(toggleId, menu.SelectedEntry?.Id);
        Assert.False(Assert.IsType<UiToggleSettingRow>(Element(menu, toggleId)).Value);
        Assert.DoesNotContain(menu.Entries, entry => entry.Label == "Vitality reduction");

        menu.Navigate(MenuInput.Right);
        Assert.False(Assert.IsType<UiToggleSettingRow>(Element(menu, toggleId)).Value);
        Assert.Equal(toggleId, menu.SelectedEntry?.Id);
        Assert.Contains(menu.Entries, entry => entry.Label == "Spirit");
        menu.Navigate(MenuInput.Left);
        Assert.DoesNotContain(menu.Entries, entry => entry.Label == "Spirit");

        menu.Navigate(MenuInput.Confirm);
        UiToggleSettingRow toggle = Assert.IsType<UiToggleSettingRow>(Element(menu, toggleId));
        Assert.True(toggle.Value);
        string vitalityId = Assert.Single(menu.Entries, entry => entry.Label == "Vitality reduction").Id;
        UiNumericSlider vitality = Assert.IsType<UiNumericSlider>(Element(menu, vitalityId));
        Assert.True(vitality.Bounds.X > toggle.Bounds.X);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Up);
        menu.Navigate(MenuInput.Left);
        Assert.True(Assert.IsType<UiToggleSettingRow>(Element(menu, toggleId)).Value);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == vitalityId);
        menu.Navigate(MenuInput.Right);
        Assert.Equal(51, Assert.IsType<UiNumericSlider>(Element(menu, vitalityId)).Value);

        UiView view = menu.BuildView();
        view.Resize(1280, 768);
        toggle = Assert.IsType<UiToggleSettingRow>(view.FocusedElement);
        view.Pointer(toggle.Bounds.X + 10, toggle.Bounds.Y + 10, pressed: true);
        Assert.False(Assert.IsType<UiToggleSettingRow>(Element(menu, toggleId)).Value);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == vitalityId);
        menu.Navigate(MenuInput.Confirm);
        Assert.True(Assert.IsType<UiToggleSettingRow>(Element(menu, toggleId)).Value);
        Assert.Equal(51, Assert.IsType<UiNumericSlider>(Element(menu, vitalityId)).Value);
        menu.Navigate(MenuInput.Left);
        Assert.Equal(1, Assert.Single(runtime.ReadBehaviorSettings(ModRuntime.MemoriaPackageId), setting => setting.Parameter == "memoria-meltdown").Value);
        Assert.Equal(51, Assert.Single(runtime.ReadBehaviorSettings(ModRuntime.MemoriaPackageId), setting => setting.Parameter == "memoria-meltdown/Vit0/Vitality").Value);
    }

    [Fact]
    public void MemoriaCategoriesCollapseAndScrollWhileUnlockedChangesApply()
    {
        WriteStatusMod("Meltdown", "memoria-meltdown");
        WriteBundled("Girl Next Door/mod.ini", "enabled=0");
        foreach (string component in new[] { "Depixelation", "Reorientation", "EdeaMirrors", "Extended FFVIII Roster", "Level-Based Stat Bonuses", "Girl Next Door", "FF7EnemyIntegration" })
        {
            WriteBundled(component + "/README.md", component);
        }
        using ModRuntime runtime = new(root, watch: false, debounce: TimeSpan.Zero);
        runtime.SetHardcoreMode(true);
        runtime.SetFf7BridgeEnemyIntegration(true);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        MenuController menu = Menu(runtime, ModRuntime.MemoriaPackageId);
        Assert.True(Element(menu, "mod-settings").Visible);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("mod-settings", menu.ScreenId);
        Assert.Equal(new[] { "Field", "Battle", "Party", "Items", "FFVII" }, menu.Entries.Where(entry => entry.Action?.Kind == "mod-settings-category").Select(entry => entry.Label));

        menu.SelectEntry("mod-settings", "mod-settings-category-Battle");
        menu.Navigate(MenuInput.Right);
        string meltdownId = Assert.Single(menu.Entries, entry => entry.Label == "Meltdown").Id;
        menu.SelectEntry("mod-settings", meltdownId, allowDisabled: true);
        string lockedSliderId = Assert.Single(menu.Entries, entry => entry.Label == "Vitality reduction").Id;
        Assert.True(Assert.IsType<UiToggleSettingRow>(Element(menu, meltdownId)).Value);
        menu.Navigate(MenuInput.Left);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == lockedSliderId);
        menu.Navigate(MenuInput.Right);
        string spiritSliderId = Assert.Single(menu.Entries, entry => entry.Label == "Spirit").Id;
        foreach (string sliderId in new[] { lockedSliderId, spiritSliderId })
        {
            UiNumericSlider locked = Assert.IsType<UiNumericSlider>(Element(menu, sliderId));
            Assert.False(locked.Enabled);
            Assert.True(locked.ReadOnly);
        }
        UiLabel warning = Assert.IsType<UiLabel>(Element(menu, meltdownId + "-lock-reason"));
        Assert.Equal("Hardcore requires Meltdown and its default settings.", warning.Text);
        Assert.Equal(new UiColor(232, 184, 99), warning.Color);
        Assert.False(warning.Muted);
        Assert.Equal(Element(menu, meltdownId).Bounds.Bottom, warning.Bounds.Y);
        Assert.Single(Descendants(menu.BuildView().Root).OfType<UiLabel>(), label => label.Text == warning.Text);
        Assert.DoesNotContain(Descendants(menu.BuildView().Root), element => element.Id == "mod-setting-description-" + lockedSliderId["mod-setting-".Length..]);
        Assert.DoesNotContain("Hardcore", Assert.IsType<UiLabel>(Element(menu, "mod-setting-description-" + spiritSliderId["mod-setting-".Length..])).Text);
        menu.PrepareViewport(1280, 720);
        UiView warningView = menu.BuildView();
        warningView.Resize(1280, 720);
        warning = Assert.Single(Descendants(warningView.Root).OfType<UiLabel>(), label => label.Id == meltdownId + "-lock-reason");
        warningView.Pointer(warning.Bounds.X + 4, warning.Bounds.Y + 4, pressed: true);
        warningView.Pointer(warning.Bounds.X + 4, warning.Bounds.Y + 4, pressed: false);
        Assert.Equal(meltdownId, warningView.FocusedElement?.Id);
        Assert.True(Assert.IsType<UiToggleSettingRow>(Element(menu, meltdownId)).Value);
        Assert.False(runtime.IsReloadPending);
        menu.Navigate(MenuInput.Left);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == lockedSliderId);

        UiView pointerView = menu.BuildView();
        pointerView.Resize(1280, 768);
        UiElement itemsCategory = Descendants(pointerView.Root).Single(element => element.Id == "mod-settings-category-Items");
        pointerView.Pointer(itemsCategory.Bounds.X + 10, itemsCategory.Bounds.Y + 10, pressed: true);
        string bookId = Assert.Single(menu.Entries, entry => entry.Label == "Girl Next Door").Id;
        menu.Navigate(MenuInput.Down);
        Assert.Equal(bookId, menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.True(Assert.IsType<UiToggleSettingRow>(Element(menu, bookId)).Value);
        Assert.Equal(1, Assert.Single(runtime.ReadBehaviorSettings(ModRuntime.MemoriaPackageId), setting => setting.Parameter == "Girl Next Door").Value);

        CaptureHardcoreComponents(menu, meltdownId, bookId);

        foreach (string category in new[] { "Field", "Party", "FFVII" })
        {
            menu.Execute(new("mod-settings-category", category));
        }
        UiView view = menu.BuildView();
        view.Resize(1280, 768);
        Assert.IsType<UiToggleSettingRow>(view.FocusedElement);
        UiScrollPanel scroll = Assert.IsType<UiScrollPanel>(Descendants(view.Root).Single(element => element.Id == "mod-settings-options"));
        Assert.True(scroll.MaximumOffset > 0);
        UiRect helpBounds = Descendants(view.Root).Single(element => element.Id == "mod-settings-help").Bounds;
        Assert.True(helpBounds.Y >= scroll.Bounds.Bottom && helpBounds.Bottom <= 768);
        int wheelX = (int)(scroll.Bounds.X + 5);
        int wheelY = (int)(scroll.Bounds.Y + 5);
        menu.HandleMenuWheel(wheelX, wheelY, -12000);
        Assert.Equal(scroll.MaximumOffset, scroll.Offset);
        menu.HandleMenuWheel(wheelX, wheelY, 12000);
        Assert.Equal(0, scroll.Offset);
        menu.Navigate(MenuInput.PageDown);
        Assert.True(scroll.Offset > 0);
        Assert.False(scroll.Bounds.Intersect(view.FocusedElement!.Bounds).IsEmpty);
        Assert.Equal(helpBounds, Descendants(view.Root).Single(element => element.Id == "mod-settings-help").Bounds);

        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("mods", menu.ScreenId);
        Assert.Equal(1, Assert.Single(runtime.ReadBehaviorSettings(ModRuntime.MemoriaPackageId), setting => setting.Parameter == "Girl Next Door").Value);
    }

    private static void CaptureHardcoreComponents(MenuController menu, string meltdownId, string bookId)
    {
        if (Environment.GetEnvironmentVariable("MEMORIA_MODS_PREVIEW_OUTPUT") is not { Length: > 0 } output)
        {
            return;
        }

        menu.SelectEntry("mod-settings", meltdownId, allowDisabled: true);
        menu.Navigate(MenuInput.Right);
        menu.PrepareViewport(1280, 768);
        UiView view = menu.BuildView();
        view.Resize(1280, 768);
        using SKBitmap bitmap = new(1280, 768, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap, gameDirectory: ""))
        {
            view.Draw(canvas, new UiTheme());
        }
        Directory.CreateDirectory(output);
        bitmap.SavePng(Path.Combine(output, "mod-settings-hardcore.png"));
        menu.Navigate(MenuInput.Left);
        menu.SelectEntry("mod-settings", bookId);
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(2048, 1080)]
    public void DescriptionsAndLockExplanationFitTheirRenderedBounds(int width, int height)
    {
        using ModRuntime runtime = Runtime();
        foreach (IModService service in new IModService[] { runtime, new LockedMods(runtime) })
        {
            MenuController menu = Menu(service);
            menu.Execute(new("mod-settings-open", PackageId));
            UiView view = menu.BuildView();
            view.Resize(width, height);
            UiRecordingCanvas canvas = new();
            view.Draw(canvas, new UiTheme());
            foreach (UiLabel label in Descendants(view.Root).OfType<UiLabel>().Where(label => label.Id?.StartsWith("mod-setting-description-", StringComparison.Ordinal) == true || label.Id == "mod-settings-help"))
            {
                var text = canvas.Texts.Last(text => text.Text == label.Text);
                UiSize measured = canvas.MeasureText(text.Text, text.FontSize, text.Bounds.Width);
                Assert.True(measured.Height <= text.Bounds.Height + 0.01f, $"{label.Id}: text height {measured.Height} exceeds {text.Bounds.Height}.");
                Assert.True(text.Bounds.X >= 0 && text.Bounds.Y >= 0);
                Assert.True(text.Bounds.Right <= width && text.Bounds.Bottom <= height);
            }
        }
    }

    private sealed class UiRecordingCanvas : IUiCanvas
    {
        public List<(string Text, float FontSize, UiRect Bounds)> Texts { get; } = [];
        public UiSize MeasureText(string text, float fontSize, float maximumWidth)
        {
            float lines = text.Split('\n').Sum(line => Math.Max(1, MathF.Ceiling(line.Length * fontSize * 0.6f / maximumWidth)));
            return new UiSize(maximumWidth, lines * fontSize * 1.5f);
        }
        public void Text(string text, float fontSize, UiRect bounds, UiColor color)
        {
            Texts.Add((text, fontSize, bounds));
        }
        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment)
        {
            Text(text, fontSize, bounds, color);
        }
        public void Fill(UiRect bounds, UiColor color)
        {
        }
        public void MenuPointer(UiRect bounds)
        {
        }
        public void Image(UiImageSource source, UiRect bounds)
        {
        }
        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
        {
        }
        public void PushClip(UiRect bounds)
        {
        }
        public void PopClip()
        {
        }
    }

    private sealed class LockedMods(ModRuntime runtime) : IModService
    {
        public const string Reason = "The difficulty fixes these settings.";
        public int Writes { get; private set; }
        public ModCatalogSnapshot Catalog => runtime.Catalog;
        public ModServiceView View => runtime.View;
        public bool AutoEnableNewMods => runtime.AutoEnableNewMods;
        public bool IsReloadPending => runtime.IsReloadPending;
        public IReadOnlyList<ModDiagnostic> Diagnostics => runtime.Diagnostics;
        public string? GetPackageLockReason(string packageId) => Reason;
        public string? GetBehaviorSettingLockReason(string packageId, string behavior, string parameter) => Reason;
        public IReadOnlyList<BehaviorModSetting> ReadBehaviorSettings(string packageId) => runtime.ReadBehaviorSettings(packageId);
        public ModOperationResult SetEnabled(string packageId, bool enabled)
        {
            Writes++;
            return runtime.SetEnabled(packageId, enabled);
        }
        public ModOperationResult SetAutoEnableNewMods(bool enabled) => runtime.SetAutoEnableNewMods(enabled);
        public void Refresh() => runtime.Refresh();
        public IDisposable Subscribe(Action<ModCatalogSnapshot> changed) => runtime.Subscribe(changed);
        public ModOperationResult SetBehaviorSetting(string packageId, string behavior, string parameter, int value)
        {
            Writes++;
            return runtime.SetBehaviorSetting(packageId, behavior, parameter, value);
        }
    }

    private ModRuntime Runtime()
    {
        WriteStatusMod("Balance", "balance");
        ModRuntime runtime = new(root, watch: false, debounce: TimeSpan.Zero);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        return runtime;
    }

    private void WriteStatusMod(string name, string id)
    {
        WriteBundled(name + "/mod.json", System.Text.Json.JsonSerializer.Serialize(new { id, name, package = "Memoria", description = new { en = "Battle stat adjustments." } }));
        WriteBundled(name + "/statuses/defense.json", """
            {
              "id": "Vit0",
              "statModifiers": {
                "Vitality": {
                  "operation": "ReducePercent",
                  "value": {
                    "default": 50,
                    "label": { "en": "Vitality reduction", "ru": "\u0424\u0438\u0437\u0438\u0447\u0435\u0441\u043a\u0430\u044f \u0437\u0430\u0449\u0438\u0442\u0430" }
                  }
                },
                "Spirit": {
                  "operation": "ReducePercent",
                  "value": {
                    "default": 25,
                    "min": 10,
                    "max": 90,
                    "description": { "en": "Reduces magical defense while the status is active.", "ru": "\u0421\u043d\u0438\u0436\u0430\u0435\u0442 \u043c\u0430\u0433\u0438\u0447\u0435\u0441\u043a\u0443\u044e \u0437\u0430\u0449\u0438\u0442\u0443." }
                  }
                }
              }
            }
            """);
    }

    [Theory]
    [InlineData("ru", "\u0424\u0438\u0437\u0438\u0447\u0435\u0441\u043a\u0430\u044f \u0437\u0430\u0449\u0438\u0442\u0430", "\u0421\u043d\u0438\u0436\u0430\u0435\u0442 \u043c\u0430\u0433\u0438\u0447\u0435\u0441\u043a\u0443\u044e \u0437\u0430\u0449\u0438\u0442\u0443.")]
    [InlineData("fr", "Vitality reduction", "Reduces magical defense while the status is active.")]
    public void StatusSettingsUseTheActiveLanguageAndOmitAbsentDescriptions(string language, string label, string description)
    {
        using ModRuntime runtime = Runtime();
        MenuController menu = Menu(runtime);
        menu.ConnectLocalizationText((_, original) => original, () => language);
        menu.Execute(new("mod-settings-open", PackageId));
        Assert.Equal(label, Assert.IsType<UiNumericSlider>(Element(menu, VitalityId)).Text);
        UiLabel help = Assert.IsType<UiLabel>(Element(menu, SpiritDescriptionId));
        Assert.True(help.Muted);
        Assert.Equal(description, help.Text);
        Assert.DoesNotContain(Descendants(menu.BuildView().Root), element => element.Id == "mod-setting-description-status/balance/Vit0/Vitality");
    }

    [Fact]
    public void BundledRareItemFixUsesNormalSettingsAndYieldsToInstalledRules()
    {
        const string id = "memoria-rare-item-fix";
        string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Rare Item Fix");
        foreach (string file in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories))
        {
            WriteBundled(Path.Combine("Rare Item Fix", Path.GetRelativePath(fixture, file)), File.ReadAllText(file));
        }
        Directory.CreateDirectory(Path.Combine(root, "Mods"));
        File.WriteAllText(Path.Combine(root, "Mods", "mods.ini"), "auto_enable_new_mods = 0");
        using (ModRuntime runtime = new(root, watch: false))
        {
            GameplayTuningPolicy policy = Publish(runtime);
            Assert.Equal(new[] { 128, 79, 25, 24 }, Counts(policy, true));
            Assert.Equal(new[] { 178, 51, 15, 12 }, Counts(policy, false));
            MenuController menu = Menu(runtime);
            menu.ConnectLocalizationText((_, original) => original, () => "ru");
            menu.Execute(new("mod-settings-open", ModRuntime.MemoriaPackageId));
            menu.Navigate(MenuInput.Right);
            MenuEntry toggle = Assert.Single(menu.Entries, entry => entry.Label == "Исправление «Раритета»");
            Assert.Contains("при краже", toggle.Help);
            Assert.True(Assert.IsType<UiToggleSettingRow>(Element(menu, toggle.Id)).Value);
            menu.SelectEntry("mod-settings", toggle.Id);
            menu.Navigate(MenuInput.Confirm);
            Assert.Equal(new[] { 128, 114, 14, 0 }, Counts(Publish(runtime), true));
        }
        using ModRuntime restarted = new(root, watch: false);
        Assert.Equal(new[] { 128, 114, 14, 0 }, Counts(Publish(restarted), true));
        Assert.True(restarted.SetBehaviorSetting(ModRuntime.MemoriaPackageId, "component", id, 1).Success);
        Assert.Equal(new[] { 128, 79, 25, 24 }, Counts(Publish(restarted), true));

        string folder = Path.Combine(root, "Mods", "Memoria", "Custom");
        Directory.CreateDirectory(Path.Combine(folder, "gameplay"));
        File.WriteAllText(Path.Combine(folder, "mod.json"), """{"id":"z-custom","name":"Custom","package":"Memoria","description":{"en":"Custom weights"}}""");
        File.WriteAllText(Path.Combine(folder, "mod.ini"), "enabled = 1");
        File.WriteAllText(Path.Combine(folder, "gameplay", "rules.json"), """
            {"schemaVersion":1,"tuning":[
              {"setting":"RareItemFirst","value":0},
              {"setting":"RareItemSecond","value":0},
              {"setting":"RareItemThird","value":0},
              {"setting":"RareItemFourth","value":100}
            ]}
            """);
        restarted.RequestRefresh();
        Assert.Equal(new[] { 0, 0, 0, 256 }, Counts(Publish(restarted), true));

        static GameplayTuningPolicy Publish(ModRuntime runtime)
        {
            Assert.True(runtime.PreparePending(force: true), string.Join(Environment.NewLine, runtime.Diagnostics));
            Assert.True(runtime.CommitPending());
            return GameplayTuningPolicy.FromCatalog(runtime.Catalog);
        }

        static int[] Counts(GameplayTuningPolicy policy, bool rareItem)
        {
            int[] counts = new int[4];
            RareItemProbabilities weights = policy.Apply(new GameplayTuning()).RareItem;
            for (int sample = 0; sample < 256; sample++)
            {
                counts[BattleEnemyRewardDefinition.SelectDropSlot((byte)sample, rareItem, weights)]++;
            }
            return counts;
        }
    }

    [Fact]
    public void DescriptorSettingsRefreshDescriptionsWhenTheLanguagePublishes()
    {
        const string id = "readable-fixture";
        string component = Path.Combine(root, "Mods", "Memoria", "Practical folder");
        Directory.CreateDirectory(component);
        File.WriteAllText(Path.Combine(component, "mod.json"), """{"id":"readable-fixture","name":"Readable fixture","package":"Memoria","description":{"en":"English description","fr":"French description","jp":"Japanese description","ru":"Russian description"}}""");
        File.WriteAllText(Path.Combine(component, "payload.txt"), "test");
        string localized = Path.Combine(root, "Mods", "Memoria", "Dataset", "Localization");
        Directory.CreateDirectory(localized);
        File.WriteAllText(Path.Combine(localized, "localization.manifest.json"), "{}");
        using ModRuntime runtime = new(root, watch: false);
        PublishDescriptorSettings();
        MenuController menu = Menu(runtime, ModRuntime.MemoriaPackageId);
        menu.ConnectLocalizationText((_, original) => original, () => runtime.LocalizationPrimaryTarget ?? "fr");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("mod-settings", menu.BuildView().FocusedElement?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("mod-settings", menu.ScreenId);
        menu.Navigate(MenuInput.Right);
        AssertLanguage("French description");

        foreach ((string language, string description) in new[] { ("ja", "Japanese description"), ("ru", "Russian description"), ("it", "English description") })
        {
            Assert.True(runtime.SetLocalizationSelection(["Memoria/Dataset"], language).Success);
            PublishDescriptorSettings();
            AssertLanguage(description);
        }

        void PublishDescriptorSettings()
        {
            Assert.True(runtime.PreparePending(force: true));
            Assert.True(runtime.CommitPending());
        }

        void AssertLanguage(string description)
        {
            MenuEntry setting = Assert.Single(menu.Entries, entry => entry.Label == "Readable fixture");
            Assert.Equal(description, setting.Help);
            Assert.Equal(description, Assert.IsType<UiLabel>(Element(menu, "mod-setting-description-component/" + id)).Text);
        }
    }

    [Fact]
    public void OfflineSettingsGroupInstalledAndBundledCopiesByComponentIdentity()
    {
        WriteBundled("Girl Next Door/mod.ini", "enabled=0");
        string folder = Path.Combine(root, "Mods", "Memoria", "Magazine");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "mod.json"), """{"id":"girl-next-door","name":"Girl Next Door","package":"Memoria","description":{"fr":"Lire le magazine.","en":"Read the magazine."}}""");
        WriteStatusMod("Meltdown", "memoria-meltdown");
        using ModRuntime runtime = new(root, watch: false, debounce: TimeSpan.Zero);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        Assert.Contains(runtime.ReadBehaviorSettings(ModRuntime.MemoriaPackageId), setting => setting.Parameter == "Girl Next Door");
        Assert.Contains(runtime.ReadBehaviorSettings(ModRuntime.MemoriaPackageId), setting => setting.Parameter == "girl-next-door");

        MenuController menu = Menu(runtime, ModRuntime.MemoriaPackageId);
        menu.ConnectLocalizationText((_, original) => original, () => "fr");
        menu.Execute(new("mod-settings-open", ModRuntime.MemoriaPackageId));
        Assert.DoesNotContain(menu.Entries, entry => entry.Label is "Girl Next Door" or "Meltdown");
        menu.SelectEntry("mod-settings", "mod-settings-category-Items");
        menu.Navigate(MenuInput.Right);
        MenuEntry cover = Assert.Single(menu.Entries, entry => entry.Label == "Girl Next Door");
        Assert.Equal("official-memoria-girl-next-door", cover.Id);
        Assert.Equal("Lire le magazine.", cover.Help);
        menu.SelectEntry("mod-settings", "mod-settings-category-Battle");
        menu.Navigate(MenuInput.Right);
        Assert.Contains(menu.Entries, entry => entry.Label == "Meltdown");
        Assert.Single(menu.Entries, entry => entry.Label == "Girl Next Door");
    }

    [Fact]
    public void LocalComponentsInDescriptorGroupsHaveTheirOwnCard()
    {
        const string component = "local-example";
        string folder = Path.Combine(root, "Mods", "Memoria", "Example");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "mod.json"), """{"id":"local-example","name":"Local example","package":"Example group","description":{"en":"Component settings."}}""");
        using ModRuntime runtime = new(root, watch: false, debounce: TimeSpan.Zero);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        ModPackage package = Assert.Single(runtime.InstalledPackages, installed => installed.Descriptor?.Id == component);
        string groupId = Assert.IsType<string>(ModRuntime.SettingsGroupId(package));
        MenuController menu = new();
        menu.ConnectMods(runtime);
        menu.Open("mods");
        menu.Execute(new("mod-settings-open", groupId));
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Down);
        Assert.Equal("mod-setting-component/" + component, menu.SelectedEntry?.Id);
        UiButton actions = Assert.IsType<UiButton>(Element(menu, "mod-setting-component/" + component + "-actions"));
        Assert.Equal("⋯", actions.Text);
        Assert.Contains("Actions", Assert.IsType<UiLabel>(Element(menu, "mod-settings-help")).Text);
        menu.Navigate(MenuInput.Tab);
        Assert.Same(actions, menu.BuildView().FocusedElement);
        menu.Navigate(MenuInput.Alternate);
        Assert.Equal("mods-library-actions", menu.ScreenId);
        Assert.IsType<UiButton>(Element(menu, "component-action-toggle"));
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("mod-setting-component/" + component, menu.BuildView().FocusedElement?.Id);
    }

    private void WriteBundled(string relativePath, string content)
    {
        string path = Path.Combine(root, "BundledMods", "Memoria", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static MenuController Menu(IModService service, string packageId = ModRuntime.MemoriaPackageId)
    {
        MenuController menu = new();
        menu.ConnectMods(service);
        menu.Open("mods");
        menu.SelectEntry("mods", packageId);
        return menu;
    }

    private static UiElement Element(MenuController menu, string id)
    {
        UiView view = menu.BuildView();
        view.Resize(2048, 1080);
        return Assert.Single(Descendants(view.Root), element => element.Id == id);
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
