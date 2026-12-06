using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum ClassicSaveStage
{
    Folders,
    Checking,
    Blocks
}

internal sealed partial class PlayerSaveMenu
{
    internal const int ClassicBlocksPerPage = 3;
    internal const int ClassicFadeFrames = 11;
    internal const int ClassicBoundaryFrames = ClassicFadeFrames * 2;
    internal const int ClassicCheckFrames = 92;
    internal const int ClassicPageFrames = 32;
    internal const int ClassicSavedFrames = 64;
    internal const int ClassicWriteFrames = 8;
    private const double PresentationFrequency = 60;
    private const double FramePrecision = 0.001;

    private double classicFade;
    private double classicCheck;
    private double classicPage;
    private double classicSaved;
    private double classicWrite = -1;
    private bool classicClosing;
    private double classicClosingTime;
    private PlayerSaveMenuMode? classicQuickReturnMode;
    private bool classicOperationPending;

    internal SaveLoadMenuLayout Layout { get; private set; }
    internal bool UsesClassicFullLayout => Layout == SaveLoadMenuLayout.ClassicFull;
    internal ClassicSaveStage ClassicStage { get; private set; }
    internal int ClassicBankSelection { get; private set; }
    internal bool ClassicOverwriteYes { get; private set; }
    internal int ClassicFadeFrame => Math.Max(0, classicClosing ? ClassicFadeFrames - PresentationFrame(classicClosingTime) : PresentationFrame(classicFade));
    internal bool ClassicDrawParent => IsOpen && UsesClassicFullLayout && (classicClosing ? PresentationFrame(classicClosingTime) >= ClassicFadeFrames : classicFade < -FramePrecision);
    internal float ClassicParentDarkness => classicClosing
        ? 1 - FadeIntensity(PresentationFrame(classicClosingTime) - ClassicFadeFrames)
        : FadeIntensity(PresentationFrame(ClassicFadeFrames + classicFade));
    internal float ClassicBrowserDarkness => classicClosing
        ? FadeIntensity(PresentationFrame(classicClosingTime))
        : 1 - FadeIntensity(ClassicFadeFrame);
    internal int ClassicCheckFrame => PresentationFrame(classicCheck);
    internal int ClassicPageFrame => PresentationFrame(classicPage);
    internal int ClassicWriteFrame => Math.Max(0, PresentationFrame(classicWrite));
    internal int ClassicSavedFrame => PresentationFrame(classicSaved);
    internal bool ClassicInputReady => !classicClosing && ClassicFadeFrame == ClassicFadeFrames && !classicOperationPending && !ClassicWriting && ClassicStage != ClassicSaveStage.Checking;
    internal bool ClassicCanPage => ClassicInputReady && ClassicStage == ClassicSaveStage.Blocks && !ConfirmOverwrite;
    internal bool ClassicPageMoving => ClassicPageDirection != 0;
    internal int ClassicPageDirection { get; private set; }
    internal IReadOnlyList<PlayerSaveEntry> ClassicOutgoingPage { get; private set; } = [];
    internal bool ClassicWriting => classicWrite >= 0 || classicOperationPending && Mode == PlayerSaveMenuMode.Save && !IsTransferring;
    internal float ClassicWriteProgress => classicOperationPending ? 1 : ClassicWriteFrame / (float)ClassicWriteFrames;

    internal string ClassicBlockNumber(int slot) => (slot - store.FirstSlot(Bank) + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    internal string ViewTitle => IsTransferring ? SystemText("save.view.transfer", "Transfer") : Mode switch
    {
        PlayerSaveMenuMode.QuickLoad => SystemText("save.view.quick-load", "Quick Load"),
        PlayerSaveMenuMode.QuickSave => SystemText("save.view.quick-save", "Quick Save"),
        PlayerSaveMenuMode.CompletedSource => SystemText("ngplus.title", "New Game+"),
        PlayerSaveMenuMode.SaveCompleted => SystemText("ngplus.save", "Save Completed Game"),
        PlayerSaveMenuMode.Load => SystemText("save.view.load", "Load"),
        _ => SystemText("save.view.save", "Save")
    };

    internal void AdvanceClassicPresentation(TimeSpan elapsed)
    {
        if (!IsOpen || !UsesClassicFullLayout || elapsed <= TimeSpan.Zero)
        {
            return;
        }
        double frames = elapsed.TotalSeconds * PresentationFrequency;
        if (classicClosing)
        {
            classicClosingTime = Math.Min(ClassicBoundaryFrames, classicClosingTime + frames);
            if (PresentationFrame(classicClosingTime) == ClassicBoundaryFrames)
            {
                Close();
            }
            return;
        }
        classicFade = Math.Min(ClassicFadeFrames, classicFade + frames);
        if (ClassicStage == ClassicSaveStage.Checking)
        {
            classicCheck = Math.Min(ClassicCheckFrames, classicCheck + frames);
            if (ClassicCheckFrame == ClassicCheckFrames)
            {
                ClassicStage = ClassicSaveStage.Blocks;
                if (IsSaving || Entries.Any(entry => entry.CanLoad))
                {
                    SoundRequested?.Invoke(MenuSound.SaveBlocksReady);
                }
            }
        }
        if (ClassicPageMoving)
        {
            classicPage = Math.Min(ClassicPageFrames, classicPage + frames);
            if (ClassicPageFrame == ClassicPageFrames)
            {
                CompleteClassicPage();
            }
        }
        classicSaved = Math.Max(0, classicSaved - frames);
        if (classicWrite >= 0)
        {
            classicWrite = Math.Min(ClassicWriteFrames, classicWrite + frames);
        }
    }

    internal bool SwitchLayout(SaveLoadMenuLayout layout)
    {
        if (!IsOpen || IsFf7 || Layout == layout || classicOperationPending || ClassicWriting)
        {
            return false;
        }
        int slot = SelectedSlot;
        if (layout == SaveLoadMenuLayout.ClassicFull && Mode == PlayerSaveMenuMode.Load && IsRecentSlot(slot))
        {
            Open(PlayerSaveMenuMode.QuickLoad, layout);
            SetSelectedSlot(slot);
            classicQuickReturnMode = PlayerSaveMenuMode.Load;
        }
        else if (IsQuick && classicQuickReturnMode is { } previous)
        {
            Open(previous, layout);
            if (Entries.Any(entry => entry.Slot == slot))
            {
                SetSelectedSlot(slot);
            }
        }
        else
        {
            ResetLayout(layout);
            RefreshEntries();
            SetSelectedSlot(slot);
        }
        ClassicStage = ClassicSaveStage.Blocks;
        classicFade = ClassicFadeFrames;
        ClassicOverwriteYes = false;
        return true;
    }

    internal static bool IsRecentSlot(int slot) => slot <= 0 || PlayerSaveStore.GetAutoSaveKind(slot).HasValue;

    internal bool ChooseClassicFolder(int bank)
    {
        if (!IsOpen || !UsesClassicFullLayout || !ClassicInputReady || ClassicStage != ClassicSaveStage.Folders)
        {
            return false;
        }
        if (bank < 0 || bank >= PlayerSaveStore.BankCount)
        {
            throw new ArgumentOutOfRangeException(nameof(bank));
        }
        ClassicBankSelection = bank;
        if (!ChangeBank(bank, classicFolder: true))
        {
            return false;
        }
        Message = null;
        ClassicStage = ClassicSaveStage.Checking;
        classicCheck = 0;
        SoundRequested?.Invoke(MenuSound.Confirm);
        return true;
    }

    internal void OpenClassicQuickLoad()
    {
        PlayerSaveMenuMode previous = Mode;
        Open(PlayerSaveMenuMode.QuickLoad, SaveLoadMenuLayout.ClassicFull);
        classicQuickReturnMode = previous;
    }

    internal void ChooseClassicOverwrite(bool yes)
    {
        if (ConfirmOverwrite && ClassicInputReady)
        {
            ClassicOverwriteYes = yes;
            RequestConfirm();
        }
    }

    internal void SelectClassicBlock(int slot)
    {
        if (ClassicCanPage && !ClassicPageMoving)
        {
            SelectSlot(slot);
            classicSaved = 0;
        }
    }

    private int ClassicInitialSlot(IReadOnlyList<PlayerSaveEntry> entries, int bank)
    {
        return entries.Where(entry => entry.CanLoad).OrderByDescending(entry => entry.ClassicPreview?.NativeSerial).ThenByDescending(entry => bank == 0 ? entry.SavedAtUtc : null).FirstOrDefault()?.Slot ?? store.FirstSlot(bank);
    }

    private static float FadeIntensity(int frames) => Math.Clamp(frames * (409f / 4096), 0, 1);

    private static int PresentationFrame(double frames) => (int)Math.Floor(frames + FramePrecision);

    private void ResetLayout(SaveLoadMenuLayout layout, bool openFromParent = false)
    {
        SaveLoadMenuLayout next = IsFf7 ? SaveLoadMenuLayout.Memoria : layout;
        if (Layout != next)
        {
            ConfiguredSlotLayout = null;
            SetPageCapacity(next == SaveLoadMenuLayout.Memoria ? EntriesPerPage : ClassicBlocksPerPage);
        }
        Layout = next;
        ClassicStage = UsesClassicFullLayout && !IsQuick && !IsCompletedMode ? ClassicSaveStage.Folders : ClassicSaveStage.Blocks;
        classicFade = openFromParent && UsesClassicFullLayout ? -ClassicFadeFrames : 0;
        classicCheck = 0;
        classicSaved = 0;
        classicWrite = -1;
        classicClosing = false;
        classicClosingTime = 0;
        classicQuickReturnMode = null;
        classicOperationPending = false;
        CompleteClassicPage();
    }

    private bool HandleClassicInput(ref InputFrame input, ref bool confirm, ref bool cancel)
    {
        if (!ClassicInputReady)
        {
            return true;
        }
        if (ClassicStage == ClassicSaveStage.Folders)
        {
            int step = Math.Sign(input.MenuVertical != 0 ? input.MenuVertical : input.MenuHorizontal);
            if (cancel)
            {
                BeginClassicClose();
            }
            else if (input.QuickLoad)
            {
                OpenClassicQuickLoad();
                SoundRequested?.Invoke(MenuSound.Confirm);
            }
            else if (step != 0)
            {
                ClassicBankSelection = (ClassicBankSelection + step + PlayerSaveStore.BankCount) % PlayerSaveStore.BankCount;
                SoundRequested?.Invoke(MenuSound.Move);
            }
            else if (confirm)
            {
                ChooseClassicFolder(ClassicBankSelection);
            }
            return true;
        }
        if (ClassicPageMoving && !cancel)
        {
            int direction = input.MenuPage != 0 ? input.MenuPage : input.MenuHorizontal;
            if (direction != 0)
            {
                ChangeClassicPage(Math.Sign(direction));
            }
            return true;
        }
        if (ConfirmOverwrite)
        {
            if (!cancel && !confirm && (input.MenuVertical != 0 || input.MenuHorizontal != 0))
            {
                ClassicOverwriteYes = !ClassicOverwriteYes;
                SoundRequested?.Invoke(MenuSound.Move);
                return true;
            }
            if (confirm && !cancel && !ClassicOverwriteYes)
            {
                ConfirmOverwrite = false;
                Message = IsTransferring ? TransferPrompt() : null;
                SoundRequested?.Invoke(MenuSound.Confirm);
                return true;
            }
            input = default;
        }
        else if (cancel && !IsTransferring)
        {
            if (IsQuick && classicQuickReturnMode is { } previous)
            {
                Open(previous, SaveLoadMenuLayout.ClassicFull);
                SoundRequested?.Invoke(MenuSound.Cancel);
            }
            else if (IsQuick || IsCompletedMode)
            {
                BeginClassicClose();
            }
            else
            {
                ReturnToClassicFolders();
            }
            return true;
        }
        if (cancel || confirm || input.MenuVertical != 0 || input.MenuHorizontal != 0 || input.MenuPage != 0)
        {
            classicSaved = 0;
        }
        return false;
    }

    private void NavigateClassicSlots(InputFrame input)
    {
        int direction = input.MenuPage != 0 ? input.MenuPage : input.MenuHorizontal;
        if (direction != 0)
        {
            ChangeClassicPage(Math.Sign(direction));
            return;
        }
        int first = Page * PageCapacity;
        int count = Math.Min(PageCapacity, Entries.Count - first);
        if (count < 2)
        {
            return;
        }
        int row = (Selection - first + count + Math.Sign(input.MenuVertical)) % count;
        SelectSlot(Entries[first + row].Slot);
    }

    private void ChangeClassicPage(int direction)
    {
        if (PageCount == 1 || direction == 0)
        {
            return;
        }
        ClassicOutgoingPage = VisibleEntries;
        ClassicPageDirection = direction;
        classicPage = 0;
        Page = (Page + direction + PageCount) % PageCount;
        Selection = Math.Min(Page * PageCapacity + Selection % PageCapacity, Entries.Count - 1);
        Message = IsTransferring ? TransferPrompt() : null;
        classicSaved = 0;
        SoundRequested?.Invoke(MenuSound.Move);
    }

    private void CompleteClassicPage()
    {
        ClassicPageDirection = 0;
        ClassicOutgoingPage = [];
        classicPage = 0;
    }

    private void ReturnToClassicFolders()
    {
        CompleteClassicPage();
        ClassicBankSelection = Bank;
        ClassicStage = ClassicSaveStage.Folders;
        classicSaved = 0;
        Message = null;
        SoundRequested?.Invoke(MenuSound.Cancel);
    }

    private void BeginClassicClose()
    {
        classicClosing = true;
        SoundRequested?.Invoke(MenuSound.Cancel);
    }

    private void ShowClassicSaveComplete(int slot)
    {
        ConfirmOverwrite = false;
        Message = null;
        RefreshEntries();
        SetSelectedSlot(slot);
        classicSaved = ClassicSavedFrames;
    }
}
