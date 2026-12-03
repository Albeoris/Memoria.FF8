# Retained UI framework

`Memoria.FF8.Ui` is a renderer-independent .NET 10 library for panels, lists, buttons, labels, settings, images and progress displays. It has no MonoGame or installed-game dependency. The application connects it through an `IUiCanvas` adapter and builds live menus in `GameUi/MenuController`.

Templates declare layout. `Bounds` is the output of layout and has a protected setter; templates do not assign element positions. Pixel track sizes and preferred width/height describe dimensions. Use weighted grids, spans, normalized anchors, margins and alignment to place content.

The detailed element contract and control properties are in the [UI library README](../../src/Memoria.FF8.Ui/README.md). The [Debug Room guide](../players/debug-room.md) describes previewing screens, and the [control API](../reference/control-api.md) describes automation.

## Layout and drawing

`IUiCanvas.AlignedText` places text at the start, center or end of a rectangle using the active canvas's glyph measurements. Center/end alignment requires `MeasureText`; text and measurement use the same font size and available width.

Create a root container, add its children, construct `UiView` and call `Resize`. Set `DesignWidth` and `DesignHeight` to establish the layout reference. The default `UiViewportMode.Fit` letterboxes that rectangle. `UiViewportMode.Expand` uses the same uniform scale and makes the remaining viewport area available to layout. Drawing, clipping and pointer coordinates use the same mapping. Without a design size, layout fills the viewport. `InvalidateLayout()` requests arrangement after changes to children, sizing or track definitions. Repeated resize calls with unchanged dimensions reuse layout.

`UiGrid` supports `Auto`, `Pixel(size)` and `Star(weight)` tracks. Assign `GridRow`, `GridColumn`, row/column spans and alignment on children. With no explicit track definitions or placements, `Columns` supplies equal tracks and children flow by row. Use a grid for unequal rows. `UiAnchorPanel` supplies parent-relative edges through `UiAnchors`. `UiPanel` fills its content rectangle, and `UiStack` divides available space equally among visible children.

Draw with `UiView.Draw(canvas, theme)`. `IUiCanvas.PushClip` intersects the current clip and `PopClip` restores it. All rectangles and text use one coordinate space. Font selection and actual text measurement belong to the adapter. Children draw in order and hit-test in reverse order. Ancestor visibility, enabled state and clipping also constrain input.

For compact labels and help text, the application and raster preview adapters can animate overflowing text within its bounds. `UiTextOverflow` measures through the adapter and retains animation across rebuilt views. Call the adapter's `BeginFrame(TimeSpan)` once per presented frame. The text pauses for 1.5 seconds at the beginning, moves at 1.5 font sizes per second, pauses for 2 seconds at the end, then repeats. Changing text, font, bounds or visibility restarts the cycle. The original rectangle and ancestor clips remain in effect.

Use a user-controlled vertical scroll area for descriptions, release notes and errors. Measure the wrapped text at the available width and active font size, allow for the scrollbar when scrolling is needed, and keep paragraph breaks intact.

```csharp
UiGrid root = new() { Gap = 8, Padding = 12 };
root.ColumnDefinitions.Add(UiGridLength.Star(3));
root.ColumnDefinitions.Add(UiGridLength.Star());
root.RowDefinitions.Add(UiGridLength.Star());

UiPanel party = new() { Caption = "Party", Padding = 8 };
party.Children.Add(new UiList { Items = new List<string> { "Squall", "Quistis" } });
root.Children.Add(party);
root.Children.Add(new UiButton { GridColumn = 1, Text = "Status", Height = 40, VerticalAlignment = UiAlignment.End });

UiView view = new(root);
view.Resize(viewportWidth, viewportHeight);
```

## Focus and input

`UiView.Key(UiKey)` routes input to the focused control, then handles unconsumed arrows and Tab as focus navigation. Confirm activates a button, confirms a list row or changes a toggle; Cancel invokes the view callback. `Focus(element)` accepts a visible, enabled control in the tree. Focus transitions notify `FocusChanged`; removing or disabling the focused element recovers focus on the next draw or input.

`Pointer(x, y, pressed)` activates on a press edge. Feed release events too. Lists select and confirm the clicked row, buttons activate, toggles change and sliders select the nearest step. Setting a value or selection programmatically is silent; user input invokes callbacks. Keep physical pointer coordinates at the view boundary so letterbox conversion is shared with drawing.

The application supports keyboard, controller and mouse menus. Gameplay bindings are configurable, so use the player's current Controls screen for assignments. The UI host drains closing input before returning to gameplay and pauses/resumes movie output with menu ownership.

## Registering a menu

Register a `MenuScreenDefinition` with a stable ID, title/help, optional entries/details callbacks, layout and optional `BuildContent`. `MainCommand = true` adds it to the main menu. Registered screens are available to the Menu gallery. `BuildContent` receives a panel filling its allocated parent; add a layout container to it.

```csharp
controller.Register(new MenuScreenDefinition
{
    Id = "mod-options",
    Title = "Mod options",
    Help = "Configure the mod.",
    MainCommand = true,
    BuildContent = (_, root) =>
    {
        UiGrid grid = new() { Columns = 1, Gap = 12 };
        grid.RowDefinitions.Add(UiGridLength.Auto);
        grid.RowDefinitions.Add(UiGridLength.Star());
        grid.Children.Add(new UiLabel { Text = "Mod options", FontSize = 24 });
        grid.Children.Add(new UiButton { GridRow = 1, Text = "Apply", Click = ApplyModOptions });
        root.Children.Add(grid);
    }
});
```

The host provides live `MenuData` and an action handler to `MenuController`. Live data is cached while the menu is open and refreshed after supported host actions. `MenuData` carries character/GF/item/magic/card/recipe/save collections, settings, optional currency/time/rank, availability information and `SupportedActions`. Unknown numeric values remain nullable; empty banks do not receive demonstration entries. `MenuAction` carries `Kind`, `SubjectId`, `TargetId` and `Value`. Only an exact `Kind` or `Kind:SubjectId` key in `SupportedActions` authorizes backend dispatch. Unavailable operations must explain their boundary and leave game state intact. Demonstration screens use isolated sample data; they do not establish support for a live game operation. A live handler must submit a transaction to its existing engine owner and preserve capture/restore behavior.

Host preferences such as UI scale and audio volume are separate from game-owned state. Save/Load delegates to the existing [player save flow](../players/saves.md); menus must not create an alternative persistence or replay mechanism.

## Verification

Run `dotnet run --project tests/Memoria.FF8.Ui.Tests` from the product root for headless layout, clipping, focus and control checks. App-level tests cover live menu behavior, input routing and host integration. For desktop dashboards, check density at 1280×720 and use of space in larger windows. Also check narrow windows, enlarged text, and keyboard, controller and pointer navigation. A demonstration preview proves layout only. Use a current standalone save for a live gameplay operation. See [building and testing](building-and-testing.md) for the supported test entry points.


## Swappable presentation

`MenuController` owns data, actions, selected identities and navigation history. `IMenuPresentation` owns `Compose`, design dimensions, root padding, `ViewportMode` and `CreateTheme`; assign `MenuController.PresentationProvider` to supply a presentation, or use `Presentation` to select the built-in Vector and Classic providers. Replacing the provider invalidates only the retained view. It does not open a screen, execute an action or rewrite a gameplay snapshot.

The player sees **Vector** and **Custom**. Vector is the installation default, including when loading preferences written before presentation selection existed. The existing Classic presentation value selects Custom and resolves to Graphite when the preferences lack a preset. F7 switches the mode. Settings → Interface & Language → Interface style → Custom opens the in-game editor. User presets have stable IDs and retain a copy of the complete style. Live edits use a separately persisted working copy. Enabled packages can also contribute selectable presets.

Most menu pages use a 960×672 reference, Vector's main menu uses 960×540, and magazines use 960×720. Junction and the mod library use 1280×720 dashboard references in both presentations. Junction uses a continuous scroll layout in smaller windows and with enlarged text. The mod library shows the list and inspector together when they fit and lets players switch between them in narrower layouts.

Vector uses `UiViewportMode.Expand`. Full anchors and weighted grids let wider windows add horizontal room and taller windows add vertical room. The presentation supplies a safe inset of 26 design pixels by default and 16 on the Junction dashboard. Drawing, clipping and pointer hit testing share the same transform. Classic and custom providers default to `Fit` and individual screens can select `Expand`.

The Vector design uses these procedural elements:

| Element | Drawing and composition |
| --- | --- |
| Window edge | Thin silver top/left edges, softer bottom/right edges. |
| Panel material | Vertical navy gradient with alpha 182–202, multiplied by requested panel opacity. The live scene remains behind the menu. |
| Selected row | Blue gradient, narrow red leading strip and fine upper highlight. |
| Tabs | Red underline; Junction keeps the active underline while selecting an attribute or spell. |
| Separators | Low-alpha horizontal rules in tables, command lists and readouts; brighter header/footer rules. |
| HP | Clamped current/max ratio, dark track, cyan gradient, bright upper edge and endpoint. Missing values produce an empty track. |
| Typography | Georgia by default, pale foreground and blue secondary labels. Each skin remembers its own UI font override, including an explicit Arial choice in Vector. The UI font setting reports the effective current-skin font. `UiFontCanvas` measures and draws with matching fonts. |
| Header | Small spaced MENU label, large title, subtitle, geometric crest and vertical separator. |
| Main menu | Three active-party cards, reserve grid, full-height right command column with play time/rank/currency, location and input hints below. Reserve space expands for additional characters. |
| Junction | Character face and bounded portrait navigation, with one acquired-GF portrait row and persistent owner faces; four persistent columns for commands/passives, stats, effect bindings and complete effect percentages; measured magic name/stock columns with whole-column scrolling and a single Actions hint at the lower right. GF hover previews capabilities; foreign transfers use a centered confirmation. Shared UiView spatial navigation chooses directional neighbours; picker scopes constrain focus and pointer input. UiColumnPicker owns its column flow through the common container navigation hook. Card/detail opens secondary Actions. Stable semantic controls share previews and validated atomic edits across both themes; tutorials use the same dashboard. |
| Ornament | Low-opacity geometric feather strokes on tall panels. |
| Input hints | Current keyboard/controller bindings and fixed F7 shortcut. |

`UiTheme` provides virtual `Panel`, `Caption`, `Pointer`, `Selection`, `RowSeparator`, `NumericSlider` and `Progress` hooks. `CaptionContentHeight` declares interior caption/divider space; `UiView` binds it before measuring and arranging all `UiPanel` instances, including save and gameplay windows. Directly drawn HUD panels use the same metric. Its default implementation remains Classic; `VectorUiTheme` overrides the material and selection grammar. Optional `FontFamily` preserves explicit per-element font overrides. Renderer adapters implement family-aware measurement and alignment/flow text overloads; the scaled canvas forwards these in design coordinates. Original artwork remains supplied by the existing resource provider. The presentation contains no background illustrations or replacement portraits.

Preview either presentation with `--menu-preview --ui vector` or `--ui classic`; pass `--resolution` to compare identical output sizes. A preview does not advance gameplay.


Paginated lists first check whether every row fits in the full content rectangle. Wrapped row text and fitted image gutters use a consistent width for this decision. Reserve an index only when the list needs multiple pages.

Junction tabs share one scaled font size before and after entering a section. Vector keeps its red accent and the original hand pointer. Save windows measure INFO/HELP and metadata together; when stacked information would hide the last complete save row, INFO/HELP share a band instead. Battle command/target panes reserve caption space, move upward when enlarged text needs more height, and keep ally targets clear of the party vitals column.
