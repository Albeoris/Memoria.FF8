using Memoria.FF8.Ui;
using Memoria.FF8.GameUi;
using System.Diagnostics;

namespace Memoria.FF8;

/// <summary>One save browser for manual saving, loading, Continue and quick actions.</summary>
internal sealed partial class PlayerSaveView : UiElement
{
    internal static UiView ForHost(PlayerSaveMenu saveMenu, UiPreferences preferences, KeyboardInput keyboard, UiView? playerSaveView, ref string? playerSaveViewKey)
    {
        float scale = preferences.TextScale / 100f * preferences.UiFontSize / 24f;
        PlayerSaveView.ConfigureTextScale(saveMenu, scale);
        string key = string.Join("|", scale, preferences.UiFontFamily, preferences.MenuPresentation, saveMenu.Mode, saveMenu.Bank, saveMenu.Page, saveMenu.SelectedSlot, saveMenu.ConfirmOverwrite, saveMenu.TransferSource, saveMenu.Message, string.Join(";", saveMenu.VisibleEntries), keyboard.Profile.GetHashCode(), keyboard.ControllerPresentation, keyboard.LastInputDevice);
        if (playerSaveView is null || playerSaveViewKey != key)
        {
            string transfer = $"{keyboard.BindingPrompt(ControlAction.Card)}: Transfer";
            string navigation = $"{keyboard.BindingPrompt(ControlAction.MoveLeft)} / {keyboard.BindingPrompt(ControlAction.MoveRight)}: Bank    {keyboard.BindingPrompt(ControlAction.UiPageUp)} / {keyboard.BindingPrompt(ControlAction.UiPageDown)}: Page";
            playerSaveView = PlayerSaveView.Build(saveMenu, transfer, navigation, keyboard.BindingPrompt(ControlAction.Confirm), keyboard.BindingPrompt(ControlAction.Cancel), scale);
            playerSaveView.ViewportMode = preferences.MenuPresentation == MenuPresentation.Vector ? UiViewportMode.Expand : UiViewportMode.Fit;
            playerSaveViewKey = key;
        }
        return playerSaveView;
    }

    private const int SinglePortraitRowLimit = 4;
    private const float PortraitRowHeight = 40;
    private const float PortraitGap = 4;
    private const float BlockGap = 3;
    private const float ClassicSlotHeight = 122;
    private static readonly UiThickness PortraitMargin = new(4);
    private static readonly UiThickness MetadataMargin = new(35, 3, 8, 3);

    private readonly PlayerSaveMenu menu;
    private readonly float textScale;
    private readonly ClassicSaveSlotColors slotColors;
    private readonly Func<byte, uint, int, int?>? resolveLevel;
    private readonly Func<byte, string?>? resolveName;
    private bool UsesClassicSlots => menu.Layout == SaveLoadMenuLayout.ClassicSlots;
    private readonly UiGrid content;
    private readonly UiGrid information;
    private readonly UiGrid header;
    private readonly UiPanel help;
    private readonly UiLabel pageLabel;
    private readonly string navigationSuffix;
    private readonly UiGrid actions;
    private UiGrid blocks;

    private PlayerSaveView(PlayerSaveMenu menu, string transferHint, string navigationHint, string confirmHint, string cancelHint, float textScale, ClassicSaveSlotColors slotColors, Func<byte, uint, int, int?>? resolveLevel, Func<byte, string?>? resolveName)
    {
        this.menu = menu;
        this.textScale = textScale;
        this.slotColors = slotColors;
        this.resolveLevel = resolveLevel;
        this.resolveName = resolveName;
        navigationSuffix = menu.IsQuick || menu.IsCompletedMode ? "" : "    " + navigationHint;
        UiAnchorPanel root = new();
        content = new() { Anchors = new UiAnchors(0.02f, 0.02f, 0.98f, 0.98f), Gap = 5 };
        content.ColumnDefinitions.Add(UiGridLength.Star());
        content.RowDefinitions.Add(UiGridLength.Pixel(BankHeight(textScale)));
        content.RowDefinitions.Add(UiGridLength.Auto);
        content.RowDefinitions.Add(UiGridLength.Star());
        content.RowDefinitions.Add(UiGridLength.Pixel(ActionHeight(textScale)));
        UiGrid banks = BuildBanks(menu.Bank, menu.IsQuick || menu.IsCompletedMode, textScale, menu);
        foreach (UiButton tab in banks.Children.OfType<UiButton>())
        {
            int bank = tab.GridColumn;
            tab.Click = () => menu.SelectBank(bank);
        }
        content.Children.Add(banks);
        information = new UiGrid { GridRow = 1, Gap = 5 };
        information.ColumnDefinitions.Add(UiGridLength.Star());
        information.RowDefinitions.Add(UiGridLength.Auto);
        information.RowDefinitions.Add(UiGridLength.Auto);
        header = new() { Gap = 5 };
        header.RowDefinitions.Add(UiGridLength.Star());
        header.ColumnDefinitions.Add(UiGridLength.Star(menu.IsCompletedMode ? 1.8f : 3.7f));
        header.ColumnDefinitions.Add(UiGridLength.Star(menu.IsCompletedMode ? 3.2f : 1.3f));
        UiPanel info = new() { Caption = menu.SystemText("save.view.info", "INFO."), CaptionFontSize = UiTheme.DefaultCaptionFontSize * textScale, CaptionHeight = 13 * textScale, Padding = new UiThickness(8, 0) };
        pageLabel = new UiLabel { Text = menu.FormatSystemText("save.view.page", "Page {0} / {1}", menu.Page + 1, menu.PageCount) + navigationSuffix, FontSize = 16 * textScale, TextFlow = UiTextFlow.SingleLine, VerticalTextAlignment = UiAlignment.Center };
        info.Children.Add(pageLabel);
        header.Children.Add(info);
        UiPanel title = new() { GridColumn = 1, Padding = new UiThickness(8, 0) };
        title.Children.Add(new UiLabel { Text = menu.ViewTitle, FontSize = (menu.Mode == PlayerSaveMenuMode.SaveCompleted ? 20 : 25) * textScale, TextFlow = UiTextFlow.SingleLine, VerticalTextAlignment = UiAlignment.Center });
        header.Children.Add(title);
        information.Children.Add(header);
        string instruction = menu.IsTransferring ? menu.ConfirmOverwrite ? menu.SystemText("save.view.confirm-transfer-overwrite", "Confirm transfer overwrite") : menu.SystemText("save.view.choose-destination-block", "Choose destination block") : menu.ConfirmOverwrite ? menu.SystemText("save.view.confirm-overwrite", "Confirm overwrite") : menu.IsSaving ? menu.SystemText("save.view.choose-block-to-save", "Choose block to save") : menu.SystemText("save.view.choose-block-to-load", "Choose block to load");
        transferHint = menu.IsCompletedMode ? "" : transferHint;
        string detail = menu.TransferSource is int source ? $"{menu.SlotLabel(source)}  →  {menu.SlotLabel(menu.SelectedSlot)}" : menu.ConfirmOverwrite ? menu.SystemText("save.view.confirm-again-to-overwrite-the-selected-save", "Confirm again to overwrite the selected save.") : menu.IsQuick ? menu.IsSaving ? menu.SystemText("save.view.create-a-new-quick-save", "Create a new quick save.") : menu.SystemText("save.view.choose-a-quick-save-to-load", "Choose a quick save or autosave to load.") : menu.FormatSystemText("save.view.navigation", "{0}    {1}: Select    {2}: Back", transferHint, confirmHint, cancelHint);
        if (menu.IsFf9 && menu.Bank > 0 && (menu.IsSaving || menu.IsTransferring) && !menu.ConfirmOverwrite)
        {
            detail = "Native FFIX saves restart the map. Use a Memoria slot to keep exact script progress and visiting characters.";
        }
        if (menu.IsFf7 && menu.Bank > 0 && (menu.IsSaving || menu.IsTransferring))
        {
            detail = "Native FFVII saves resume from the game save point. Keep a Memoria slot to retain exact scripts, world return and appearance mappings.";
        }
        if (menu.Message is string message)
        {
            detail = message;
        }
        help = new() { GridRow = 1, Caption = menu.SystemText("save.view.help", "HELP"), CaptionFontSize = UiTheme.DefaultCaptionFontSize * textScale, CaptionHeight = 13 * textScale, Padding = new UiThickness(8, 0) };
        help.Children.Add(new UiLabel { Text = instruction + "\n" + detail, FontSize = 18 * textScale, TextFlow = UiTextFlow.SingleLine, VerticalTextAlignment = UiAlignment.Center });
        information.Children.Add(help);
        content.Children.Add(information);
        blocks = CreateVisibleBlocks();
        content.Children.Add(blocks);
        actions = new() { GridRow = 3, Columns = menu.IsQuick || menu.IsCompletedMode ? 4 : 5, Rows = 1, Gap = 5 };
        actions.Children.Add(new UiButton { Id = "save-confirm", GridColumn = 0, Text = menu.ConfirmOverwrite ? menu.SystemText("save.view.overwrite", "Overwrite") : menu.IsTransferring ? menu.SystemText("save.view.copy-here", "Copy here") : menu.IsSaving ? menu.SystemText("save.view.save", "Save") : menu.SystemText("save.view.load", "Load"), FontSize = 18 * textScale, Enabled = menu.Entries.Count > 0 && (menu.IsTransferring || menu.IsSaving || menu.Entries[menu.Selection].CanLoad), Click = menu.RequestConfirm, PointerSize = 0 });
        if (!menu.IsQuick && !menu.IsCompletedMode)
        {
            actions.Children.Add(new UiButton { Id = "save-transfer", GridColumn = 1, Text = menu.IsTransferring ? menu.SystemText("save.view.cancel-copy", "Cancel copy") : menu.Bank == 0 ? menu.SystemText("save.view.copy-to-original", "Copy to original") : menu.SystemText("save.view.copy-to-memoria", "Copy to Memoria"), FontSize = 16 * textScale, Enabled = menu.IsTransferring || menu.CanTransfer, Click = menu.IsTransferring ? menu.CancelTransfer : menu.RequestTransfer, PointerSize = 0 });
        }
        int pageColumn = menu.IsQuick || menu.IsCompletedMode ? 1 : 2;
        actions.Children.Add(new UiButton { Id = "save-previous", GridColumn = pageColumn, Text = menu.SystemText("save.view.previous", "Previous"), FontSize = 18 * textScale, Enabled = menu.Page > 0, Click = () => menu.RequestPage(-1), PointerSize = 0 });
        actions.Children.Add(new UiButton { Id = "save-next", GridColumn = pageColumn + 1, Text = menu.SystemText("save.view.next", "Next"), FontSize = 18 * textScale, Enabled = menu.Page + 1 < menu.PageCount, Click = () => menu.RequestPage(1), PointerSize = 0 });
        actions.Children.Add(new UiButton { Id = "save-back", GridColumn = pageColumn + 2, Text = menu.SystemText("save.view.back", "Back"), FontSize = 18 * textScale, Click = menu.RequestCancel, PointerSize = 0 });
        content.Children.Add(actions);
        root.Children.Add(content);
        Children.Add(root);
    }

    public override void Draw(IUiCanvas canvas, UiTheme theme)
    {
        double seconds = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        UpdateCompletedColors(this, LearnedAbilityHighlight.Color(seconds));
        base.Draw(canvas, theme);
    }

    private static void UpdateCompletedColors(UiElement parent, UiColor color)
    {
        foreach (UiElement child in parent.Children)
        {
            if (child is UiLabel { Id: "completed-save-text" } label)
            {
                label.Color = color;
            }
            UpdateCompletedColors(child, color);
        }
    }

    public override void Arrange(UiRect bounds)
    {
        float width = bounds.Width * 0.96f;
        float height = bounds.Height * 0.96f;
        bool twoPortraitRows = menu.LargestPortraitCount > SinglePortraitRowLimit;
        float blockHeight = ClassicSlotHeight * Math.Clamp(textScale, 1, 1.33f);
        if (!UsesClassicSlots)
        {
            float textHeight = twoPortraitRows ? EstimatedSlotTextHeight(textScale) : blocks.Children.OfType<UiButton>().Select(button => button.Children[0].Measure(new UiSize(width, height)).Height).DefaultIfEmpty(EstimatedSlotTextHeight(textScale)).Max();
            blockHeight = RequiredSlotHeight(textHeight, twoPortraitRows);
        }
        float controlsHeight = BankHeight(textScale) + ActionHeight(textScale) + content.Gap * 3;
        UiSize available = new(width, height);
        float stackedHeight = header.Measure(available).Height + help.Measure(available).Height + information.Gap;
        bool compact = height - controlsHeight - stackedHeight < blockHeight;
        information.ColumnDefinitions.Clear();
        information.RowDefinitions.Clear();
        information.ColumnDefinitions.Add(UiGridLength.Star());
        information.RowDefinitions.Add(UiGridLength.Auto);
        header.GridColumn = 0;
        header.GridRow = 0;
        help.GridColumn = compact ? 1 : 0;
        help.GridRow = compact ? 0 : 1;
        if (compact)
        {
            information.ColumnDefinitions.Add(UiGridLength.Star());
        }
        else
        {
            information.RowDefinitions.Add(UiGridLength.Auto);
        }
        float informationHeight = information.Measure(available).Height;
        float remaining = Math.Max(0, height - controlsHeight - informationHeight);
        int capacity = SlotCapacity(remaining, blockHeight, UsesClassicSlots);
        if (capacity != menu.PageCapacity)
        {
            menu.SetPageCapacity(capacity);
            UiGrid replacement = CreateVisibleBlocks();
            // Keep the selected button instance so measurement-driven pagination preserves focus.
            for (int index = 0; index < replacement.Children.Count; index++)
            {
                UiElement next = replacement.Children[index];
                UiElement? existing = blocks.Children.FirstOrDefault(child => child.Id == next.Id);
                if (existing is not null)
                {
                    existing.GridRow = next.GridRow;
                    replacement.Children[index] = existing;
                }
            }
            int position = content.Children.IndexOf(blocks);
            content.Children[position] = replacement;
            blocks = replacement;
        }
        pageLabel.Text = menu.FormatSystemText("save.view.page", "Page {0} / {1}", menu.Page + 1, menu.PageCount) + navigationSuffix;
        foreach (UiButton action in actions.Children.OfType<UiButton>())
        {
            if (action.Id == "save-previous")
            {
                action.Enabled = menu.Page > 0;
            }
            else if (action.Id == "save-next")
            {
                action.Enabled = menu.Page + 1 < menu.PageCount;
            }
        }
        base.Arrange(bounds);
    }

    private UiGrid CreateVisibleBlocks()
    {
        UiGrid result = UsesClassicSlots ? BuildClassicBlocks() : BuildBlocks(menu.VisibleEntries, !menu.IsSaving && !menu.IsTransferring, textScale, menu.PageCapacity);
        result.GridRow = 2;
        foreach (UiButton block in result.Children.OfType<UiButton>())
        {
            int slot = int.Parse(block.Id![10..], System.Globalization.CultureInfo.InvariantCulture);
            block.Click = () => menu.SelectSlot(slot);
        }
        return result;
    }

    private UiGrid BuildClassicBlocks()
    {
        UiGrid result = new() { Columns = 1, Rows = menu.PageCapacity, Gap = BlockGap };
        IReadOnlyList<PlayerSaveEntry> entries = menu.VisibleEntries;
        for (int index = 0; index < entries.Count; index++)
        {
            PlayerSaveEntry entry = entries[index];
            UiButton block = new() { GridRow = index, Id = $"save-slot-{entry.Slot}", DrawBackground = false, SuppressSelection = true, PointerSize = 20 };
            UiElement card = ClassicPlayerSaveView.BuildBlock(menu, entry, textScale, slotColors, resolveLevel, resolveName);
            card.Margin = new UiThickness(24, 0, 0, 0);
            block.Children.Add(card);
            result.Children.Add(block);
        }
        return result;
    }

    private static float BankHeight(float scale) => Math.Max(72, 36 * scale);
    private static float HeaderHeight(float scale) => Math.Max(40, 37 * scale);
    private static float HelpHeight(float scale) => Math.Max(70, 46 * scale);
    private static float ActionHeight(float scale) => Math.Max(34, 27 * scale);
    private static float EstimatedSlotTextHeight(float scale) => 60 * scale;

    private static int SlotCapacity(float available, float blockHeight, bool classicSlots) => Math.Clamp((int)((available + BlockGap) / (blockHeight + BlockGap)), 1, classicSlots ? PlayerSaveMenu.ClassicBlocksPerPage : PlayerSaveMenu.EntriesPerPage);

    private static float RequiredSlotHeight(float textHeight, bool twoPortraitRows)
    {
        float portraitHeight = twoPortraitRows ? 2 * PortraitRowHeight + PortraitGap + PortraitMargin.Vertical : 0;
        return Math.Max(textHeight, portraitHeight) + MetadataMargin.Vertical;
    }

    internal static void ConfigureTextScale(PlayerSaveMenu menu, float textScale)
    {
        if (!float.IsFinite(textScale) || textScale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(textScale));
        }
        bool twoPortraitRows = menu.LargestPortraitCount > SinglePortraitRowLimit;
        if (menu.ConfiguredSlotLayout == (textScale, twoPortraitRows))
        {
            return;
        }
        menu.ConfiguredSlotLayout = (textScale, twoPortraitRows);
        float available = 672 * 0.96f - BankHeight(textScale) - HeaderHeight(textScale) - HelpHeight(textScale) - ActionHeight(textScale) - 20;
        bool classicSlots = menu.Layout == SaveLoadMenuLayout.ClassicSlots;
        float blockHeight = classicSlots ? ClassicSlotHeight * Math.Clamp(textScale, 1, 1.33f) : RequiredSlotHeight(EstimatedSlotTextHeight(textScale), twoPortraitRows);
        int capacity = SlotCapacity(available - BlockGap, blockHeight, classicSlots);
        menu.SetPageCapacity(capacity);
    }

    internal static IEnumerable<UiButton> FindButtons(UiElement parent)
    {
        foreach (UiElement child in parent.Children)
        {
            if (child is UiButton button)
            {
                yield return button;
            }
            foreach (UiButton descendant in FindButtons(child))
            {
                yield return descendant;
            }
        }
    }

    internal static UiView Build(PlayerSaveMenu menu, string transferHint, string navigationHint, string? confirmHint = null, string? cancelHint = null, float textScale = 1, ClassicSaveSlotColors? slotColors = null, Func<byte, uint, int, int?>? resolveLevel = null, Func<byte, string?>? resolveName = null)
    {
        ConfigureTextScale(menu, textScale);
        UiView view = new(new PlayerSaveView(menu, transferHint, navigationHint, confirmHint ?? new KeyboardInput().BindingPrompt(ControlAction.Confirm), cancelHint ?? new KeyboardInput().BindingPrompt(ControlAction.Cancel), textScale, slotColors ?? ClassicSaveSlotColors.Default, resolveLevel, resolveName)) { DesignWidth = 960, DesignHeight = 672 };
        view.Resize(960, 672);
        foreach (UiButton bank in FindButtons(view.Root).Where(button => button.Id?.StartsWith("save-bank-", StringComparison.Ordinal) == true))
        {
            Action? selectBank = bank.Click;
            bank.Click = () =>
            {
                selectBank?.Invoke();
                FocusSelectedBlock(view, menu);
            };
        }
        FocusSelectedBlock(view, menu);
        return view;
    }

    private static void FocusSelectedBlock(UiView view, PlayerSaveMenu menu)
    {
        UiButton? selected = FindButtons(view.Root).FirstOrDefault(button => button.Id == "save-slot-" + menu.SelectedSlot);
        if (selected is not null)
        {
            view.Focus(selected);
        }
    }

    internal static UiGrid BuildBlocks(IReadOnlyList<PlayerSaveEntry> entries, bool loading, float textScale = 1, int pageCapacity = PlayerSaveMenu.EntriesPerPage)
    {
        UiGrid blocks = new() { Columns = 1, Rows = Math.Max(pageCapacity, entries.Count), Gap = BlockGap };
        for (int index = 0; index < entries.Count; index++)
        {
            PlayerSaveEntry entry = entries[index];
            UiButton block = new() { GridRow = index, Id = "save-slot-" + entry.Slot, HighlightSelection = false, PointerSize = 20 };
            UiGrid metadata = new() { Margin = MetadataMargin, VerticalAlignment = UiAlignment.Center, Gap = 0 };
            metadata.RowDefinitions.Add(UiGridLength.Auto);
            metadata.RowDefinitions.Add(UiGridLength.Auto);
            metadata.ColumnDefinitions.Add(UiGridLength.Star(2.1f));
            metadata.ColumnDefinitions.Add(UiGridLength.Star());
            metadata.ColumnDefinitions.Add(UiGridLength.Pixel(204));
            UiThickness columnGap = new(0, 0, 6 * textScale, 0);
            metadata.Children.Add(new UiLabel { Id = entry.IsCompletedGame ? "completed-save-text" : null, Text = entry.Label, FontSize = 20 * textScale, Margin = columnGap, TextFlow = UiTextFlow.SingleLine, VerticalTextAlignment = UiAlignment.Center, Muted = loading && !entry.CanLoad });
            metadata.Children.Add(new UiLabel { GridRow = 1, Text = entry.Details, FontSize = 20 * textScale, Margin = columnGap, TextFlow = UiTextFlow.SingleLine, VerticalTextAlignment = UiAlignment.Center, Muted = loading && !entry.CanLoad });
            metadata.Children.Add(new UiLabel { GridColumn = 1, Text = entry.CanLoad || entry.PlayTime.HasValue ? entry.PlayTimeText : "", FontSize = 20 * textScale, Margin = columnGap, TextFlow = UiTextFlow.SingleLine, VerticalTextAlignment = UiAlignment.Center });
            metadata.Children.Add(new UiLabel { GridRow = 1, GridColumn = 1, Text = entry.SavedAtText, FontSize = 16 * textScale, Margin = columnGap, TextFlow = UiTextFlow.SingleLine, VerticalTextAlignment = UiAlignment.Center });
            UiGrid portraits = new() { GridColumn = 2, GridRowSpan = 2, Margin = PortraitMargin, Gap = PortraitGap };
            int portraitCount = entry.PartyPortraits.Count;
            int columns = portraitCount <= SinglePortraitRowLimit ? portraitCount : (portraitCount + 1) / 2;
            int thumbnailWidth = portraitCount <= 3 ? 62 : portraitCount == SinglePortraitRowLimit ? 46 : (196 - 4 * (columns - 1)) / columns;
            if (portraitCount > SinglePortraitRowLimit)
            {
                portraits.RowDefinitions.Add(UiGridLength.Pixel(PortraitRowHeight));
                portraits.RowDefinitions.Add(UiGridLength.Pixel(PortraitRowHeight));
            }
            else
            {
                portraits.RowDefinitions.Add(UiGridLength.Star());
            }
            for (int column = 0; column < columns; column++)
            {
                portraits.ColumnDefinitions.Add(UiGridLength.Pixel(thumbnailWidth));
            }
            for (int member = 0; member < portraitCount; member++)
            {
                portraits.Children.Add(new UiImage { GridRow = member / columns, GridColumn = member % columns, Source = UiImageSource.SavedPortrait(entry.PartyPortraits[member]) });
            }
            metadata.Children.Add(portraits);
            block.Children.Add(metadata);
            blocks.Children.Add(block);
        }
        return blocks;
    }
}
