using SkiaSharp;
using System.Text.Json;
using System.Numerics;
using Memoria.FF8.GameUi;
using Memoria.FF8.Events;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Mods;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

/// <summary>GPU-independent diagnostics for the same menu and laboratory views used by the host.</summary>
internal static partial class MenuPreview
{
    public static int Run(string[] args)
    {
        string screen = "debug-room";
        string? output = null;
        string gameDirectory = LaunchOptions.ConfiguredGameDirectory;
        int width = 960;
        int height = 540;
        bool resolutionSpecified = false;
        MenuPresentation presentation = MenuPresentation.Vector;
        UiTheme theme;
        bool expanded = false;
        int textScale = 100;
        int fontSize = 24;
        double previewTime = 0;
        string? statePath = null;
        string? characterId = null;
        int nameSubject = 0;
        int namePage = 0;
        string? inputs = null;
        string? requestedLanguage = null;
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument == "--expanded")
            {
                expanded = true;
                continue;
            }
            if (argument is not ("--ui" or "--screen" or "--output" or "--resolution" or "--game-dir" or "--state" or "--character" or "--name-subject" or "--name-page" or "--inputs" or "--text-scale" or "--font-size" or "--time" or "--language") || ++index == args.Length)
            {
                throw new ArgumentException($"Unknown or incomplete menu preview argument '{argument}'.");
            }
            string value = args[index];
            switch (argument)
            {
                case "--ui":
                    presentation = value.ToLowerInvariant() switch
                    {
                        "vector" => MenuPresentation.Vector,
                        "custom" or "classic" => MenuPresentation.Classic,
                        _ => throw new ArgumentException("Menu preview --ui requires vector or custom.")
                    };
                    break;
                case "--text-scale":
                    textScale = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--font-size":
                    fontSize = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--time":
                    previewTime = double.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--language":
                    requestedLanguage = SystemTextCatalog.NormalizeMenuLanguage(value) ?? throw new ArgumentException("Menu preview --language requires en, fr, de, it, es, ja (jp) or ru.");
                    break;
                case "--inputs":
                    inputs = value;
                    break;
                case "--name-subject":
                    nameSubject = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--name-page":
                    namePage = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--game-dir":
                    gameDirectory = Path.GetFullPath(value);
                    break;
                case "--state":
                    statePath = Path.GetFullPath(value);
                    break;
                case "--character":
                    characterId = value;
                    break;
                case "--screen":
                    screen = value;
                    break;
                case "--output":
                    output = Path.GetFullPath(value);
                    break;
                case "--resolution":
                    resolutionSpecified = true;
                    string[] size = value.Split('x', 'X');
                    if (size.Length != 2)
                    {
                        throw new ArgumentException("Menu preview resolution requires WxH.");
                    }
                    width = int.Parse(size[0], System.Globalization.CultureInfo.InvariantCulture);
                    height = int.Parse(size[1], System.Globalization.CultureInfo.InvariantCulture);
                    break;
            }
        }
        if (!resolutionSpecified)
        {
            height = presentation == MenuPresentation.Vector ? 540 : 672;
        }
        theme = MenuTheme.Create(new UiPreferences { MenuPresentation = presentation });
        if (output is null || width is < 320 or > 4096 || height is < 240 or > 4096 || textScale is not (100 or 125 or 150) || fontSize is < 6 or > 48 || !double.IsFinite(previewTime) || previewTime is < 0 or > 86400)
        {
            throw new ArgumentException("Menu preview requires --output <PNG>, optional --ui <vector|custom>, --screen <screen-id|battle-debug>, --state <standalone.json>, --character <menu-id>, --expanded, --resolution WxH, --text-scale <100|125|150>, --font-size <6..48>, --language <en|fr|de|it|es|ja|ru> and --time <0..86400 seconds>.");
        }
        UiView view;
        ModelBrowserController? modelFixture = null;
        using GameWorld? tutorialWorld = screen == "native-tutorial" && statePath is not null ? new(new GameSession(PlayerStateLoader.Load(statePath, gameDirectory)), gameDirectory) : null;
        using var mods = new ModRuntime(applicationBaseDirectory: Memoria.FF8.Platform.ApplicationInstallation.DataDirectory, watch: false, additionalBaseDirectories: [gameDirectory]);
        mods.PreparePending(true);
        mods.CommitPending();
        using IResourceSource? source = !string.IsNullOrEmpty(gameDirectory) && mods.Catalog.Packages.Any(package => package.HasLocalization && package.Status == ModEffectiveStatus.Active) ? GameDataSourceFactory.Open(gameDirectory) : null;
        LocalizationPreparation? localization = source is null ? null : LocalizationRuntime.PrepareReadOnly(mods.Catalog, mods.LocalizationOrder, source.Descriptor,
            nativeCatalog: () => LocalizationSourceExporter.Read(gameDirectory, source.Descriptor.Language),
            keyCatalog: () => LocalizationSourceExporter.Read(gameDirectory, source.Descriptor.Language, includeFingerprints: false));
        using var localizationRevision = localization?.InputRevision;
        ResourceService? menuResources = source is null ? null : new ResourceService(source);
        string? modLanguage = null;
        if (menuResources != null && localization is { RequiresSelection: false })
        {
            menuResources.PrepareLocalization(localization.Catalog).Commit("Preview localization opened");
            modLanguage = GameResourceHost.SelectedLocalizationLanguage(localization, mods.LocalizationPrimaryTarget);
        }
        string language = requestedLanguage ?? modLanguage ?? menuResources?.ResourceLanguage ?? "en";
        string Localize(string key, string original) => menuResources?.Localize(key, original) ?? original;
        string PreviewText(string id, string original) => SystemTextCatalog.Translate(Localize, "preview.authoring." + id, original, language);
        float effectiveTextScale = fontSize / 24f * textScale / 100f;
        if (screen.StartsWith("player-save", StringComparison.Ordinal))
        {
            view = BuildPlayerSavePreview(screen, statePath, effectiveTextScale, gameDirectory);
        }
        else if (screen == "party-selection")
        {
            NativePartyMenuState menu = new(0, string.Empty, string.Empty, 0, 0, 0, 0, 0, NativePartyMenuPhase.Active, 2, [0, 4, 255], 0x3F, 1, 1, false, NativeFieldMenuKind.PartySelection, 2, 0, null, null, null, [1, 2, 3, 5, 255, 255, 255, 255], expanded ? 2 : null);
            MenuData data;
            if (statePath is not null)
            {
                GameState state = PlayerStateLoader.Load(statePath, gameDirectory);
                menu = state.EventState?.GetProperty("PartyMenu").Deserialize<NativePartyMenuState>(new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }) ?? throw new ArgumentException("Party selection preview requires an active party menu.");
                if (!NativePartyMenuProjection.HasPanes(menu))
                {
                    throw new ArgumentException("Party selection preview requires initialized combat and reserve panes.");
                }
                using GameAssets assets = new(gameDirectory);
                IReadOnlySet<int> visible = menu.TemporaryCombatParty!.Concat(menu.TemporaryReserveParty!).Where(row => row != 255).Select(row => (int)row).ToHashSet();
                data = LiveMenuData.Build(state, catalog: LiveMenuCatalog.ReadInstalled(assets), visibleCharacterRows: visible);
            }
            else
            {
                data = MenuDemoData.Create();
                foreach (MenuCharacter character in data.Characters)
                {
                    character.Id = $"character-{character.NativeId}";
                }
            }
            int candidate = 0;
            if (inputs is not null)
            {
                foreach (string input in inputs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    MenuInput direction = Enum.Parse<MenuInput>(input, ignoreCase: true);
                    candidate = PartySelectionView.Navigate(menu, candidate, direction == MenuInput.Left ? -1 : direction == MenuInput.Right ? 1 : 0, direction == MenuInput.Up ? -1 : direction == MenuInput.Down ? 1 : 0);
                }
            }
            view = PartySelectionView.Build(menu, data, candidate, textScale: effectiveTextScale);
        }
        else if (screen == "native-tutorial")
        {
            if (tutorialWorld is null)
            {
                throw new ArgumentException("Native tutorial preview requires a standalone --state with a pending tutorial.");
            }
            tutorialWorld.EnsureField();
            INativeTutorialPresentation tutorial = tutorialWorld.Tutorial ?? throw new InvalidOperationException("No native tutorial is active in this snapshot.");
            tutorial.RefreshPresentation();
            tutorial.Menu.Presentation = presentation;
            tutorial.Menu.ConnectLocalizationText(Localize, () => language);
            view = tutorial.Menu.BuildView();
            theme = tutorial.Menu.CreateTheme();
        }
        else if (screen == "triple-triad")
        {
            if (statePath is null)
            {
                throw new ArgumentException("Triple Triad preview requires a standalone --state with a pending CARDGAME.");
            }
            GameSession session = new(PlayerStateLoader.Load(statePath, gameDirectory));
            using GameWorld world = new(session, gameDirectory);
            world.EnsureField();
            view = world.EnsureTripleTriad()?.BuildView() ?? throw new InvalidOperationException("No CARDGAME is active in this snapshot.");
        }
        else if (screen == "lighting-editor")
        {
            LightingEditorController lights = new(new FieldLightingScene { FieldName = "sample_field" }, PreviewText("sample-package", "Sample resource package"), System.Numerics.Vector3.Zero, 100, _ => null, () => { })
            {
                InterfaceLanguage = () => language,
                LocalizeText = Localize,
                TextScale = effectiveTextScale,
                DisplayFieldName = PreviewText("sample-field", "Sample field")
            };
            lights.AddLight();
            lights.AddFillLight();
            lights.AddSunlight();
            if (expanded || effectiveTextScale > 1)
            {
                lights.OpenAccessibleControls();
            }
            if (expanded)
            {
                lights.NavigateAccessibleControls(UiKey.Tab);
                if (inputs is not null)
                {
                    foreach (string input in inputs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        lights.NavigateAccessibleControls(Enum.Parse<UiKey>(input, ignoreCase: true));
                    }
                }
            }
            view = lights.BuildView();
        }
        else if (screen == "field-scene-3d-edit")
        {
            UiPreferences preferences = new() { TextScale = textScale, UiFontSize = fontSize, MenuPresentation = presentation };
            MenuController scene = new() { Presentation = presentation };
            scene.ConnectPreferences(() => preferences);
            scene.ConnectLocalizationText(Localize, () => language);
            scene.Scene3DAction = _ => { };
            scene.Register(new MenuScreenDefinition
            {
                Id = screen,
                Title = scene.SystemText("scene3d.text.editor-title", "Edit 3D field scene"),
                Help = scene.SystemText("scene3d.text.editor-help", "Gameplay is paused. Changes preview in the field and are written only by Save."),
                Entries = menu =>
                [
                    new("import", menu.SystemText("scene3d.text.import-glb-from-blender", "Import GLB from Blender"), menu.SystemText("scene3d.text.camera-motion-help", "A static authored view suppresses native scroll and shake. Capture-relative mode preserves their projected deltas."), Action: new("field-scene-3d", "import")),
                    new("placement", menu.SystemText("scene3d.text.adjust-placement", "Adjust placement"), menu.SystemText("scene3d.text.placement-help", "Adjust the complete scene instance in native field units. Changes also move its camera."), Action: new("field-scene-3d", "placement")),
                    new("preview", menu.SystemText("scene3d.text.full-screen-field-preview", "Full-screen field preview"), menu.SystemText("scene3d.text.hide-the-editor-panels-press-back-to", "Hide the editor panels. Press Back to return."), Action: new("field-scene-3d", "preview")),
                    new("save", menu.SystemText("scene3d.text.save-scene", "Save scene"), menu.SystemText("scene3d.text.publish-the-current-field-to-the-selected", "Publish the current field to the selected package."), Action: new("field-scene-3d", "save"))
                ],
                Details = _ => [PreviewText("sample-package", "Sample resource package")],
                GalleryEligible = false
            });
            scene.Open(screen);
            scene.PrepareViewport(width, height);
            view = scene.BuildView();
        }
        else if (screen == "scene-inspector")
        {
            SceneInspectorEntry[] entries =
            [
                new("courtyard", SceneInspectorKind.Layer, PreviewText("inspector-courtyard", "Courtyard"), true, [PreviewText("inspector-native-layer", "Original background layer. Visible in the current field.")]),
                new("planter", SceneInspectorKind.Layer, PreviewText("inspector-planter", "Planter"), true, [PreviewText("inspector-native-layer", "Original background layer. Visible in the current field.")]),
                new("gate", SceneInspectorKind.Layer, PreviewText("inspector-gate", "Gate"), true, [PreviewText("inspector-native-layer", "Original background layer. Visible in the current field.")])
            ];
            SceneInspectorController inspector = new(() => new SceneInspectorSnapshot(1, PreviewText("inspector-courtyard", "Courtyard"), 0, entries), command =>
            {
                for (int index = 0; index < entries.Length; index++)
                {
                    if (command.Reset || entries[index].Id == command.EntryId)
                    {
                        entries[index] = entries[index] with { Enabled = command.Reset || command.Enabled == true };
                    }
                }
            }, () => { })
            {
                InterfaceLanguage = () => language,
                LocalizeText = Localize,
                TextScale = effectiveTextScale,
                SyntheticPreviewAvailable = true
            };
            foreach (string input in inputs?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [])
            {
                inspector.Navigate(Enum.Parse<MenuInput>(input, ignoreCase: true));
            }
            view = inspector.BuildView();
        }
        else if (screen == "model-browser")
        {
            ModelBrowserController models = modelFixture = new(
            [
                new("station-guard", PreviewText("station-guard", "Station guard"), PreviewText("field", "Field"), PreviewText("station-guard", "Station guard"), [new("original", PreviewText("original", "Original")), new("resolved", PreviewText("resolved", "Resolved"))], [PreviewText("sample-field-model", "Sample field model")]),
                new("training-enemy", PreviewText("training-opponent", "Training opponent"), PreviewText("battle", "Battle"), PreviewText("training-opponent", "Training opponent"), [new("original", PreviewText("original", "Original"))], [PreviewText("sample-battle-model", "Sample battle model")])
            ], () => { }, (_, _) => { }, (_, _) => { })
            {
                InterfaceLanguage = () => language,
                LocalizeText = Localize,
                TextScale = effectiveTextScale,
                ScopeDescription = PreviewText("sample-models", "FFVIII · Sample models")
            };
            models.Camera.Rotate(0.35f, 0.1f);
            if (expanded)
            {
                models.OpenViewer();
                models.ToggleExpandedPreview();
            }
            if (inputs is not null)
            {
                foreach (string input in inputs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    models.Navigate(Enum.Parse<MenuInput>(input, ignoreCase: true));
                }
            }
            view = models.BuildView();
        }
        else if (screen is "texture-browser" or "texture-matching")
        {
            bool matching = screen == "texture-matching";
            TextureBrowserController textures = new(() => { }, _ => { })
            {
                Matching = matching,
                PreviewAvailable = true,
                ImportedPreviewAvailable = matching,
                TextScale = effectiveTextScale,
                InterfaceLanguage = () => language,
                LocalizeText = Localize,
                ScopeDescription = PreviewText("sample-textures", "FFVIII · Sample textures"),
                WriteDestination = () => PreviewText("sample-package", "Sample resource package"),
                HasImportReview = () => matching
            };
            textures.SetRows(
            [
                new("sample-1", PreviewText("platform-sign", "Platform sign"), PreviewText("station", "Station"), PreviewText("sample-replacement", "Sample replacement for the selected source.")),
                new("sample-2", PreviewText("platform-tiles", "Platform tiles"), PreviewText("station", "Station"), PreviewText("shared-target", "Sample target shared by two field layers."))
            ]);
            textures.Select(1);
            view = textures.BuildView();
            view.Resize(width, height);
            if (expanded)
            {
                textures.Navigate(MenuInput.Alternate);
                textures.Navigate(MenuInput.Confirm);
            }
            if (inputs is not null)
            {
                foreach (string input in inputs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    textures.Navigate(Enum.Parse<MenuInput>(input, ignoreCase: true));
                }
            }
            view = textures.BuildView();
        }
        else if (screen == "battle-debug")
        {
            MenuData fixture = MenuDemoData.Create();
            BattleCombatantDefinition[] party = fixture.Characters.Where(character => character.InParty).Select((character, index) => new BattleCombatantDefinition { Id = $"party-{index}", Name = character.Name, IsPlayer = true, CurrentHp = character.CurrentHp!.Value, MaximumHp = character.MaximumHp!.Value }).ToArray();
            using BattleAssets battleAssets = new(gameDirectory);
            int modelId = battleAssets.EnemyModelIds.First();
            BattleCombatantDefinition enemy = new() { Id = "enemy-0", Name = battleAssets.ReadEnemyName(modelId), ModelId = modelId };
            BattleDebugController editor = new(BattleDebugDefaults.Create(party, enemy, 0), new BattleDebugCatalog { Players = party, Enemies = [enemy] }, BattleAtbMode.Normal, (_, _) => { }, () => { })
            {
                InterfaceLanguage = () => language,
                LocalizeText = Localize,
                TextScale = effectiveTextScale
            };
            if (expanded)
            {
                editor.OpenPanel(1);
                editor.Select(editor.VisibleRowIndices[party.Length], true);
                editor.OpenGroup(1);
            }
            if (inputs is not null)
            {
                foreach (string input in inputs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    editor.Navigate(Enum.Parse<MenuInput>(input, ignoreCase: true));
                }
            }
            view = editor.BuildView();
        }
        else
        {
            UiPreferences preferences = new() { TextScale = textScale, UiFontSize = fontSize, MenuPresentation = presentation, BattleTurnOrder = screen == "turn-order-editor" ? BattleTurnOrderMode.Portraits : BattleTurnOrderMode.Off };
            if (!NativeMenuRuleMods.TryPrepare(mods.Catalog, out NativeMenuRuleMods menuMods, out IReadOnlyList<ModDiagnostic> ruleDiagnostics))
            {
                throw new InvalidDataException(string.Join(" ", ruleDiagnostics.Select(issue => issue.Message)));
            }
            MenuData? liveData = screen == "turn-order-editor" ? MenuDemoData.Create() : null;
            GameState? previewState = null;
            if (statePath is not null)
            {
                previewState = PlayerStateLoader.Load(statePath, gameDirectory);
                using GameAssets assets = new(gameDirectory);
                liveData = LiveMenuData.Build(previewState, catalog: LiveMenuCatalog.ReadInstalled(assets), menuRules: menuMods.Rules);
            }
            MenuController menus = liveData is null ? new() : new(() => liveData);
            menus.ConnectLocalizationText(Localize, () => language);
            ConnectSettingsPreview(menus, language);
            GameplayTuning previewTuning = previewState?.ConfiguredGameplayTuning ?? previewState?.GameplayPreferences.Tuning ?? new();
            GameplayTuningPolicy gameplayPolicy = GameplayTuningPolicy.FromCatalog(mods.Catalog);
            menus.ConnectGameplayTuning(() => gameplayPolicy.Apply(previewTuning), tuning => previewTuning = gameplayPolicy.EditConfigured(previewTuning, tuning), gameplayPolicy.UnavailableReason);
            menus.Presentation = presentation;
            if (screen.StartsWith("tutorial", StringComparison.Ordinal))
            {
                using GameAssets assets = new(gameDirectory);
                IReadOnlySet<int> previewUnlocks = previewState is null ? Enumerable.Range(62, 9).ToHashSet() : previewState.EventState is JsonElement eventState && eventState.TryGetProperty("Scene", out JsonElement scene) && scene.TryGetProperty("UnlockedTutorials", out JsonElement unlocked) ? unlocked.EnumerateArray().Select(value => value.GetInt32()).ToHashSet() : new HashSet<int>();
                menus.ConnectNativeTutorials(assets.ReadNativeTutorialCatalog(), assets.ReadNativeTutorialBrowserCatalog(), () => previewUnlocks, _ => throw new NotSupportedException("Start a native tutorial through its saved request for playback preview."));
                menus.ConnectNativeTutorialExam(assets.ReadNativeTutorialExamCatalog(), () => new(previewState?.SeeD?.TestLevel ?? 0, previewState is null ? 0 : menuMods.Rules.VisibleSeeDRank(previewState) ?? -1, liveData?.Characters.FirstOrDefault()?.Level ?? 1, previewState?.CharacterVitals?.DeepCopy()));
                if (screen is "tutorial-native-information" or "tutorial-native-test" or "tutorial-native-review")
                {
                    menus.Execute(new MenuAction("native-exam-open", "information"));
                }
            }
            menus.ConnectMods(mods);
            menus.ConnectPreferences(() => preferences, action => preferences = preferences.WithSetting(action.SubjectId, action.Value));
            Dictionary<int, string> names = Enumerable.Range(0, GameNames.BokoSubject + 1).Where(GameNames.IsValidSubject).ToDictionary(subject => subject, GameNames.DefaultName);
            menus.ConnectNaming(() => names.Select(pair => new DebugNameTarget(pair.Key, pair.Value, pair.Key is >= 16 and <= 31 ? "GF" : "Character")).ToArray(), (subject, name) => names[subject] = name);
            menus.BattleDebugRequested += () => { };
            if (screen == "title-exit")
            {
                menus.ShowTitleExitConfirmation(() => { });
            }
            else
            {
                menus.Open(screen == "debug-gameplay-rules" ? "debug-room" : screen == "turn-order-editor" ? "config-interface" : screen, liveData is null);
                if (screen == "turn-order-editor")
                {
                    menus.OpenTurnOrderEditor();
                }
            }
            if (screen == "debug-gameplay-rules")
            {
                menus.Execute(new MenuAction("gameplay-rule-open"));
            }
            menus.Data.Settings["UI presentation"] = presentation == MenuPresentation.Vector ? "Vector" : "Custom";
            menus.Data.Settings["UI font"] = preferences.UiFontFamily;
            menus.Data.Settings["UI font size"] = fontSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
            menus.Data.Settings["Dialogue font"] = preferences.DialogueFontFamily;
            menus.Data.Settings["Dialogue font size"] = preferences.DialogueFontSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
            menus.Data.Settings["Text scale"] = textScale.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
            if (characterId is not null)
            {
                menus.Execute(new MenuAction("select-character", characterId));
            }
            if (screen == "main" && expanded)
            {
                menus.Navigate(MenuInput.Confirm);
            }
            if (screen == "language" && expanded)
            {
                menus.Navigate(MenuInput.Confirm);
            }
            if (screen == "debug-name-input")
            {
                menus.Execute(new MenuAction("name-edit", nameSubject.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            if (screen == "name-input")
            {
                menus.OpenNamePrompt(nameSubject, GameNames.DefaultName(nameSubject), _ => { });
            }
            if (menus.IsEditingName)
            {
                for (int page = 0; page < namePage; page++)
                {
                    menus.Navigate(MenuInput.PageRight);
                }
            }
            if (inputs is not null)
            {
                foreach (string input in inputs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    menus.Navigate(Enum.Parse<MenuInput>(input, ignoreCase: true));
                }
            }
            menus.Presentation = preferences.MenuPresentation;
            menus.PrepareViewport(width, height);
            view = menus.BuildView();
            theme = menus.CreateTheme();
        }
        using SKBitmap bitmap = new(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using (BattlePreviewCanvas canvas = new(bitmap, gameDirectory))
        {
            view.Resize(width, height);
            canvas.BeginFrame(TimeSpan.Zero);
            if (modelFixture is not null)
            {
                modelFixture.UpdateViewport(width, height);
                UiRect preview = modelFixture.WindowPreviewBounds();
                EditableModel sample = BuildSampleModel(modelFixture.SelectedIndex == 1);
                canvas.RegisterHostImage(ModelBrowserWorkspace.PreviewImageId, CatalogPreviewPresentation.DrawSoftwareModel(sample, modelFixture.Camera, Math.Clamp((int)preview.Width, 64, 1440), Math.Clamp((int)preview.Height, 64, 920)));
                modelFixture.PreviewImageAvailable = true;
            }
            if (screen is "texture-browser" or "texture-matching")
            {
                canvas.RegisterHostImage(TextureBrowserController.PreviewImageId, new(2, 2, [new(54, 84, 105, 255), new(225, 201, 145, 255), new(225, 201, 145, 255), new(54, 84, 105, 255)]));
                canvas.RegisterHostImage(TextureBrowserController.ImportedPreviewImageId, new(2, 2, [new(50, 93, 74, 255), new(224, 214, 137, 255), new(224, 214, 137, 255), new(50, 93, 74, 255)]));
            }
            if (screen == "scene-inspector")
            {
                canvas.RegisterHostImage(SceneInspectorWorkspace.PreviewImageId, BuildSampleFieldInspectorImage());
            }
            view.Draw(canvas, theme);
            if (previewTime > 0)
            {
                canvas.Fill(new UiRect(0, 0, width, height), new UiColor(0, 0, 0));
                canvas.BeginFrame(TimeSpan.FromSeconds(previewTime));
                view.Draw(canvas, theme);
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        bitmap.SavePng(output);
        Console.WriteLine($"Menu {(statePath is null ? "fixture" : "standalone-save")} preview {screen} ({language}), {width}x{height}: {output}");
        return 0;
    }

    private static EditableModel BuildSampleModel(bool trainingOpponent)
    {
        List<EditableVertex> vertices = [];
        List<int> indices = [];
        Vector4 material = trainingOpponent ? new(0.52f, 0.28f, 0.57f, 1) : new(0.31f, 0.55f, 0.68f, 1);
        Vector4 brass = new(0.94f, 0.68f, 0.31f, 1);
        Vector4 dark = new(0.21f, 0.25f, 0.33f, 1);
        Box(new(0, 0.95f, 0), new(0.82f, 0.88f, 0.48f), material);
        Box(new(0, 1.65f, 0), new(0.52f, 0.46f, 0.49f), brass);
        Box(new(0, 1.67f, 0.23f), new(0.43f, 0.13f, 0.06f), dark);
        Box(new(0.53f, 0.93f, 0), new(0.21f, 0.72f, 0.29f), material);
        Box(new(-0.53f, 0.93f, 0), new(0.21f, 0.72f, 0.29f), material);
        Box(new(0.22f, 0.23f, 0), new(0.27f, 0.60f, 0.32f), dark);
        Box(new(-0.22f, 0.23f, 0), new(0.27f, 0.60f, 0.32f), dark);
        Box(new(0, 0.88f, 0.25f), new(0.35f, 0.18f, 0.05f), brass);
        return new("sample-robot", "Preview", [], [new EditableMesh("body", vertices, indices, -1, Matrix4x4.CreateScale(1, -1, -1))], [], [], default);

        void Box(Vector3 center, Vector3 size, Vector4 color)
        {
            Vector3 half = size / 2;
            Vector3[] normals = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];
            foreach (Vector3 normal in normals)
            {
                Vector3 tangent = Math.Abs(normal.Y) > 0.5f ? Vector3.UnitX : Vector3.UnitY;
                Vector3 bitangent = Vector3.Cross(normal, tangent);
                Vector3 origin = center + normal * half;
                float light = 0.66f + 0.29f * Math.Max(0, Vector3.Dot(normal, Vector3.Normalize(new Vector3(1, 2, 1))));
                Vector4 shade = new(color.X * light, color.Y * light, color.Z * light, color.W);
                int start = vertices.Count;
                vertices.Add(new(origin - tangent * half - bitangent * half, normal, default, default, default, shade));
                vertices.Add(new(origin + tangent * half - bitangent * half, normal, default, default, default, shade));
                vertices.Add(new(origin + tangent * half + bitangent * half, normal, default, default, default, shade));
                vertices.Add(new(origin - tangent * half + bitangent * half, normal, default, default, default, shade));
                indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
            }
        }
    }

    private static Albeoris.Games.FF8.Imaging.PixelImage BuildSampleFieldInspectorImage()
    {
        const int width = 320;
        const int height = 220;
        var image = new Albeoris.Games.FF8.Imaging.PixelImage(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int distance = Math.Abs(x - width / 2);
                bool path = distance < Math.Max(17, y / 3);
                bool wall = y is > 62 and < 97 && distance > 29;
                bool planter = y is > 122 and < 152 && distance is > 70 and < 132;
                int shade = (x / 16 + y / 12) % 2 * 8;
                image.Pixels[y * width + x] = y <= 62 ? new(61, 93, 115, 255)
                    : wall ? new((byte)(106 + shade), 102, 91, 255)
                    : planter ? new(87, 67, 45, 255)
                    : path ? new((byte)(170 + shade), (byte)(149 + shade), 111, 255)
                    : new(54, (byte)(88 + shade), 61, 255);
            }
        }
        return image;
    }

    private static UiView BuildPlayerSavePreview(string screen, string? statePath, float textScale, string gameDirectory)
    {
        string directory = Path.Combine(Path.GetTempPath(), "Memoria.FF8-save-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            PlayerSaveStore store = new(Path.Combine(directory, "checkpoint.json"), Path.Combine(directory, "memoria"), _ => "Balamb Garden", directory);
            GameState state = statePath is null ? new GameState { Scene = SceneKind.Field, FieldId = 165, Playtime = new NativePlaytimeState(3723, 0, 0), ExamTimer = NativeExamTimerState.FromColdProcess() } : PlayerStateLoader.Load(statePath, gameDirectory);
            store.Save(1, new GameSession(state));
            if (screen is "player-save-quick-load" or "player-save-mixed")
            {
                for (int index = 0; index < 7; index++)
                {
                    store.Save(0, new GameSession(statePath is null ? state with { Playtime = new NativePlaytimeState((uint)(3723 + index * 60), 0, 0) } : state));
                }
            }
            PlayerSaveMenu menu = new(store);
            menu.Open(PlayerSaveMenuMode.Load);
            menu.SelectSlot(1);
            switch (screen)
            {
                case "player-save":
                    break;
                case "player-save-manual":
                    menu.Open(PlayerSaveMenuMode.Save);
                    break;
                case "player-save-quick-load":
                    menu.Open(PlayerSaveMenuMode.QuickLoad);
                    break;
                case "player-save-quick-save":
                    menu.Open(PlayerSaveMenuMode.QuickSave);
                    break;
                case "player-save-mixed":
                    store.Save(2, new GameSession(statePath is null ? state with { Playtime = new NativePlaytimeState(4200, 0, 0) } : state));
                    menu = new PlayerSaveMenu(store);
                    menu.Open(PlayerSaveMenuMode.Load);
                    break;
                case "player-save-original-i":
                    menu.SelectBank(1);
                    break;
                case "player-save-original-ii":
                    menu.SelectBank(2);
                    break;
                case "player-save-transfer":
                    menu.Update(new InputFrame(0, 0, false, false, false, false, CardChallenge: true), _ => { }, _ => { });
                    break;
                default:
                    throw new ArgumentException($"Unknown player save preview '{screen}'.");
            }
            KeyboardInput controls = new();
            return PlayerSaveView.Build(menu, $"{controls.BindingPrompt(ControlAction.Card)}: Transfer", $"{controls.BindingPrompt(ControlAction.MoveLeft)} / {controls.BindingPrompt(ControlAction.MoveRight)}: Bank    {controls.BindingPrompt(ControlAction.UiPageUp)} / {controls.BindingPrompt(ControlAction.UiPageDown)}: Page", textScale: textScale);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
