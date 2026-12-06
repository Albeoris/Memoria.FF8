using System.Globalization;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal static class ClassicPlayerSaveView
{
    internal const int DesignWidth = 960;
    internal const int DesignHeight = 720;
    private const float BlockLeft = 60;
    private const float BlockTop = 192;
    private const float BlockWidth = 840;
    private const float BlockHeight = 158;
    private const float CursorWidth = 54;
    private const float CursorHeight = 35;

    internal static UiView Build(PlayerSaveMenu menu, float textScale, float? loadProgress = null, Func<byte, uint, int, int?>? resolveLevel = null, Func<byte, string?>? resolveName = null, ClassicSaveSlotColors? slotColors = null)
    {
        UiAnchorPanel root = new() { Id = "classic-save" };
        bool folders = menu.ClassicStage == ClassicSaveStage.Folders && !loadProgress.HasValue;
        UiAnchorPanel info = Panel(root, "classic-save-info", 60, 42, 610, 66, menu.SystemText("save.view.info", "INFO."), textScale, overlayCaption: true);
        string infoText = menu.TransferSource is int source ? $"{menu.SlotLabel(source)}  →  {menu.SlotLabel(menu.SelectedSlot)}" : folders ? menu.SystemText("save.classic.folders", "Save folders") : menu.IsQuick || menu.IsCompletedMode ? menu.FormatSystemText("save.view.page", "Page {0} / {1}", menu.Page + 1, menu.PageCount) : menu.BankLabel(menu.Bank);
        AddLabel(info, infoText, 62, 0, 532, 66, 28, textScale);
        UiAnchorPanel title = Panel(root, "classic-save-title", 675, 42, 225, 66, null, textScale);
        AddLabel(title, menu.ViewTitle, 14, 0, 196, 66, menu.IsCompletedMode ? 22 : 29, textScale, wrap: menu.IsCompletedMode);
        UiAnchorPanel help = Panel(root, "classic-save-help", 75, 112, 810, 76, menu.SystemText("save.view.help", "HELP"), textScale, overlayCaption: true);
        AddLabel(help, HelpText(menu, loadProgress), 22, 0, 766, 76, 27, textScale, wrap: true);

        UiRect? cursor = null;
        if (loadProgress is float progress)
        {
            AddProgress(root, menu, progress, textScale);
        }
        else if (folders)
        {
            cursor = AddFolders(root, menu, textScale);
            AddFooter(root, menu, textScale, blocks: false);
        }
        else if (menu.ClassicStage == ClassicSaveStage.Checking)
        {
            if (menu.ClassicCheckFrame >= 2)
            {
                AddProgress(root, menu, (menu.ClassicCheckFrame - 2f) / (PlayerSaveMenu.ClassicCheckFrames - 3), textScale);
            }
        }
        else if (menu.ClassicWriting)
        {
            AddProgress(root, menu, menu.ClassicWriteProgress, textScale);
        }
        else
        {
            cursor = AddBlocks(root, menu, textScale, resolveLevel, resolveName, slotColors ?? ClassicSaveSlotColors.Default);
            if (menu.ConfirmOverwrite)
            {
                cursor = AddOverwrite(root, menu, textScale);
            }
            else if (menu.ClassicSavedFrame > 0)
            {
                AddSaved(root, menu, textScale);
            }
            AddFooter(root, menu, textScale, blocks: true);
        }
        if (cursor is UiRect pointer)
        {
            Add(root, new Cursor(), pointer.X, pointer.Y, pointer.Width, pointer.Height);
        }
        if (!loadProgress.HasValue && menu.ClassicFadeFrame < PlayerSaveMenu.ClassicFadeFrames)
        {
            root.Children.Add(new Fade(menu.ClassicBrowserDarkness));
        }
        UiView view = new(root) { DesignWidth = DesignWidth, DesignHeight = DesignHeight };
        view.Resize(DesignWidth, DesignHeight);
        return view;
    }

    private static string HelpText(PlayerSaveMenu menu, float? loadProgress)
    {
        if (loadProgress.HasValue)
        {
            return menu.SystemText("save.operation.loading", "Loading game…");
        }
        if (menu.ClassicWriting)
        {
            return menu.SystemText("save.classic.writing", "Writing save…");
        }
        if (menu.Message is { } message && !menu.ConfirmOverwrite)
        {
            return message;
        }
        return menu.ClassicStage switch
        {
            ClassicSaveStage.Folders => menu.SystemText("save.classic.choose-folder", "Choose a save folder."),
            ClassicSaveStage.Checking => menu.SystemText("save.classic.checking", "Checking save folder…"),
            _ when menu.IsTransferring => menu.SystemText("save.view.choose-destination-block", "Choose destination block"),
            _ when menu.IsSaving => menu.SystemText("save.view.choose-block-to-save", "Choose block to save"),
            _ => menu.SystemText("save.view.choose-block-to-load", "Choose block to load")
        };
    }

    private static UiRect AddFolders(UiAnchorPanel root, PlayerSaveMenu menu, float textScale)
    {
        const float top = 210;
        const float step = 142;
        for (int bank = 0; bank < PlayerSaveStore.BankCount; bank++)
        {
            int selectedBank = bank;
            float y = top + bank * step;
            UiAnchorPanel card = new() { Id = $"classic-save-folder-card-{bank}" };
            Add(root, card, 318, y, 312, 126);
            UiAnchorPanel body = Panel(card, null, 10, 25, 300, 100, null, textScale, 312, 126);
            AddLabel(body, menu.FormatSystemText("save.bank.slots", "{0} slots", menu.BankSize(bank)), 16, 29, 268, 57, 26, textScale);
            UiAnchorPanel tab = Panel(card, null, 0, 0, 185, 61, null, textScale, 312, 126);
            AddLabel(tab, menu.BankLabel(bank), 12, 0, 162, 61, 25, textScale);
            Add(card, Hit($"save-bank-{bank}", () => menu.ChooseClassicFolder(selectedBank), menu.ClassicInputReady), 0, 0, 312, 126, 312, 126);
        }
        return new UiRect(270, top + menu.ClassicBankSelection * step + 78, CursorWidth, CursorHeight);
    }

    private static UiRect? AddBlocks(UiAnchorPanel root, PlayerSaveMenu menu, float textScale, Func<byte, uint, int, int?>? resolveLevel, Func<byte, string?>? resolveName, ClassicSaveSlotColors slotColors)
    {
        float offset = 0;
        if (menu.ClassicPageMoving)
        {
            int frame = Math.Min(PlayerSaveMenu.ClassicPageFrames, menu.ClassicPageFrame + 1);
            int scroll = (int)(384 * (MathF.Pow(.9f, frame * 2 - 1) - MathF.Pow(.9f, 64)));
            offset = 2.5f * scroll * menu.ClassicPageDirection;
            AddPage(root, menu, menu.ClassicOutgoingPage, offset - DesignWidth * menu.ClassicPageDirection, false, textScale, resolveLevel, resolveName, slotColors);
        }
        AddPage(root, menu, menu.VisibleEntries, offset, menu.ClassicCanPage && !menu.ClassicPageMoving, textScale, resolveLevel, resolveName, slotColors);
        if (menu.PageCount > 1 && !menu.ConfirmOverwrite)
        {
            if (menu.Page > 0)
            {
                Add(root, Action("save-previous", "‹", () => menu.RequestPage(-1), menu.ClassicCanPage, 32, textScale, background: false), 36, 393, 25, 42);
            }
            if (menu.Page + 1 < menu.PageCount)
            {
                Add(root, Action("save-next", "›", () => menu.RequestPage(1), menu.ClassicCanPage, 32, textScale, background: false), 899, 393, 25, 42);
            }
        }
        return menu.Entries.Count == 0 ? null : new UiRect(20, BlockTop + 19 + menu.Selection % menu.PageCapacity * BlockHeight, CursorWidth, CursorHeight);
    }

    private static void AddPage(UiAnchorPanel root, PlayerSaveMenu menu, IReadOnlyList<PlayerSaveEntry> entries, float offset, bool interactive, float textScale, Func<byte, uint, int, int?>? resolveLevel, Func<byte, string?>? resolveName, ClassicSaveSlotColors slotColors)
    {
        for (int row = 0; row < entries.Count; row++)
        {
            PlayerSaveEntry entry = entries[row];
            UiElement block = BuildBlock(menu, entry, textScale, slotColors, resolveLevel, resolveName);
            float left = BlockLeft + offset;
            float top = BlockTop + row * BlockHeight;
            Add(root, block, left, top, BlockWidth, BlockHeight);
            if (interactive)
            {
                Add(root, Hit($"save-slot-{entry.Slot}", () => menu.SelectClassicBlock(entry.Slot), true), left, top, BlockWidth, BlockHeight);
            }
        }
    }

    internal static UiElement BuildBlock(PlayerSaveMenu menu, PlayerSaveEntry entry, float textScale, ClassicSaveSlotColors slotColors, Func<byte, uint, int, int?>? resolveLevel, Func<byte, string?>? resolveName)
    {
        UiAnchorPanel content = new() { Width = BlockWidth, Height = BlockHeight };
        string? windowColor = slotColors.ColorFor(entry.Slot);
        bool hasCaption = menu.IsCompletedMode || windowColor is not null;
        string title = hasCaption ? entry.Label : menu.ClassicBlockNumber(entry.Slot);
        AddLabel(content, title, 8, 0, hasCaption ? 304 : 60, 39, 28, textScale);
        if (!entry.CanLoad && entry.PartyPortraits.Count == 0)
        {
            AddLabel(content, entry.Details, 59, 40, 750, 77, 29, textScale, wrap: true);
        }
        else
        {
            AddPortraits(content, entry, hasCaption);
            AddSaveDetails(content, menu, entry, textScale, resolveLevel, resolveName);
        }
        return new SaveBlock(content, windowColor) { Id = $"classic-save-block-{entry.Slot}" };
    }

    private static void AddPortraits(UiAnchorPanel block, PlayerSaveEntry entry, bool hasCaption)
    {
        int count = entry.PartyPortraits.Count;
        int rows = count > 4 ? 2 : 1;
        int columns = Math.Max(1, (count + rows - 1) / rows);
        float width = Math.Min(83, 257f / columns);
        float top = hasCaption ? 42 : 7;
        float height = (152 - top) / rows;
        for (int index = 0; index < count; index++)
        {
            UiImage portrait = new() { Source = new UiImageSource(UiImageKind.CharacterPortrait, entry.PartyPortraits[index]) };
            Add(block, portrait, 55 + index % columns * width, top + index / columns * height, width, height, BlockWidth, BlockHeight);
        }
    }

    private static void AddSaveDetails(UiAnchorPanel block, PlayerSaveMenu menu, PlayerSaveEntry entry, float textScale, Func<byte, uint, int, int?>? resolveLevel, Func<byte, string?>? resolveName)
    {
        SaveBlockPreview? preview = entry.ClassicPreview;
        string? name = preview?.Name;
        int? level = preview?.Level;
        if (entry.PartyPortraits.FirstOrDefault(-1) is >= 0 and <= 10 and var identity)
        {
            name ??= resolveName?.Invoke((byte)identity) ?? GameNames.DefaultName(GameNames.CharacterSubject(identity));
            if (preview is { Experience: uint experience } && level is null)
            {
                level = resolveLevel?.Invoke((byte)identity, experience, preview.MaximumLevel);
            }
        }
        AddLabel(block, name ?? "", 339, 4, 289, 43, 26, textScale);
        if (level is int shownLevel)
        {
            AddLabel(block, menu.FormatSystemText("ui.buildmain.label.lv", "Lv {0}", shownLevel), 339, 46, 128, 45, 22, textScale);
        }
        if (preview?.Disc is byte disc)
        {
            AddLabel(block, menu.FormatSystemText("save.classic.disc", "Disc {0}", disc), 472, 46, 163, 45, 22, textScale);
        }
        if (entry.PlayTime is { } playTime)
        {
            string time = FormattableString.Invariant($"{(long)playTime.TotalHours}:{playTime.Minutes:00}");
            AddLabel(block, menu.FormatSystemText("save.classic.playtime", "Play {0}", time), 632, 4, 194, 43, 23, textScale, alignment: UiAlignment.End);
        }
        if (preview?.Gil is uint gil)
        {
            AddLabel(block, menu.FormatSystemText("save.classic.gil", "{0} G", gil.ToString(CultureInfo.CurrentCulture)), 633, 46, 193, 45, 22, textScale, alignment: UiAlignment.End);
        }
        UiAnchorPanel location = Panel(block, null, 320, 96, 520, 62, null, textScale, BlockWidth, BlockHeight);
        AddLabel(location, entry.Details, 15, 0, 490, 62, 27, textScale);
    }

    private static UiRect AddOverwrite(UiAnchorPanel root, PlayerSaveMenu menu, float textScale)
    {
        UiAnchorPanel prompt = Panel(root, "classic-save-overwrite", 293, 276, 374, 168, menu.SystemText("save.classic.notice", "Notice"), textScale);
        AddLabel(prompt, menu.SystemText("save.classic.overwrite", "Overwrite this block?"), 20, 2, 334, 48, 23, textScale, wrap: true);
        Add(prompt, Action("save-overwrite-yes", menu.SystemText("ui.executehardcoreconfirmation.entry.label.yes", "Yes"), () => menu.ChooseClassicOverwrite(true), menu.ClassicInputReady, 23, textScale, background: false), 159, 46, 159, 41, 374, 149);
        Add(prompt, Action("save-overwrite-no", menu.SystemText("ui.executehardcoreconfirmation.entry.label.no", "No"), () => menu.ChooseClassicOverwrite(false), menu.ClassicInputReady, 23, textScale, background: false), 159, 87, 159, 41, 374, 149);
        return new UiRect(390, menu.ClassicOverwriteYes ? 354 : 395, CursorWidth, CursorHeight);
    }

    private static void AddSaved(UiAnchorPanel root, PlayerSaveMenu menu, float textScale)
    {
        UiAnchorPanel saved = Panel(root, "classic-save-saved", 383, 229 + menu.Selection % menu.PageCapacity * BlockHeight, 194, 82, menu.SystemText("save.view.info", "INFO."), textScale);
        AddLabel(saved, menu.SystemText("save.classic.saved", "Save complete"), 14, 0, 166, 56, 24, textScale, alignment: UiAlignment.Center);
    }

    private static void AddProgress(UiAnchorPanel root, PlayerSaveMenu menu, float progress, float textScale)
    {
        UiAnchorPanel panel = Panel(root, "classic-save-progress", 261, 324, 438, 72, menu.SystemText("save.view.info", "INFO."), textScale);
        Add(panel, new Progress(Math.Clamp(progress, 0, 1)), 16, 9, 406, 23, 438, 48);
    }

    private static void AddFooter(UiAnchorPanel root, PlayerSaveMenu menu, float textScale, bool blocks)
    {
        Add(root, Action("save-back", menu.SystemText("save.view.back", "Back"), menu.RequestCancel, true, 17, textScale), 60, 680, 145, 33);
        if (!blocks || menu.ConfirmOverwrite)
        {
            if (menu.Mode == PlayerSaveMenuMode.Load && menu.ClassicStage == ClassicSaveStage.Folders)
            {
                Add(root, Action("save-quick-load", menu.SystemText("save.view.quick-load", "Quick Load"), menu.OpenClassicQuickLoad, menu.ClassicInputReady, 17, textScale), 752, 680, 148, 33);
            }
            return;
        }
        if (menu.IsTransferring && menu.Bank != 0)
        {
            int other = menu.Bank == 1 ? 2 : 1;
            Add(root, Action("save-other-bank", menu.BankLabel(other), () => menu.SelectBank(other), menu.ClassicCanPage && !menu.ClassicPageMoving, 17, textScale), 212, 680, 165, 33);
        }
        if (!menu.IsQuick && !menu.IsCompletedMode)
        {
            string text = menu.IsTransferring ? menu.SystemText("save.view.cancel-copy", "Cancel copy") : menu.Bank == 0 ? menu.SystemText("save.view.copy-to-original", "Copy to original") : menu.SystemText("save.view.copy-to-memoria", "Copy to Memoria");
            Add(root, Action("save-transfer", text, menu.IsTransferring ? menu.CancelTransfer : menu.RequestTransfer, menu.ClassicCanPage && !menu.ClassicPageMoving && (menu.IsTransferring || menu.CanTransfer), 17, textScale), 524, 680, 216, 33);
        }
        bool canConfirm = menu.Entries.Count > 0 && (menu.IsSaving || menu.IsTransferring || menu.Entries[menu.Selection].CanLoad);
        string confirm = menu.IsTransferring ? menu.SystemText("save.view.copy-here", "Copy here") : menu.IsSaving ? menu.SystemText("save.view.save", "Save") : menu.SystemText("save.view.load", "Load");
        Add(root, Action("save-confirm", confirm, menu.RequestConfirm, menu.ClassicCanPage && !menu.ClassicPageMoving && canConfirm, 18, textScale), 752, 680, 148, 33);
    }

    private static UiAnchorPanel Panel(UiAnchorPanel parent, string? id, float x, float y, float width, float height, string? caption, float textScale, float parentWidth = DesignWidth, float parentHeight = DesignHeight, bool overlayCaption = false)
    {
        UiPanel panel = new() { Id = id, Caption = caption, CaptionFontSize = 15 * Math.Min(textScale, 1.33f), CaptionHeight = 19, OverlayCaption = overlayCaption, Padding = 0 };
        UiAnchorPanel content = new();
        panel.Children.Add(content);
        Add(parent, panel, x, y, width, height, parentWidth, parentHeight);
        content.Width = width;
        content.Height = height - (caption is null || overlayCaption ? 0 : 19);
        return content;
    }

    private static void AddLabel(UiAnchorPanel parent, string value, float x, float y, float width, float height, float font, float textScale, bool wrap = false, UiAlignment alignment = UiAlignment.Start)
    {
        float size = font * Math.Min(textScale, 1.33f);
        UiElement label = alignment == UiAlignment.Start
            ? new UiLabel { Text = value, FontSize = size, TextFlow = wrap ? UiTextFlow.Wrap : UiTextFlow.SingleLine, VerticalTextAlignment = UiAlignment.Center }
            : new AlignedLabel(value, size, alignment);
        Add(parent, label, x, y, width, height, parent.Width!.Value, parent.Height!.Value);
    }

    private static UiButton Hit(string id, Action click, bool enabled) => Action(id, "", click, enabled, 1, 1, background: false);

    private static UiButton Action(string id, string text, Action click, bool enabled, float font, float scale, bool background = true)
    {
        return new() { Id = id, Text = text, Click = click, Enabled = enabled, DrawBackground = background, SuppressSelection = true, PointerSize = 0, TextInset = background ? 10 : 0, FontSize = font * Math.Min(scale, 1.33f) };
    }

    private static void Add(UiAnchorPanel parent, UiElement element, float x, float y, float width, float height, float parentWidth = DesignWidth, float parentHeight = DesignHeight)
    {
        element.Anchors = new UiAnchors(x / parentWidth, y / parentHeight, (x + width) / parentWidth, (y + height) / parentHeight);
        parent.Children.Add(element);
    }

    private sealed class SaveBlock : UiElement
    {
        private readonly UiAnchorPanel content;
        private readonly string? windowColor;
        private UiTheme? baseTheme;
        private UiTheme? slotTheme;

        internal SaveBlock(UiAnchorPanel content, string? windowColor)
        {
            this.content = content;
            this.windowColor = windowColor;
            Children.Add(content);
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            content.Arrange(bounds);
        }

        public override void Draw(IUiCanvas canvas, UiTheme theme)
        {
            if (windowColor is not null && !ReferenceEquals(baseTheme, theme))
            {
                baseTheme = theme;
                slotTheme = theme.WithWindowColor(windowColor);
            }
            base.Draw(canvas, slotTheme ?? theme);
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Panel(canvas, Bounds);
        }
    }

    private sealed class AlignedLabel(string value, float size, UiAlignment alignment) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            float width = Math.Min(Bounds.Width, canvas.MeasureText(value, size, float.PositiveInfinity).Width);
            float x = Bounds.Right - width;
            if (alignment == UiAlignment.Center)
            {
                x = (Bounds.X + x) / 2;
            }
            canvas.Text(value, size, new UiRect(x, Bounds.Y, Bounds.Right - x, Bounds.Height), theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
        }
    }

    private sealed class Cursor : UiElement
    {
        public override UiElement? HitTest(float x, float y) => null;
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.MenuPointer(Bounds);
        }
    }

    private sealed class Progress(float ratio) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Progress(canvas, Bounds, ratio, enabled: true);
        }
    }

    private sealed class Fade(float opacity) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Fill(Bounds, new UiColor(0, 0, 0, (byte)(255 * opacity)));
        }
    }
}
