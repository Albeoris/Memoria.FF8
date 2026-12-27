using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class ClassicPlayerSaveTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "Memoria.FF8-classic-save-" + Guid.NewGuid().ToString("N"));
    private readonly List<MenuSound> sounds = [];

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    public void FoldersAndPagesAdmitInputAtTheirPresentationBoundaries(int displayRate)
    {
        PlayerSaveMenu menu = Create(out _);
        menu.Open(PlayerSaveMenuMode.Save, SaveLoadMenuLayout.ClassicFull);
        Assert.Equal(ClassicSaveStage.Folders, menu.ClassicStage);
        Assert.True(menu.ClassicDrawParent);
        Assert.Equal(0f, menu.ClassicParentDarkness);
        Assert.False(menu.ClassicInputReady);
        Send(menu, Confirm());
        Assert.Equal(ClassicSaveStage.Folders, menu.ClassicStage);

        TimeSpan tick = TimeSpan.FromSeconds(1d / displayRate);
        int fadeSteps = PlayerSaveMenu.ClassicBoundaryFrames * displayRate / 60;
        for (int step = 1; step < fadeSteps; step++)
        {
            menu.AdvanceClassicPresentation(tick);
            Assert.False(menu.ClassicInputReady);
            bool parent = step * 60 < PlayerSaveMenu.ClassicFadeFrames * displayRate;
            Assert.Equal(parent, menu.ClassicDrawParent);
        }
        menu.AdvanceClassicPresentation(tick);
        Assert.True(menu.ClassicInputReady);
        Send(menu, Confirm());
        Assert.Equal(ClassicSaveStage.Checking, menu.ClassicStage);
        Send(menu, Confirm());
        Send(menu, Cancel());
        Assert.Equal(ClassicSaveStage.Checking, menu.ClassicStage);
        Assert.False(menu.ClassicInputReady);

        int checkSteps = PlayerSaveMenu.ClassicCheckFrames * displayRate / 60;
        for (int step = 1; step < checkSteps; step++)
        {
            menu.AdvanceClassicPresentation(tick);
            Assert.Equal(ClassicSaveStage.Checking, menu.ClassicStage);
        }
        Assert.Equal(new[] { MenuSound.Confirm }, sounds);
        menu.AdvanceClassicPresentation(tick);
        Assert.Equal(ClassicSaveStage.Blocks, menu.ClassicStage);
        Assert.Equal(new[] { MenuSound.Confirm, MenuSound.SaveBlocksReady }, sounds);
        Assert.Equal(new[] { 1, 2, 3 }, menu.VisibleEntries.Select(entry => entry.Slot));
        Send(menu, new InputFrame(0, 0, false, false, false, false, MenuVertical: -1));
        Assert.Equal(3, menu.SelectedSlot);
        Send(menu, new InputFrame(0, 0, false, false, false, false, MenuHorizontal: 1));
        Assert.True(menu.ClassicPageMoving);
        Assert.Equal(new[] { 1, 2, 3 }, menu.ClassicOutgoingPage.Select(entry => entry.Slot));
        Assert.Equal(6, menu.SelectedSlot);

        int pageSteps = PlayerSaveMenu.ClassicPageFrames * displayRate / 60;
        for (int step = 1; step < pageSteps; step++)
        {
            menu.AdvanceClassicPresentation(tick);
            Assert.True(menu.ClassicPageMoving);
            Send(menu, Confirm());
            Assert.False(menu.ClassicWriting);
        }
        menu.AdvanceClassicPresentation(tick);
        Assert.False(menu.ClassicPageMoving);
        Assert.Empty(menu.ClassicOutgoingPage);
        Assert.Equal(new[] { 4, 5, 6 }, menu.VisibleEntries.Select(entry => entry.Slot));
        Assert.Equal(6, menu.SelectedSlot);
        Assert.Single(sounds, sound => sound == MenuSound.SaveBlocksReady);
    }

    [Fact]
    public void ClassicSaveWritesOnlyAfterYesAndRetainsItsPageAfterSavingAndReturning()
    {
        PlayerSaveMenu menu = Create(out PlayerSaveStore store);
        StoreSlot(store, 5);
        OpenBlocks(menu, PlayerSaveMenuMode.Save);
        Assert.Equal(1, menu.Page);
        Assert.Equal(5, menu.SelectedSlot);
        Send(menu, Confirm());
        Assert.True(menu.ConfirmOverwrite);
        Assert.False(menu.ClassicOverwriteYes);
        Send(menu, Confirm());
        Assert.False(menu.ConfirmOverwrite);
        Assert.False(menu.ClassicWriting);
        Assert.Equal(5, menu.SelectedSlot);
        Send(menu, Confirm());
        Send(menu, Cancel());
        Assert.False(menu.ConfirmOverwrite);
        Assert.Equal(5, menu.SelectedSlot);

        Send(menu, Confirm());
        Send(menu, new InputFrame(0, 0, false, false, false, false, MenuVertical: -1));
        Assert.True(menu.ClassicOverwriteYes);
        Send(menu, Confirm());
        Assert.True(menu.ClassicWriting);
        Advance(menu, PlayerSaveMenu.ClassicWriteFrames - 1);
        Send(menu, Confirm());
        Assert.True(menu.ClassicWriting);
        Advance(menu, 1);
        int writes = 0;
        menu.Update(default, slot =>
        {
            Assert.Equal(5, slot);
            writes++;
        }, _ => Assert.Fail("Unexpected load."));
        Assert.Equal(1, writes);
        Assert.True(menu.IsOpen);
        Assert.False(menu.ConfirmOverwrite);
        Assert.Equal(5, menu.SelectedSlot);
        Assert.Equal(PlayerSaveMenu.ClassicSavedFrames, menu.ClassicSavedFrame);
        Assert.Equal(MenuSound.SaveLoadComplete, sounds[^1]);
        Send(menu, Cancel());
        Assert.Equal(ClassicSaveStage.Folders, menu.ClassicStage);
        Send(menu, Confirm());
        Advance(menu, PlayerSaveMenu.ClassicCheckFrames);
        Assert.Equal(5, menu.SelectedSlot);
        Send(menu, Cancel());
        Send(menu, Cancel());
        Assert.True(menu.IsOpen);
        Advance(menu, PlayerSaveMenu.ClassicFadeFrames);
        Assert.True(menu.IsOpen);
        Assert.True(menu.ClassicDrawParent);
        Assert.Equal(1f, menu.ClassicParentDarkness);
        Advance(menu, PlayerSaveMenu.ClassicFadeFrames);
        Assert.False(menu.IsOpen);
    }

    [Fact]
    public void ClassicLoadKeepsNumberedSlotsAndPresentsQuickSavesSeparately()
    {
        PlayerSaveMenu menu = Create(out PlayerSaveStore store);
        StoreSlot(store, 4);
        StoreSlot(store, 0);
        OpenBlocks(menu, PlayerSaveMenuMode.Load);
        Assert.Equal(new[] { MenuSound.Confirm, MenuSound.SaveBlocksReady }, sounds);
        Assert.Equal(4, menu.SelectedSlot);
        menu.RequestPage(-1);
        Advance(menu, PlayerSaveMenu.ClassicPageFrames);
        Assert.Equal(1, menu.SelectedSlot);
        Send(menu, Confirm());
        Assert.NotNull(menu.Message);
        Assert.Equal(MenuSound.Error, sounds[^1]);
        menu.RequestPage(1);
        Advance(menu, PlayerSaveMenu.ClassicPageFrames);
        Assert.Equal(4, menu.SelectedSlot);
        Send(menu, Cancel());
        menu.OpenClassicQuickLoad();
        Assert.Equal(PlayerSaveMenuMode.QuickLoad, menu.Mode);
        Assert.Equal(ClassicSaveStage.Blocks, menu.ClassicStage);
        Assert.True(menu.Entries[0].CanLoad);
        Advance(menu, PlayerSaveMenu.ClassicFadeFrames);
        Send(menu, Cancel());
        Assert.Equal(PlayerSaveMenuMode.Load, menu.Mode);
        Assert.Equal(ClassicSaveStage.Folders, menu.ClassicStage);
        Advance(menu, PlayerSaveMenu.ClassicFadeFrames);
        Send(menu, Confirm());
        Advance(menu, PlayerSaveMenu.ClassicCheckFrames);
        Assert.Equal(4, menu.SelectedSlot);
        int? loaded = null;
        menu.Update(Confirm(), _ => Assert.Fail("Unexpected save."), slot => loaded = slot);
        Assert.Equal(4, loaded);
        Assert.False(menu.IsOpen);
    }

    [Fact]
    public void ClassicLoadWithNoLoadableBlocksKeepsTheFolderConfirmationCue()
    {
        PlayerSaveMenu menu = Create(out PlayerSaveStore store);
        StoreSlot(store, 0);
        OpenBlocks(menu, PlayerSaveMenuMode.Load);
        Assert.Equal(new[] { MenuSound.Confirm }, sounds);
    }

    [Fact]
    public void SwitchingBetweenLayoutsPreservesTheCurrentBlock()
    {
        PlayerSaveMenu menu = Create(out _);
        OpenBlocks(menu, PlayerSaveMenuMode.Save);
        menu.RequestPage(1);
        Advance(menu, PlayerSaveMenu.ClassicPageFrames);
        menu.SelectClassicBlock(5);
        Assert.True(menu.SwitchLayout(SaveLoadMenuLayout.Memoria));
        Assert.False(menu.UsesClassicFullLayout);
        Assert.Equal(5, menu.SelectedSlot);
        Assert.Equal(PlayerSaveMenu.EntriesPerPage, menu.PageCapacity);
        Assert.True(menu.SwitchLayout(SaveLoadMenuLayout.ClassicSlots));
        Assert.False(menu.UsesClassicFullLayout);
        Assert.Equal(5, menu.SelectedSlot);
        Assert.True(menu.SwitchLayout(SaveLoadMenuLayout.ClassicFull));
        Assert.Equal(5, menu.SelectedSlot);
        Assert.Equal(3, menu.PageCapacity);
        Assert.Equal(1, menu.Page);
        Assert.Equal(ClassicSaveStage.Blocks, menu.ClassicStage);
    }

    [Fact]
    public void ClassicSlotsUsesMemoriaBankTabsAndKeepsRecentSavesInTheBank()
    {
        PlayerSaveMenu menu = Create(out PlayerSaveStore store);
        StorePreviewSlot(store);
        StoreSlot(store, 0);
        int autosave = StoreAutosave(store);
        menu.Open(PlayerSaveMenuMode.Load, SaveLoadMenuLayout.ClassicSlots);
        Assert.Equal(PlayerSaveMenuMode.Load, menu.Mode);
        Assert.False(menu.ClassicDrawParent);
        Assert.Equal(ClassicSaveStage.Blocks, menu.ClassicStage);
        UiView view = PlayerSaveView.Build(menu, "", "");
        RenderPreview(view, 960, 672, "classic-slots");
        RecordingCanvas canvas = new();
        view.Draw(canvas, new UiTheme());
        Assert.True(Assert.Single(canvas.Pointers).X >= 0);
        Find(view, "save-bank-0");
        UiButton original = Assert.IsType<UiButton>(Find(view, "save-bank-1"));
        UiElement manual = Find(view, "classic-save-block-1");
        if (Directory.Exists(Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR")))
        {
            UiImage portrait = Descendants(manual).OfType<UiImage>().First();
            UiLabel location = Assert.Single(Descendants(manual).OfType<UiLabel>(), label => label.Text == "Garden");
            Assert.True(portrait.Bounds.Right < location.Bounds.X);
        }
        Find(view, "classic-save-block-0");
        UiElement auto = Find(view, $"classic-save-block-{autosave}");
        view.Pointer(auto.Bounds.X + 100, auto.Bounds.Y + 20, true);
        Assert.Equal(autosave, menu.SelectedSlot);

        Assert.True(menu.SwitchLayout(SaveLoadMenuLayout.ClassicFull));
        Assert.Equal(PlayerSaveMenuMode.QuickLoad, menu.Mode);
        Assert.Equal(autosave, menu.SelectedSlot);
        Assert.True(menu.SwitchLayout(SaveLoadMenuLayout.ClassicSlots));
        Assert.Equal(PlayerSaveMenuMode.Load, menu.Mode);
        Assert.Equal(autosave, menu.SelectedSlot);
        original.Key(UiKey.Confirm);
        Assert.Equal(1, menu.Bank);
        Assert.Equal(ClassicSaveStage.Blocks, menu.ClassicStage);
        Send(menu, Cancel());
        Assert.False(menu.IsOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecentSaveCardsUseIndependentColorsInBothClassicLayouts(bool full)
    {
        PlayerSaveMenu menu = Create(out PlayerSaveStore store);
        StoreSlot(store, 0);
        int autosave = StoreAutosave(store);
        menu.Open(PlayerSaveMenuMode.QuickLoad, full ? SaveLoadMenuLayout.ClassicFull : SaveLoadMenuLayout.ClassicSlots);
        Advance(menu, PlayerSaveMenu.ClassicBoundaryFrames);
        ClassicSaveSlotColors colors = new("#7F3311", "#2468AF");
        UiView view = full ? ClassicPlayerSaveView.Build(menu, 1, slotColors: colors) : PlayerSaveView.Build(menu, "", "", slotColors: colors);
        RenderPreview(view, 960, full ? 720 : 672, full ? "full-colors" : "slots-colors");
        RecordingCanvas canvas = new();
        UiTheme theme = new();
        view.Draw(canvas, theme);
        Check(autosave, colors.Autosave);
        Check(0, colors.QuickSave);

        void Check(int slot, string color)
        {
            UiElement card = Find(view, $"classic-save-block-{slot}");
            UiColor border = theme.WithWindowColor(color).BorderLight;
            Assert.Contains(canvas.Fills, fill => fill.Color == border && Math.Abs(fill.Bounds.Y - card.Bounds.Y) < .01f && Math.Abs(fill.Bounds.Width - card.Bounds.Width) < .01f);
        }
    }

    [Theory]
    [InlineData(960, 720, 1f)]
    [InlineData(1920, 1080, 1f)]
    [InlineData(720, 1280, 1.5f)]
    public void ClassicGeometryAndPointerFitWithoutStretching(int width, int height, float textScale)
    {
        PlayerSaveMenu menu = Create(out PlayerSaveStore store);
        StorePreviewSlot(store);
        menu.Open(PlayerSaveMenuMode.Save, SaveLoadMenuLayout.ClassicFull);
        Advance(menu, PlayerSaveMenu.ClassicBoundaryFrames);
        UiView folders = Build("folders");
        Assert.All(PlayerSaveView.FindButtons(folders.Root), button => Assert.True(button.SuppressSelection));
        Match(new UiRect(60, 42, 610, 66), Find(folders, "classic-save-info").Bounds);
        Match(new UiRect(675, 42, 225, 66), Find(folders, "classic-save-title").Bounds);
        folders.Draw(new RecordingCanvas(), new UiTheme());
        CheckCentered("classic-save-info", "Save folders");
        CheckCentered("classic-save-help", "Choose a save folder.");
        float scale = Math.Min(width / 960f, height / 720f);
        float left = (width - 960 * scale) / 2;
        float top = (height - 720 * scale) / 2;
        folders.Pointer(1, 1, true);
        Assert.Equal(ClassicSaveStage.Folders, menu.ClassicStage);
        folders.Pointer(1, 1, false);
        Click(folders, Find(folders, "save-bank-0").Bounds);
        Assert.Equal(ClassicSaveStage.Checking, menu.ClassicStage);
        Advance(menu, 46);
        UiView checking = Build("checking");
        Match(new UiRect(261, 324, 438, 72), Find(checking, "classic-save-progress").Bounds);
        Advance(menu, 46);
        UiView blocks = Build("blocks");
        UiImage[] portraits = Descendants(Find(blocks, "classic-save-block-1")).OfType<UiImage>().Where(image => image.Source?.Kind == UiImageKind.CharacterPortrait).ToArray();
        Assert.Equal(menu.Entries.Single(entry => entry.Slot == 1).PartyPortraits.Count, portraits.Length);
        Assert.All(portraits, image => Assert.True(image.Source!.Value.GetTextureIdentity().UseSavedIdentity));
        Match(new UiRect(75, 112, 810, 76), Find(blocks, "classic-save-help").Bounds);
        Match(new UiRect(60, 192, 840, 158), Find(blocks, "classic-save-block-1").Bounds);
        Match(new UiRect(60, 350, 840, 158), Find(blocks, "classic-save-block-2").Bounds);
        Match(new UiRect(60, 508, 840, 158), Find(blocks, "classic-save-block-3").Bounds);
        RecordingCanvas canvas = new();
        blocks.Draw(canvas, new UiTheme());
        UiRect pointer = Assert.Single(canvas.Pointers);
        Match(new UiRect(left + 20 * scale, top + 211 * scale, 54 * scale, 35 * scale), pointer);
        Send(menu, Confirm());
        Assert.True(menu.ConfirmOverwrite);
        UiView prompt = Build("overwrite");
        Assert.False(menu.ClassicOverwriteYes);
        Click(prompt, Find(prompt, "save-overwrite-no").Bounds);
        Send(menu, default);
        Assert.False(menu.ConfirmOverwrite);
        Assert.Equal(1, menu.SelectedSlot);
        menu.RequestPage(1);
        Advance(menu, 8);
        UiView moving = Build("page-08");
        Assert.True(Find(moving, "classic-save-block-1").Bounds.X < 60);
        Assert.True(Find(moving, "classic-save-block-4").Bounds.X > 60);
        Advance(menu, 24);
        UiView next = Build("page-32");
        Match(new UiRect(60, 192, 840, 158), Find(next, "classic-save-block-4").Bounds);

        void CheckCentered(string panelId, string text)
        {
            UiElement panel = Find(folders, panelId);
            UiLabel label = Assert.Single(Descendants(panel).OfType<UiLabel>(), label => label.Text == text);
            Assert.Equal(UiAlignment.Center, label.VerticalTextAlignment);
            Assert.InRange(Math.Abs(label.Bounds.Y + label.Bounds.Height / 2 - (panel.Bounds.Y + panel.Bounds.Height / 2)), 0, .01f);
        }

        void Click(UiView view, UiRect target)
        {
            view.Pointer(left + (target.X + target.Width / 2) * scale, top + (target.Y + target.Height / 2) * scale, true);
        }

        UiView Build(string stage)
        {
            UiView view = ClassicPlayerSaveView.Build(menu, textScale);
            view.Resize(width, height);
            view.ToDesignPoint(0, 0);
            RenderPreview(view, width, height, stage);
            return view;
        }
    }

    private static void RenderPreview(UiView view, int width, int height, string stage)
    {
        string? renderDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_CLASSIC_SAVE_RENDER_DIR");
        if (Directory.Exists(renderDirectory))
        {
            using SKBitmap bitmap = new(width, height);
            using BattlePreviewCanvas preview = new(bitmap, Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") ?? "");
            view.Draw(preview, new UiTheme { FontFamily = "Arial" });
            using SKData encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using FileStream output = File.Create(Path.Combine(renderDirectory!, $"{width}x{height}-{stage}.png"));
            encoded.SaveTo(output);
        }
    }

    private PlayerSaveMenu Create(out PlayerSaveStore store)
    {
        store = new(Path.Combine(directory, "checkpoint.ff8save"), directory, _ => "Garden", discoverOriginalSaves: false);
        PlayerSaveMenu menu = new(store);
        menu.SoundRequested += sounds.Add;
        return menu;
    }

    private static void StoreSlot(PlayerSaveStore store, int slot) => store.Save(slot, new GameSession(new GameState { Scene = SceneKind.Field, FieldId = 165, Playtime = new NativePlaytimeState(3723, 0, 0), ExamTimer = NativeExamTimerState.FromColdProcess() }));

    private static void StorePreviewSlot(PlayerSaveStore store)
    {
        string? gameDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        if (!Directory.Exists(gameDirectory))
        {
            StoreSlot(store, 1);
            return;
        }

        using GameAssets assets = new(gameDirectory);
        store.Save(1, new GameSession(new GameState
        {
            Scene = SceneKind.Field,
            FieldId = 165,
            CharacterVitals = assets.ReadNewGameCharacterVitals(),
            Playtime = new NativePlaytimeState(3723, 0, 0),
            ExamTimer = NativeExamTimerState.FromColdProcess()
        }));
    }

    private static int StoreAutosave(PlayerSaveStore store)
    {
        GameSession session = new(new GameState { Scene = SceneKind.Field, FieldId = 165 });
        store.SaveAuto(AutoSaveKind.Location, 1, session, null, (path, validate, savedAt) =>
        {
            session.Save(path, compact: true, validate, savedAt);
            return session.State;
        });
        return store.ReadRecentEntries().Single(entry => PlayerSaveStore.GetAutoSaveKind(entry.Slot) == AutoSaveKind.Location).Slot;
    }

    private static void OpenBlocks(PlayerSaveMenu menu, PlayerSaveMenuMode mode)
    {
        menu.Open(mode, SaveLoadMenuLayout.ClassicFull);
        Advance(menu, PlayerSaveMenu.ClassicBoundaryFrames);
        Send(menu, Confirm());
        Advance(menu, PlayerSaveMenu.ClassicCheckFrames);
        Assert.Equal(ClassicSaveStage.Blocks, menu.ClassicStage);
    }

    private static void Advance(PlayerSaveMenu menu, int frames) => menu.AdvanceClassicPresentation(TimeSpan.FromSeconds(frames / 60d));
    private static void Send(PlayerSaveMenu menu, InputFrame input) => menu.Update(input, _ => Assert.Fail("Unexpected save."), _ => Assert.Fail("Unexpected load."));
    private static InputFrame Confirm() => new(0, 0, true, false, false, false);
    private static InputFrame Cancel() => new(0, 0, false, true, false, false);
    private static UiElement Find(UiView view, string id) => Assert.Single(Descendants(view.Root), element => element.Id == id);

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement descendant in element.Children.SelectMany(Descendants))
        {
            yield return descendant;
        }
    }

    private static void Match(UiRect expected, UiRect actual)
    {
        Assert.InRange(Math.Abs(actual.X - expected.X), 0, .01f);
        Assert.InRange(Math.Abs(actual.Y - expected.Y), 0, .01f);
        Assert.InRange(Math.Abs(actual.Width - expected.Width), 0, .01f);
        Assert.InRange(Math.Abs(actual.Height - expected.Height), 0, .01f);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                File.Delete(file);
            }
            Directory.Delete(directory);
        }
    }

    private sealed class RecordingCanvas : IUiCanvas
    {
        public List<UiRect> Pointers { get; } = [];
        public List<(UiRect Bounds, UiColor Color)> Fills { get; } = [];
        public void MenuPointer(UiRect bounds) => Pointers.Add(bounds);
        public UiSize MeasureText(string text, float fontSize, float maximumWidth) => new(Math.Min(text.Length * fontSize / 2, maximumWidth), fontSize);
        public void Fill(UiRect bounds, UiColor color) => Fills.Add((bounds, color));
        public void Text(string text, float fontSize, UiRect bounds, UiColor color) { }
        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment) { }
        public void Image(UiImageSource source, UiRect bounds) { }
        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness) { }
        public void PushClip(UiRect bounds) { }
        public void PopClip() { }
    }
}
