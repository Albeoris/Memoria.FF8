using System.Collections.Concurrent;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed class CrossoverMappingMenu : IDisposable
{
    private static readonly string[] StoryNames = CrossoverCharacterCatalog.StoryNames;
    private static readonly string[] AppearanceNames = CrossoverCharacterCatalog.AppearanceNames;
    private static int nextPortrait = int.MinValue;
    private readonly Texture2D[] storyPortraits;
    private readonly Texture2D[] appearancePortraits;
    private readonly SystemTextRenderer text;
    private readonly MonoGameUiCanvas canvas;
    private readonly Func<UiTheme> theme;
    private readonly Func<float> textScale;
    private readonly Func<string, string, string> localize;
    private readonly UiImageSource[] storyImages;
    private readonly UiImageSource[] appearanceImages;
    private readonly SessionGame destinationGame;
    private readonly bool embedded;
    private readonly NativeCharacterVital[]? combatRecords;
    private readonly bool extendedRosterEnabled;
    private readonly Ff7Installation installation;
    private readonly string ff8Directory;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim coverageGate = new(1, 1);
    private readonly HashSet<int> requestedReports = [];
    private readonly ConcurrentDictionary<(int Story, int Appearance), CharacterCompatibility> reports = new();
    private CharacterAppearanceMapping[] mappings;
    private MouseState previousMouse;
    private int selection;
    private int selectedStory;
    private bool choosingAppearance;
    private bool showingMissing;
    private UiView? view;
    private UiScrollPanel? scroll;
    private UiScrollPanel? inspectorScroll;
    private float mappingOffset;
    private float reviewOffset;
    private CharacterCompatibility? displayedReport;
    private int displayedCoverageCount;
    private float displayedScale;
    private bool disposed;
    private string? notice;

    public CrossoverMappingMenu(GraphicsDevice device, Ff7Installation installation, string ff8Directory, IEnumerable<CharacterAppearanceMapping> mappings, KeyboardState keys, MouseState mouse, SystemTextRenderer text, MonoGameUiCanvas canvas, Func<UiTheme> theme, SessionGame destinationGame, NativeCharacterVital[]? combatRecords, bool extendedRosterEnabled, Func<float>? textScale = null, Func<string, string, string>? localize = null, bool embedded = false)
    {
        NativeMenuArtwork artwork = NativeMenuArtwork.Load(ff8Directory);
        storyPortraits = Enumerable.Range(0, StoryNames.Length).Select(id => Texture(device, installation.GetMenuPortrait(id))).ToArray();
        appearancePortraits = Enumerable.Range(0, AppearanceNames.Length).Select(id => Texture(device, artwork.GetCharacterPortrait(id))).ToArray();
        this.text = text;
        this.canvas = canvas;
        this.theme = theme;
        this.textScale = textScale ?? (() => 1);
        this.localize = localize ?? ((_, fallback) => fallback);
        storyImages = storyPortraits.Select(BorrowPortrait).ToArray();
        appearanceImages = appearancePortraits.Select(BorrowPortrait).ToArray();
        this.destinationGame = destinationGame;
        this.embedded = embedded;
        this.combatRecords = combatRecords;
        this.extendedRosterEnabled = extendedRosterEnabled;
        this.installation = installation;
        this.ff8Directory = ff8Directory;
        this.mappings = CharacterMappingAssociations.Normalize(mappings);
        previousMouse = mouse;
    }

    public event Action<CharacterAppearanceMapping[]>? Confirmed;
    public event Action? Cancelled;

    private UiImageSource BorrowPortrait(Texture2D portrait)
    {
        int id = Interlocked.Increment(ref nextPortrait);
        canvas.SetBorrowedHostImage(id, portrait);
        return new(UiImageKind.HostArtwork, id);
    }

    private string MappingText(string key, string fallback) => localize("world-map-ui." + key, fallback);
    private string MappingFormat(string key, string fallback, params object?[] parts) => SystemTextCatalog.Format(MappingText(key, fallback), fallback, parts);
    private string StoryName(int id) => MappingText("story." + id, StoryNames[id]);
    private string AppearanceName(int id) => localize("new-game-plus.character." + id, AppearanceNames[id]);

    private int EntryCount => choosingAppearance ? AppearanceNames.Length : StoryNames.Length + 2;

    public void SetNotice(string value)
    {
        notice = value;
        view = null;
    }

    public void Apply(MenuInput input)
    {
        if (disposed)
        {
            return;
        }
        if (view?.Root.Children[0] is UiSettingsWorkspace { CompactInspector: true, InspectorOpen: true } inspector)
        {
            if (input is MenuInput.Cancel or MenuInput.Confirm or MenuInput.Alternate or MenuInput.Tab)
            {
                inspector.InspectorOpen = false;
                view.InvalidateLayout();
            }
            else if (input is MenuInput.Up or MenuInput.Down or MenuInput.PageUp or MenuInput.PageDown)
            {
                inspectorScroll?.ScrollBy((input is MenuInput.Up or MenuInput.PageUp ? -1 : 1) * 64 * displayedScale);
            }
            return;
        }
        if (input == MenuInput.Tab && view?.Root.Children[0] is UiSettingsWorkspace { CompactInspector: true } compact)
        {
            compact.InspectorOpen = true;
            view.InvalidateLayout();
            return;
        }
        if (showingMissing)
        {
            if (input is MenuInput.Cancel or MenuInput.Alternate or MenuInput.Confirm)
            {
                showingMissing = false;
                view = null;
            }
            else if (input is MenuInput.Down or MenuInput.Right or MenuInput.PageDown or MenuInput.Up or MenuInput.Left or MenuInput.PageUp)
            {
                bool reverse = input is MenuInput.Up or MenuInput.Left or MenuInput.PageUp;
                if (scroll is { } review)
                {
                    review.ScrollBy((reverse ? -1 : 1) * (input is MenuInput.PageUp or MenuInput.PageDown ? review.Bounds.Height * 0.8f : 64 * displayedScale));
                }
            }
            return;
        }
        view = null;
        int count = EntryCount;
        switch (input)
        {
            case MenuInput.Up:
                selection = Math.Max(0, selection - 3);
                break;
            case MenuInput.Down:
                selection = Math.Min(count - 1, selection + 3);
                break;
            case MenuInput.Left:
                selection = (selection + count - 1) % count;
                break;
            case MenuInput.Right:
            case MenuInput.Tab:
                selection = (selection + 1) % count;
                break;
            case MenuInput.Confirm:
                Activate(selection);
                break;
            case MenuInput.Cancel:
                if (choosingAppearance)
                {
                    choosingAppearance = false;
                    selection = selectedStory;
                }
                else
                {
                    Cancelled?.Invoke();
                }
                break;
            case MenuInput.Alternate:
                if (choosingAppearance)
                {
                    showingMissing = true;
                    reviewOffset = 0;
                }
                else if (selection < StoryNames.Length)
                {
                    mappings = mappings.Where(mapping => mapping.StoryCharacter != selection).ToArray();
                    notice = MappingFormat("native-notice", "{0} uses native appearance.", StoryName(selection));
                }
                break;
            case MenuInput.PageUp:
            case MenuInput.PageDown:
                if (choosingAppearance)
                {
                    showingMissing = true;
                    reviewOffset = 0;
                }
                break;
        }
    }

    public void Update(InputFrame input, MouseState mouse, Rectangle viewport, bool detailsRequested = false)
    {
        if (detailsRequested && viewport.Width > 0 && viewport.Height > 0)
        {
            GetView(viewport);
            Apply(MenuInput.Tab);
        }
        if (input.MenuVertical < 0)
        {
            Apply(MenuInput.Up);
        }
        if (input.MenuVertical > 0)
        {
            Apply(MenuInput.Down);
        }
        if (input.MenuHorizontal < 0)
        {
            Apply(MenuInput.Left);
        }
        if (input.MenuHorizontal > 0)
        {
            Apply(MenuInput.Right);
        }
        if (input.MenuPage != 0)
        {
            Apply(input.MenuPage < 0 ? MenuInput.PageUp : MenuInput.PageDown);
        }
        if (input.CardChallenge)
        {
            Apply(MenuInput.Alternate);
        }
        if (input.Confirm)
        {
            Apply(MenuInput.Confirm);
        }
        if (input.Cancel)
        {
            Apply(MenuInput.Cancel);
        }
        bool clicked = mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released;
        if (!disposed && viewport.Width > 0 && viewport.Height > 0)
        {
            UiView current = GetView(viewport);
            float x = mouse.X - viewport.X;
            float y = mouse.Y - viewport.Y;
            if (clicked)
            {
                current.Pointer(x, y, true);
            }
            current.Pointer(x, y, false);
            int wheel = mouse.ScrollWheelValue - previousMouse.ScrollWheelValue;
            if (wheel != 0 && !disposed && current.Root.Children[0] is UiSettingsWorkspace layout)
            {
                (float designX, float designY) = current.ToDesignPoint(x, y);
                UiScrollPanel? target = layout.CompactInspector && layout.InspectorOpen || inspectorScroll?.Bounds.Contains(designX, designY) == true ? inspectorScroll : scroll;
                target?.ScrollBy(-wheel / 120f * 66 * displayedScale);
            }
        }
        previousMouse = mouse;
    }

    private void Activate(int selected)
    {
        view = null;
        if (choosingAppearance)
        {
            if (AppearanceUnavailableReason(selected) is not null)
            {
                return;
            }
            mappings = CharacterMappingAssociations.Assign(mappings, selectedStory, selected);
            choosingAppearance = false;
            selection = selectedStory;
            notice = MappingFormat("assigned", "{0} → {1}.", StoryName(selectedStory), AppearanceName(selected));
        }
        else if (selected == StoryNames.Length)
        {
            if (destinationGame == SessionGame.Ff7)
            {
                foreach (CharacterAppearanceMapping mapping in mappings)
                {
                    if (AppearanceUnavailableReason(mapping.AppearanceCharacter) is not null)
                    {
                        selection = mapping.StoryCharacter;
                        notice = MappingFormat("mapping-unavailable", "{0} is unavailable in this save. Change or clear the association.", AppearanceName(mapping.AppearanceCharacter));
                        return;
                    }
                }
            }
            Confirmed?.Invoke(mappings.ToArray());
        }
        else if (selected >= StoryNames.Length)
        {
            Cancelled?.Invoke();
        }
        else if ((uint)selected < StoryNames.Length)
        {
            selectedStory = selected;
            choosingAppearance = true;
            selection = mappings.SingleOrDefault(mapping => mapping.StoryCharacter == selected)?.AppearanceCharacter ?? 0;
            notice = null;
            RequestCoverage(selectedStory);
        }
    }

    private string? AppearanceUnavailableReason(int appearance)
    {
        if (destinationGame == SessionGame.Ff8)
        {
            return NativeCharacterVitals.IsExtendedRosterCharacter(appearance) && !extendedRosterEnabled ? MappingText("extended-roster", "Enable the extended FFVIII roster to map this character.") : null;
        }
        if (combatRecords is null)
        {
            return MappingText("no-roster", "The suspended FFVIII roster is unavailable.");
        }
        return CrossoverFf8BattleKit.SavedRecordUnavailableReason(combatRecords, extendedRosterEnabled, appearance, out _) switch
        {
            "Enable the extended FFVIII roster to map this character." => MappingText("extended-roster", "Enable the extended FFVIII roster to map this character."),
            "Mixed combat requires the selected FFVIII character's exact saved HP." => MappingText("exact-hp", "Mixed combat requires the selected FFVIII character's exact saved HP."),
            string supplied => supplied,
            _ => null
        };
    }

    private void RequestCoverage(int story)
    {
        if (!requestedReports.Add(story))
        {
            return;
        }
        CancellationToken cancellation = lifetime.Token;
        _ = Task.Run(async () =>
        {
            bool entered = false;
            try
            {
                await coverageGate.WaitAsync(cancellation);
                entered = true;
                using GameAssets assets = new(ff8Directory);
                CrossoverCharacterCatalog catalog = new(installation, assets, cancellation);
                for (int appearance = 0; appearance < AppearanceNames.Length; appearance++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    reports[(story, appearance)] = catalog.GetCompatibility(story, appearance);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException)
            {
                for (int appearance = 0; appearance < AppearanceNames.Length; appearance++)
                {
                    reports.TryAdd((story, appearance), new(0, 0, [new("Catalog", exception.Message)]));
                }
            }
            finally
            {
                if (entered)
                {
                    coverageGate.Release();
                }
            }
        }, cancellation);
    }

    public void Draw(SpriteBatch batch, Rectangle viewport, string fontFamily)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0)
        {
            return;
        }
        text.FontFamily = fontFamily;
        text.BeginFrame();
        batch.Begin(samplerState: SamplerState.PointClamp);
        GetView(viewport).Draw(canvas, theme());
        batch.End();
    }

    private UiView GetView(Rectangle viewport)
    {
        float scale = textScale();
        CharacterCompatibility? report = choosingAppearance ? reports.GetValueOrDefault((selectedStory, selection)) : null;
        if (view is null || displayedScale != scale || report != displayedReport || displayedCoverageCount != reports.Count)
        {
            displayedScale = scale;
            displayedReport = report;
            displayedCoverageCount = reports.Count;
            UiView next = showingMissing ? BuildReview(scale, report) : BuildMapping(scale);
            next.Resize(viewport.Width, viewport.Height);
            scroll!.Offset = showingMissing ? reviewOffset : mappingOffset;
            if (!showingMissing)
            {
                UiGrid rows = (UiGrid)scroll.Children[0];
                next.Focus(rows.Children[selection]);
            }
            view = next;
        }
        else
        {
            view.Resize(viewport.Width, viewport.Height);
        }
        return view;
    }

    private UiView BuildMapping(float scale)
    {
        string destination = destinationGame == SessionGame.Ff7 ? "FFVII" : "FFVIII";
        string title = choosingAppearance ? MappingFormat("appearance-title", "Appearance for {0}", StoryName(selectedStory)) : MappingFormat("switch-title", "World switch: {0}", destination);
        UiGrid cards = new() { Gap = 8 };
        for (int column = 0; column < 3; column++)
        {
            cards.ColumnDefinitions.Add(UiGridLength.Star());
        }
        for (int index = 0; index < EntryCount; index++)
        {
            int id = index;
            int row = index / 3;
            if (row >= cards.RowDefinitions.Count)
            {
                cards.RowDefinitions.Add(UiGridLength.Auto);
            }

            string? detail = null;
            UiImageSource? portrait = null;
            UiImageSource? mapped = null;
            bool available = true;
            string label;
            if (choosingAppearance)
            {
                label = AppearanceName(index);
                portrait = appearanceImages[index];
                CharacterAppearanceMapping? association = mappings.SingleOrDefault(mapping => mapping.AppearanceCharacter == id);
                if (association is not null)
                {
                    mapped = storyImages[association.StoryCharacter];
                }
                available = AppearanceUnavailableReason(index) is null;
                detail = !available ? MappingText("unavailable", "Unavailable") : reports.TryGetValue((selectedStory, index), out CharacterCompatibility? coverage)
                    ? MappingFormat("short-coverage", "{0:0.#}% · {1}/{2}", coverage.Percentage, coverage.SupportedClips, coverage.TotalClips) : MappingText("checking", "Checking…");
            }
            else if (index < StoryNames.Length)
            {
                label = StoryName(index);
                portrait = storyImages[index];
                CharacterAppearanceMapping? association = mappings.SingleOrDefault(mapping => mapping.StoryCharacter == id);
                if (association is not null)
                {
                    mapped = appearanceImages[association.AppearanceCharacter];
                    detail = AppearanceName(association.AppearanceCharacter);
                }
            }
            else
            {
                label = index != StoryNames.Length ? MappingText("cancel", "Cancel")
                    : embedded ? localize("language.apply", "Apply") : MappingFormat("continue", "Continue in {0}", destination);
            }

            cards.Children.Add(CreateTile(label, detail, portrait, mapped, available, scale, () =>
            {
                selection = id;
                Activate(id);
            }, row, index % 3));
        }

        string help = choosingAppearance ? MappingText("coverage-help", "Coverage counts readable field body clips that can execute. Accessories keep their local pose.")
            : destinationGame == SessionGame.Ff7 && mappings.Length > 0 ? MappingText("mixed-combat", "Mapped FFVIII characters use their saved equipment and junctions in battle.")
            : MappingText("association-help", "Associations affect FFVII appearance. FFVIII keeps its native characters.");
        UiStack details = Stack();
        details.Children.Add(Text(choosingAppearance ? AppearanceName(selection) : selection < StoryNames.Length ? StoryName(selection) : title, 23 * scale));
        details.Children.Add(Text(choosingAppearance ? AppearanceUnavailableReason(selection) ?? notice ?? help : notice ?? help, 17 * scale));
        if (choosingAppearance)
        {
            details.Children.Add(Text(MappingText("coverage-controls", "Use Page or Alternate to review missing animations."), 16 * scale));
        }
        else
        {
            details.Children.Add(Text(MappingText("mapping-controls", "Confirm selects. Alternate clears the selected association."), 16 * scale));
        }

        UiGrid footer = Footer();
        if (choosingAppearance)
        {
            footer.Children.Add(Command(MappingText("review", "Review coverage"), scale, () => Apply(MenuInput.Alternate), 0));
        }
        else if (selection < StoryNames.Length && mappings.Any(mapping => mapping.StoryCharacter == selection))
        {
            footer.Children.Add(Command(MappingText("clear", "Clear association"), scale, () => Apply(MenuInput.Alternate), 0));
        }
        footer.Children.Add(Command(MappingText("cancel", "Cancel"), scale, () => Apply(MenuInput.Cancel), 1));
        return CreateView(title, cards, details, footer, scale);
    }

    private UiView BuildReview(float scale, CharacterCompatibility? report)
    {
        string title = MappingFormat("review-title", "{0} → {1}: Animation coverage", StoryName(selectedStory), AppearanceName(selection));
        UiStack rows = Stack();
        if (report is null)
        {
            rows.Children.Add(Text(MappingText("checking-review", "Checking original field clips…"), 18 * scale));
        }
        else
        {
            rows.Children.Add(Text(MappingFormat("coverage", "{0:0.#}% ({1}/{2} native field body clips). Unreadable field members excluded: {3}.", report.Percentage, report.SupportedClips, report.TotalClips, report.ExcludedSources.Count), 19 * scale));
            if (report.Missing.Count == 0)
            {
                rows.Children.Add(Text(MappingText("no-missing", "No missing native integer clip samples in the named field catalog."), 18 * scale));
            }
            foreach (CharacterAnimationGap gap in report.Missing.Concat(report.ExcludedSources))
            {
                rows.Children.Add(Text(DescribeCoverageGap(gap, localize), 16 * scale));
            }
        }
        UiStack details = Stack();
        details.Children.Add(Text(MappingText("coverage-not-art", "Field body clip coverage measures execution. It does not certify the artistic result. Accessories keep their local pose."), 16 * scale));
        details.Children.Add(Text(MappingText("coverage-limits", "Partial part masks need unambiguous face owners. Color effects are unsupported."), 16 * scale));
        details.Children.Add(Text(MappingText("retained", "Native waits, actor anchors, progress and inventory stay with their own games."), 16 * scale));
        UiGrid footer = Footer();
        footer.Children.Add(Command(MappingText("review-scroll", "Page or direction controls scroll the review"), scale, () => Apply(MenuInput.PageDown), 0));
        footer.Children.Add(Command(MappingText("back", "Back"), scale, () => Apply(MenuInput.Cancel), 1));
        return CreateView(title, rows, details, footer, scale);
    }

    internal static string DescribeCoverageGap(CharacterAnimationGap gap, Func<string, string, string> localize)
    {
        if (gap.UndiscoveredStoryCharacter is int story)
        {
            string character = localize("world-map-ui.story." + story, StoryNames[story]);
            return character + "\n" + localize("world-map-ui.unknown-coverage", gap.Reason);
        }
        return gap.Resource + "\n" + gap.Reason;
    }

    private UiView CreateView(string title, UiElement content, UiElement details, UiElement footer, float scale)
    {
        var header = new UiGrid { Gap = 8 };
        header.RowDefinitions.Add(UiGridLength.Auto);
        header.ColumnDefinitions.Add(UiGridLength.Star());
        header.ColumnDefinitions.Add(UiGridLength.Auto);
        header.Children.Add(Panel(Text(title, 24 * scale)));
        var info = Command(MappingText("details", "Details"), scale, () =>
        {
            if (view?.Root.Children[0] is UiSettingsWorkspace workspace)
            {
                workspace.InspectorOpen = true;
                view.InvalidateLayout();
            }
        }, 1);
        header.Children.Add(info);
        var closeDetails = Command(MappingText("back", "Back"), scale, () =>
        {
            if (view?.Root.Children[0] is UiSettingsWorkspace workspace)
            {
                workspace.InspectorOpen = false;
                view.InvalidateLayout();
            }
        }, 0);
        details.Children.Insert(0, closeDetails);

        scroll = new UiScrollPanel { Id = "mapping-scroll", MeasureContent = true, Focusable = false };
        scroll.Children.Add(content);
        if (showingMissing)
        {
            scroll.OffsetChanged = offset => reviewOffset = offset;
        }
        else
        {
            scroll.OffsetChanged = offset => mappingOffset = offset;
        }
        inspectorScroll = new UiScrollPanel { MeasureContent = true, Focusable = false };
        inspectorScroll.Children.Add(details);
        var root = new UiPanel { CaptionHeight = 0, Padding = new UiThickness(16) };
        root.Children.Add(new UiSettingsWorkspace
        {
            Header = header,
            Navigation = new UiElement { Visible = false },
            Content = Panel(scroll),
            Inspector = Panel(inspectorScroll),
            Footer = Panel(footer),
            TextScale = scale,
            CompactLayoutChanged = (_, compact) => { info.Visible = compact; closeDetails.Visible = compact; }
        });
        return new UiView(root) { DesignWidth = 1280, DesignHeight = 720, ViewportMode = UiViewportMode.Expand };
    }

    internal static UiElement CreateTile(string label, string? detail, UiImageSource? portrait, UiImageSource? mapped, bool available, float scale, Action select, int row, int column)
    {
        var tile = new MappingTile(select) { GridRow = row, GridColumn = column };
        var layout = new UiGrid { Gap = 8, Padding = new UiThickness(8) };
        layout.RowDefinitions.Add(UiGridLength.Auto);
        layout.ColumnDefinitions.Add(UiGridLength.Auto);
        layout.ColumnDefinitions.Add(UiGridLength.Star());
        if (portrait is { } source)
        {
            float portraitSize = 48 * Math.Min(scale, 1.65f);
            var portraits = new UiAnchorPanel { Width = 1.35f * portraitSize, Height = 1.2f * portraitSize };
            portraits.Children.Add(new UiImage { Source = source, Anchors = new UiAnchors(0, 0, 0.74f, 0.83f) });
            if (mapped is { } overlay)
            {
                portraits.Children.Add(new UiImage { Source = overlay, Anchors = new UiAnchors(0.26f, 0.17f, 1, 1) });
            }
            layout.Children.Add(portraits);
        }
        UiStack labels = Stack();
        labels.GridColumn = 1;
        UiLabel name = Text(label, 18 * scale);
        name.Muted = !available;
        labels.Children.Add(name);
        if (!string.IsNullOrEmpty(detail))
        {
            labels.Children.Add(Text(detail, 14 * scale));
        }
        layout.Children.Add(labels);
        tile.Children.Add(layout);
        return tile;
    }

    private sealed class MappingTile : UiElement
    {
        private readonly Action select;

        public MappingTile(Action select)
        {
            this.select = select;
            Focusable = true;
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Panel(canvas, Bounds);
            if (IsFocused)
            {
                theme.Selection(canvas, Bounds.Inset(3));
            }
        }

        public override void Pointer(float x, float y)
        {
            if (Bounds.Contains(x, y))
            {
                select();
            }
        }
    }

    private static UiStack Stack() => new() { Gap = 6, UseMeasuredSizes = true };
    private static UiLabel Text(string content, float fontSize) => new() { Text = content, FontSize = fontSize, TextFlow = UiTextFlow.Wrap };

    private static UiGrid Footer()
    {
        UiGrid result = new() { Gap = 8 };
        result.RowDefinitions.Add(UiGridLength.Auto);
        result.ColumnDefinitions.Add(UiGridLength.Star());
        result.ColumnDefinitions.Add(UiGridLength.Auto);
        return result;
    }

    private static UiButton Command(string label, float scale, Action run, int column) => new() { Text = label, FontSize = 16 * scale, TextFlow = UiTextFlow.Wrap, GridColumn = column, Click = run };

    private static UiPanel Panel(UiElement content)
    {
        var panel = new UiPanel { Padding = new UiThickness(8), CaptionHeight = 0 };
        panel.Children.Add(content);
        return panel;
    }

    private static Texture2D Texture(GraphicsDevice device, PixelImage image)
    {
        Texture2D result = new(device, image.Width, image.Height);
        result.SetData(image.Pixels.Select(pixel => new Color(pixel.R, pixel.G, pixel.B, pixel.A)).ToArray());
        return result;
    }

    private static Rectangle FitPortrait(Texture2D portrait, Rectangle bounds)
    {
        Memoria.FF8.Runtime.PixelBounds fit = Memoria.FF8.Runtime.ViewportLayout.Fit(portrait.Width, portrait.Height, bounds.Width, bounds.Height);
        return new Rectangle(bounds.X + fit.X, bounds.Y + fit.Y, fit.Width, fit.Height);
    }

    private static Texture2D Texture(GraphicsDevice device, Ff7MenuPortrait image)
    {
        Color[] colors = new Color[image.Width * image.Height];
        for (int index = 0; index < colors.Length; index++)
        {
            uint pixel = image.Pixels.Span[index];
            colors[index] = new Color((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel, (byte)(pixel >> 24));
        }
        Texture2D result = new(device, image.Width, image.Height);
        result.SetData(colors);
        return result;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        lifetime.Cancel();
        foreach (UiImageSource portrait in storyImages.Concat(appearanceImages))
        {
            canvas.SetBorrowedHostImage(portrait.Id, null);
        }
        foreach (Texture2D portrait in storyPortraits.Concat(appearancePortraits))
        {
            portrait.Dispose();
        }
    }
}
