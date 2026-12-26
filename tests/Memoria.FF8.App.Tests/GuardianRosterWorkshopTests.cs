using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class GuardianRosterWorkshopTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "memoria-gf-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", "GameplayRegression")]
    public void Workshop_persists_a_reordered_effect_chain_and_leaves_other_payloads_and_external_edits_intact(bool classic)
    {
        MenuController menu = Create(MenuPresentation.Classic, classic: classic);
        Enter(menu, "add");
        Enter(menu, "name");
        menu.Execute(new("name-clear"));
        menu.EnterNameText("Aurora");
        menu.Execute(new("name-save"));
        Enter(menu, "portrait");
        Enter(menu, "109");
        Enter(menu, "effects");
        Enter(menu, "append");
        Enter(menu, "Gilgamesh-9");
        Enter(menu, "append");
        Enter(menu, "Angelo-2");
        Enter(menu, "step-2");
        Enter(menu, "earlier");
        Enter(menu, "step-0");
        Enter(menu, "remove");
        Enter(menu, "append");
        Enter(menu, "Howl-0");
        Enter(menu, "learned-limit");
        Enter(menu, "mode");
        menu.Back();
        Enter(menu, "character");
        Enter(menu, "4");
        Enter(menu, "auto");
        Enter(menu, "Gilgamesh");
        Enter(menu, "abilities");
        Enter(menu, "1");
        Enter(menu, "1");
        menu.Back();
        Enter(menu, "apply");
        Assert.False(Directory.Exists(root));
        Enter(menu, "original");
        Enter(menu, "3");
        Enter(menu, "remove");
        Enter(menu, "apply");
        Enter(menu, "save");
        Assert.Equal("workshop-package", menu.ScreenId);
        Assert.False(Directory.Exists(root));
        Enter(menu, "write");
        Assert.Equal("mods-gf-roster", menu.ScreenId);
        string directory = Assert.Single(Directory.GetDirectories(Path.Combine(root, "Memoria")));
        Assert.Contains("enabled=0", File.ReadAllText(Path.Combine(directory, "mod.ini")));
        var package = new ModPackage("Memoria/" + Path.GetFileName(directory), "Aurora", ModFormat.Memoria, false, false, ModEffectiveStatus.Disabled, directory);
        GuardianRosterPackage initial = GuardianRosterPackageStore.Open(package);
        GuardianDefinition draft = initial.Document.Guardians[0];
        Assert.Equal("Aurora", draft.Name);
        Assert.Equal(4, draft.Character);
        Assert.Equal(109, draft.Portrait);
        Assert.Equal(GuardianAutoSummon.Gilgamesh, draft.AutoSummon);
        Assert.Equal(GuardianEffectMode.Random, draft.Mode);
        Assert.True(draft.RequireLearnedLimit);
        Assert.Equal([new GuardianEffect(GuardianEffectKind.Angelo, 2), new GuardianEffect(GuardianEffectKind.Gilgamesh, 9), new GuardianEffect(GuardianEffectKind.Howl)], draft.Effects.ToArray());
        Assert.Contains(1, draft.Abilities);
        Assert.True(initial.Document.Guardians[1].Removed);
        Assert.Equal(3, initial.Document.Guardians[1].NativeId);

        string other = Path.Combine(directory, GuardianForceAbilityMods.PayloadPath);
        File.WriteAllText(other, "unrelated");
        Enter(menu, draft.Id);
        Enter(menu, "effects");
        Enter(menu, "mode");
        menu.Back();
        Enter(menu, "apply");
        Enter(menu, "save");
        Assert.Equal(GuardianEffectMode.Sequential, GuardianRosterPackageStore.Open(package).Document.Guardians[0].Mode);
        Assert.Equal("unrelated", File.ReadAllText(other));
        Assert.Throws<InvalidDataException>(() => GuardianRosterPackageStore.Save(root, initial, initial.Document, [package]));
        Enter(menu, draft.Id);
        Enter(menu, "delete");
        Enter(menu, "discard");
        Enter(menu, "save");
        Assert.True(Assert.Single(GuardianRosterPackageStore.Open(package).Document.Guardians).Removed);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    [Trait("Category", "GameplayRegression")]
    public void Expanded_grid_has_distinct_portraits_and_supports_both_directions(MenuPresentation presentation)
    {
        MenuData data = ExpandedData();
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.Open("gf");
        menu.Navigate(MenuInput.PageRight);
        Assert.Equal("gf-16", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Left);
        Assert.Equal("gf-15", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Down);
        Assert.Equal("gf-22", menu.SelectedEntry?.Id);
        menu.Navigate(MenuInput.Right);
        Assert.Equal("gf-0", menu.SelectedEntry?.Id);
        menu.HandleMenuWheel(300, 240, -120);
        Assert.Equal("gf-16", menu.SelectedEntry?.Id);
        UiElement[] elements = Descendants(menu.BuildView().Root).ToArray();
        Assert.Equal(23, elements.OfType<UiImage>().Count(image => image.Source?.Kind == UiImageKind.GuardianForcePortrait));
        Assert.Contains(elements.OfType<UiImage>(), image => image.Source == new UiImageSource(UiImageKind.GuardianForcePortrait, 109));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("gf-16", menu.GuardianForce?.Id);
        menu.Navigate(MenuInput.PageRight);
        Assert.Equal("gf-17", menu.GuardianForce?.Id);
    }

    [Fact]
    public void Reset_menu_uses_authored_names_without_requesting_a_native_subject_and_hides_removed_guardians()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        GuardianDefinition extra = new() { Id = "test/dawn", Name = "Dawn", Portrait = 109, Effects = [new(GuardianEffectKind.Odin)] };
        GuardianDefinition removed = new() { Id = "test/removed", NativeId = 3, Removed = true };
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().WithGuardianRoster([extra, removed]);
        List<int> applied = [];
        MenuController menu = new(() => new MenuData());
        menu.ConnectGuardianForceReset(() => vitals, id => GameNames.DefaultName(GameNames.GuardianForceSubject(id)), ids => applied.AddRange(ids));
        menu.Open("debug-session", true);
        Enter(menu, MenuController.GuardianForceResetScreen);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == "3");
        Assert.Contains(menu.Entries, entry => entry.Id == "16" && entry.Label.Contains("Dawn", StringComparison.Ordinal));
        Enter(menu, "16");
        Enter(menu, "selected");
        menu.BuildView();
        Enter(menu, "reset");
        Assert.Equal([16], applied);
    }

    [Theory]
    [InlineData(1280, 720, MenuPresentation.Classic)]
    [InlineData(640, 448, MenuPresentation.Vector)]
    public void Render_expanded_GFs_and_effect_editor_with_installed_artwork(int width, int height, MenuPresentation presentation)
    {
        string game = TestResources.GameDirectory;
        using GameAssets assets = new(game);
        using BattleAssets battle = new(game);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        MenuController editor = Create(presentation, catalog, battle);
        editor.PrepareViewport(width, height);
        Enter(editor, "add");
        Enter(editor, "portrait");
        Enter(editor, "109");
        Enter(editor, "effects");
        Enter(editor, "append");
        Assert.Equal(4, editor.Entries.Where(entry => entry.Id.StartsWith("Gilgamesh-", StringComparison.Ordinal)).Select(entry => entry.Label).Distinct().Count());
        Assert.Equal(4, editor.Entries.Where(entry => entry.Id.StartsWith("Angelo-", StringComparison.Ordinal)).Select(entry => entry.Label).Distinct().Count());
        editor.SelectEntry(editor.ScreenId, "Gilgamesh-7");
        Render(editor, "effects");
        editor.Navigate(MenuInput.Confirm);
        editor.Back();
        Assert.DoesNotContain(editor.Entries, entry => entry.Id == "damage");
        Render(editor, "editor");
        editor.ConnectLocalizationText((_, fallback) => fallback, () => "ru");
        Assert.Contains(editor.Entries, entry => entry is { Id: "effects", Label: "Боевые эффекты" });
        Render(editor, "editor-ru");
        MenuData data = ExpandedData();
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.Open("gf");
        menu.PrepareViewport(width, height);
        menu.Navigate(MenuInput.PageRight);
        Render(menu, "grid");
        menu.Open("junction-dashboard");
        menu.PrepareViewport(width, height);
        menu.SelectEntry("junction-dashboard", "gf-portrait-gf-16");
        Render(menu, "dashboard");
        UiImage[] guardians = Descendants(menu.BuildView().Root).OfType<UiImage>().Where(image => image.Id?.StartsWith("gf-image-", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(23, guardians.Length);
        Assert.All(guardians, guardian => Assert.False(guardian.Bounds.IsEmpty));
        Assert.All(guardians, guardian => Assert.DoesNotContain(guardians, other => other != guardian && !other.Bounds.Intersect(guardian.Bounds).IsEmpty));
        for (int id = 23; id < 32; id++)
        {
            data.GuardianForces.Add(new() { Id = "gf-" + id, NativeId = id, Portrait = id, Name = "Guardian " + id, Level = id });
        }
        menu.Open("gf");
        menu.PrepareViewport(width, height);
        menu.SelectEntry("gf", "gf-31");
        Render(menu, "full");
        Assert.Equal(32, Descendants(menu.BuildView().Root).OfType<UiImage>().Count(image => image.Source?.Kind == UiImageKind.GuardianForcePortrait));
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("gf-31", menu.GuardianForce?.Id);
        data.GuardianForces.RemoveRange(16, 16);
        menu.Open("gf");
        menu.PrepareViewport(width, height);
        Render(menu, "original");
        Assert.DoesNotContain(Descendants(menu.BuildView().Root), element => element.Id == "gf-next");
        Assert.Equal(16, Descendants(menu.BuildView().Root).OfType<UiImage>().Count(image => image.Source?.Kind == UiImageKind.GuardianForcePortrait));

        void Render(MenuController target, string screen)
        {
            using SKBitmap bitmap = new(width, height);
            using BattlePreviewCanvas renderer = new(bitmap, game);
            renderer.BeginFrame(TimeSpan.Zero);
            UiView view = target.BuildView();
            view.Resize(width, height);
            view.Draw(renderer, target.CreateTheme());
            if (Environment.GetEnvironmentVariable("MEMORIA_FF8_WORKSHOP_RENDER_DIR") is string directory)
            {
                Directory.CreateDirectory(directory);
                bitmap.SavePng(Path.Combine(directory, $"guardians-{screen}-{width}.png"));
            }
        }
    }

    private static MenuData ExpandedData()
    {
        MenuData data = new();
        MenuCharacter character = new() { Id = "character-0", NativeId = 0, Name = "Squall", InParty = true, CurrentHp = 100, MaximumHp = 200, Level = 10 };
        character.Commands.AddRange(["Attack", "--", "--", "--"]);
        character.CommandIds.AddRange(["0", "0", "0"]);
        character.AbilityIds.AddRange(["0", "0", "0", "0"]);
        data.Characters.Add(character);
        int[] portraits = [109, 97, 113, 17, 98, 128, 16];
        string[] names = ["Odin", "Gilgamesh", "Phoenix", "Boko", "MiniMog", "Moomba", "Angelo"];
        for (int id = 0; id < 16 + portraits.Length; id++)
        {
            data.GuardianForces.Add(new() { Id = "gf-" + id, NativeId = id, Portrait = id < 16 ? id : portraits[id - 16], Name = id < 16 ? GameNames.DefaultName(id + 16) : names[id - 16], Level = id + 1 });
        }
        return data;
    }

    private MenuController Create(MenuPresentation presentation, LiveMenuCatalog? catalog = null, BattleAssets? battle = null, bool classic = true)
    {
        var source = GuardianForceAbilityEditorTests.Source();
        MenuController menu = new(() => new MenuData()) { Presentation = presentation };
        menu.ConnectGuardianForceEditor(() => new(source, null, [], [], []), id => GameNames.DefaultName(id + 16), id => "Ability " + id, id => "Description " + id, action => action.ToString(), (_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), (_, _, _) => throw new InvalidOperationException());
        menu.ConnectGuardianRoster(new(root, () => [], () => { }, id => GameNames.DefaultName(GameNames.CharacterSubject(id)), id => catalog?.CardName(id) ?? "Card " + id, effect => battle is null ? effect.Kind.ToString() : GuardianRosterServices.AttackName(effect, battle.NativeActions)));
        menu.GuardianEditorEditionSupported = classic;
        menu.Open("mods-create");
        Assert.True(menu.Entries.Single(entry => entry.Id == "mods-create-roster").Enabled);
        Enter(menu, "mods-create-roster");
        return menu;
    }

    private static void Enter(MenuController menu, string id)
    {
        menu.SelectEntry(menu.ScreenId, id);
        menu.Navigate(MenuInput.Confirm);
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
            Directory.Delete(root, recursive: true);
        }
    }
}
