using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum PlayerSaveMenuMode
{
    Save,
    Load,
    QuickLoad,
    QuickSave,
    CompletedSource,
    SaveCompleted
}

internal sealed partial class PlayerSaveMenu
{
    internal Func<string, string, string>? LocalizeText { get; set; }

    internal string SystemText(string id, string original) => Memoria.FF8.Resources.Localization.SystemTextCatalog.Translate(LocalizeText, id, original);

    internal string FormatSystemText(string id, string original, params object?[] arguments) => Memoria.FF8.Resources.Localization.SystemTextCatalog.Format(SystemText(id, original), original, arguments);

    private PlayerSaveStore store;

    internal void SetStore(PlayerSaveStore value)
    {
        if (ReferenceEquals(store, value))
        {
            return;
        }
        Close();
        store = value;
        rememberedSlots.Clear();
        rememberedBanks.Clear();
    }

    internal bool IsFf9 => store.Game == Memoria.FF7.Runtime.SessionGame.Ff9;
    internal bool IsFf7 => store.Game == Memoria.FF7.Runtime.SessionGame.Ff7;
    internal int BankSize(int bank) => store.BankSize(bank);
    private readonly Dictionary<(PlayerSaveMenuMode Mode, int Bank), int> rememberedSlots = [];
    private readonly Dictionary<PlayerSaveMenuMode, int> rememberedBanks = [];
    private MenuCursor? transferSource;
    private bool confirmRequested;
    private bool cancelRequested;
    public const int EntriesPerPage = 5;
    public int PageCapacity { get; private set; } = EntriesPerPage;
    internal (float TextScale, bool TwoPortraitRows)? ConfiguredSlotLayout { get; set; }
    internal int LargestPortraitCount { get; private set; }
    internal int EntriesRevision { get; private set; }

    internal void SetPageCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        PageCapacity = capacity;
        Page = Selection / PageCapacity;
    }

    public PlayerSaveMenu(PlayerSaveStore store)
    {
        this.store = store;
    }

    public bool IsOpen { get; private set; }
    public PlayerSaveMenuMode Mode { get; private set; }
    public int Selection { get; private set; }
    public int Bank { get; private set; }
    public int Page { get; private set; }
    public int BankSlotCount => store.BankSize(Bank);
    public int PageCount => Math.Max(1, (Entries.Count + PageCapacity - 1) / PageCapacity);
    public int SelectedSlot => Entries.Count == 0 ? 0 : Entries[Selection].Slot;
    public bool IsQuick => Mode is PlayerSaveMenuMode.QuickSave or PlayerSaveMenuMode.QuickLoad;
    public bool IsSaving => Mode is PlayerSaveMenuMode.Save or PlayerSaveMenuMode.QuickSave or PlayerSaveMenuMode.SaveCompleted;
    public bool IsCompletedMode => Mode is PlayerSaveMenuMode.CompletedSource or PlayerSaveMenuMode.SaveCompleted;
    public bool CanTransfer => !IsCompletedMode && !IsQuick && !IsTransferring && Entries.Count > 0 && Entries[Selection].CanCopy;
    public IReadOnlyList<PlayerSaveEntry> VisibleEntries => Entries.Skip(Page * PageCapacity).Take(PageCapacity).Select(LocalizeEntry).ToArray();
    public bool ConfirmOverwrite { get; private set; }
    public bool IsTransferring => transferSource is not null;
    public int? TransferSource => transferSource?.Slot;
    public Func<int, bool>? BeforeBankChange { get; set; }
    private string? message;
    private Func<string?>? systemMessage;
    public string? Message
    {
        get => systemMessage?.Invoke() ?? message;
        private set
        {
            systemMessage = null;
            message = value;
        }
    }

    private void SetSystemMessage(Func<string?> text)
    {
        systemMessage = text;
        message = null;
    }
    public IReadOnlyList<PlayerSaveEntry> Entries { get; private set; } = [];
    public event Action<MenuSound>? SoundRequested;

    internal string SlotLabel(int slot)
    {
        if (PlayerSaveStore.GetAutoSaveKind(slot) is { } autoSaveKind)
        {
            string id = autoSaveKind == AutoSaveKind.Location ? "save.slot.autosave-location" : "save.slot.autosave-interval";
            return SystemText(id, store.SlotLabel(slot));
        }
        if (slot <= 0)
        {
            return SystemText("save.slot.quick", "Quick Save");
        }
        if (IsFf7 || IsFf9)
        {
            return store.SlotLabel(slot);
        }
        int bank = PlayerSaveStore.GetBank(slot);
        return bank == 0 ? FormatSystemText("save.slot.memoria", "Memoria, Slot {0:00}", slot) : FormatSystemText("save.slot.original", "ORIGINAL FF8 {0}, Slot {1:00}", bank == 1 ? "I" : "II", slot - store.FirstSlot(bank) + 1);
    }

    internal string BankLabel(int bank) => IsFf9 ? bank switch
    {
        0 => "FFIX Memoria",
        1 => "FFIX 01–05",
        2 => "FFIX 06–10",
        _ => throw new ArgumentOutOfRangeException(nameof(bank))
    } : IsFf7 ? bank switch
    {
        0 => "FFVII Memoria",
        1 => "FFVII 00–04",
        2 => "FFVII 05–09",
        _ => throw new ArgumentOutOfRangeException(nameof(bank))
    } : bank switch
    {
        0 => SystemText("save.bank.memoria", "Memoria"),
        1 => SystemText("save.bank.original-one", "Original I"),
        2 => SystemText("save.bank.original-two", "Original II"),
        _ => throw new ArgumentOutOfRangeException(nameof(bank))
    };

    private string EntryLabel(PlayerSaveEntry entry) => entry.DetailsSystemId == "save.slot.create-quick" ? SystemText("save.slot.new-quick", "New Quick Save") : SlotLabel(entry.Slot);

    private PlayerSaveEntry LocalizeEntry(PlayerSaveEntry entry)
    {
        string details = entry.DetailsSystemId switch
        {
            "save.slot.choose-original-folder" when IsFf7 => "Choose the original FFVII save folder.",
            "save.slot.choose-original-folder" => SystemText("save.slot.choose-original-folder", "Choose the original FF8 save folder."),
            "save.slot.empty" => SystemText("save.slot.empty", "Empty"),
            "save.slot.unavailable" => FormatSystemText("save.slot.unavailable", "Unavailable: {0}", entry.DetailsError),
            "save.slot.create-quick" => SystemText("save.slot.create-quick", "Create a rotating quick save."),
            _ => entry.ReadLocation is { } read ? read() ?? SystemText("save.location.unavailable", "Unavailable") : entry.Details
        };
        return entry with { Label = EntryLabel(entry), Details = entry.IsCompletedGame ? SystemText("ngplus.completed", "Completed Game") : details };
    }

    public static string GetBankLabel(int bank)
    {
        return bank switch
        {
            0 => "Memoria",
            1 => "Original I",
            2 => "Original II",
            _ => throw new ArgumentOutOfRangeException(nameof(bank))
        };
    }

    public void Open(PlayerSaveMenuMode mode, SaveLoadMenuLayout layout = SaveLoadMenuLayout.Memoria)
    {
        if (IsOpen)
        {
            RememberCursor();
        }
        Mode = mode;
        ResetLayout(layout, openFromParent: !IsOpen);
        transferSource = null;
        ConfirmOverwrite = false;
        Message = null;
        confirmRequested = false;
        cancelRequested = false;
        Bank = IsQuick || IsCompletedMode ? 0 : rememberedBanks.GetValueOrDefault(mode);
        Page = 0;
        if (UsesClassicFullLayout && ClassicStage == ClassicSaveStage.Folders)
        {
            SetEntries([]);
            Selection = 0;
            ClassicBankSelection = Bank;
            IsOpen = true;
            return;
        }
        RefreshEntries();
        if (IsQuick)
        {
            Selection = 0;
            Page = 0;
            SetSystemMessage(() => Mode == PlayerSaveMenuMode.QuickLoad && Entries.Count == 0 ? SystemText("save.open.no.quick.saves", "No quick saves or autosaves.") : null);
        }
        else
        {
            SetSelectedSlot(rememberedSlots.GetValueOrDefault((mode, Bank), Entries.FirstOrDefault()?.Slot ?? store.FirstSlot(Bank)));
        }
        if (Mode == PlayerSaveMenuMode.CompletedSource && Entries.Count == 0)
        {
            SetSystemMessage(() => SystemText("ngplus.no-sources", "No compatible Completed Game saves are available."));
        }
        IsOpen = true;
        ClassicBankSelection = Bank;
    }

    public void Close()
    {
        if (IsOpen)
        {
            RememberCursor();
        }
        IsOpen = false;
        confirmRequested = false;
        cancelRequested = false;
        transferSource = null;
        ConfirmOverwrite = false;
    }

    public bool SelectBank(int bank)
    {
        if (UsesClassicFullLayout && ClassicStage == ClassicSaveStage.Folders)
        {
            return ChooseClassicFolder(bank);
        }
        if (!IsOpen || IsQuick || IsCompletedMode || bank == Bank)
        {
            return false;
        }
        if (bank < 0 || bank >= PlayerSaveStore.BankCount)
        {
            throw new ArgumentOutOfRangeException(nameof(bank));
        }
        if (IsTransferring && (bank > 0) == store.IsOriginalSlot(TransferSource!.Value))
        {
            SetSystemMessage(() => SystemText("save.selectbank.choose.a.bank.of.the.other.save", "Choose a bank of the other save type."));
            SoundRequested?.Invoke(MenuSound.Cancel);
            return false;
        }
        if (!ChangeBank(bank))
        {
            return false;
        }
        ConfirmOverwrite = false;
        Message = IsTransferring ? TransferPrompt() : null;
        SoundRequested?.Invoke(MenuSound.Move);
        return true;
    }

    public void SelectSlot(int slot)
    {
        if (!IsOpen || !Entries.Any(entry => entry.Slot == slot) || SelectedSlot == slot)
        {
            return;
        }
        SetSelectedSlot(slot);
        ConfirmOverwrite = false;
        Message = IsTransferring ? TransferPrompt() : null;
        SoundRequested?.Invoke(MenuSound.Move);
    }

    public void RequestConfirm()
    {
        confirmRequested = IsOpen;
    }

    public void RequestCancel()
    {
        cancelRequested = IsOpen;
    }

    public void RequestPage(int direction)
    {
        if (IsOpen && (!UsesClassicFullLayout || ClassicCanPage))
        {
            Navigate(new InputFrame(0, 0, false, false, false, false, MenuPage: Math.Sign(direction)));
        }
    }

    public void RequestTransfer()
    {
        if (IsOpen && CanTransfer)
        {
            BeginTransfer();
        }
    }

    public void CancelTransfer()
    {
        if (IsOpen && IsTransferring)
        {
            RestoreTransferSource();
            Message = null;
            SoundRequested?.Invoke(MenuSound.Cancel);
        }
    }

    public void Update(InputFrame input, Action<int> save, Action<int> load, Action<int, int>? transfer = null)
    {
        Task Save(int slot)
        {
            save(slot);
            return Task.CompletedTask;
        }
        Task Load(int slot)
        {
            load(slot);
            return Task.CompletedTask;
        }
        Task Transfer(int source, int destination)
        {
            transfer!(source, destination);
            return Task.CompletedTask;
        }
        Task operation = UpdateAsync(input, Save, Load, transfer is null ? null : Transfer);
        if (!operation.IsCompleted)
        {
            throw new InvalidOperationException("Asynchronous save operations require UpdateAsync.");
        }
        operation.GetAwaiter().GetResult();
    }

    public async Task UpdateAsync(InputFrame input, Func<int, Task> save, Func<int, Task> load, Func<int, int, Task>? transfer = null)
    {
        if (!IsOpen || classicOperationPending)
        {
            return;
        }
        bool confirm = input.Confirm || confirmRequested;
        bool cancel = input.Cancel || cancelRequested;
        confirmRequested = false;
        cancelRequested = false;
        bool preparedClassicWrite = classicWrite >= 0;
        if (preparedClassicWrite)
        {
            if (ClassicWriteFrame < ClassicWriteFrames)
            {
                return;
            }
            classicWrite = -1;
            input = default;
            confirm = true;
            cancel = false;
        }
        else if (UsesClassicFullLayout && HandleClassicInput(ref input, ref confirm, ref cancel))
        {
            return;
        }
        if (IsTransferring && input.Save && !input.QuickLoad)
        {
            SetSystemMessage(() => SystemText("save.update.finish.or.cancel.copying.before.quick.saving", "Finish or cancel copying before quick saving."));
            SoundRequested?.Invoke(MenuSound.Cancel);
            return;
        }
        if (!IsCompletedMode && (input.Save || input.QuickLoad))
        {
            ConfirmOverwrite = false;
            try
            {
                if (input.QuickLoad)
                {
                    if (UsesClassicFullLayout && !IsQuick)
                    {
                        OpenClassicQuickLoad();
                    }
                    else
                    {
                        Open(PlayerSaveMenuMode.QuickLoad, Layout);
                    }
                }
                else
                {
                    await save(0);
                    Message = null;
                    int selected = SelectedSlot;
                    RefreshEntries();
                    SetSelectedSlot(selected);
                }
                SoundRequested?.Invoke(input.QuickLoad || IsFf7 ? MenuSound.Confirm : MenuSound.SaveLoadComplete);
            }
            catch (Exception exception)
            {
                ReportFailure(() => input.QuickLoad ? SystemText("save.update.quick.load", "Quick load") : SystemText("save.update.quick.save", "Quick save"), exception, input.QuickLoad || IsFf7 ? MenuSound.Cancel : MenuSound.Error);
            }
            return;
        }
        if (cancel)
        {
            SoundRequested?.Invoke(MenuSound.Cancel);
            if (ConfirmOverwrite)
            {
                ConfirmOverwrite = false;
                Message = IsTransferring ? TransferPrompt() : null;
            }
            else if (IsTransferring)
            {
                RestoreTransferSource();
                Message = null;
            }
            else
            {
                Close();
            }
            return;
        }
        if (input.CardChallenge && !IsCompletedMode && !IsQuick && !IsTransferring)
        {
            BeginTransfer();
            return;
        }
        if (input.MenuHorizontal != 0 || input.MenuPage != 0 || input.MenuVertical != 0)
        {
            Navigate(input);
        }
        if (!confirm || UsesClassicFullLayout && ClassicPageMoving)
        {
            return;
        }
        if (Entries.Count == 0)
        {
            SetSystemMessage(() => SystemText("save.update.no.quick.saves", "No quick saves or autosaves."));
            SoundRequested?.Invoke(MenuSound.Cancel);
            return;
        }
        PlayerSaveEntry entry = Entries[Selection];
        if (!IsTransferring && !IsSaving && !entry.CanLoad)
        {
            RejectSource(entry);
            return;
        }
        try
        {
            if ((IsTransferring || IsSaving && !IsQuick) && (IsFf9 && Bank > 0 ? entry.CanLoad : File.Exists(store.GetPath(entry.Slot))) && !ConfirmOverwrite)
            {
                ConfirmOverwrite = true;
                ClassicOverwriteYes = false;
                SetSystemMessage(() => FormatSystemText("save.update.overwrite", "Overwrite {0}?", EntryLabel(entry)));
                SoundRequested?.Invoke(MenuSound.Confirm);
                return;
            }
            bool transferring = IsTransferring;
            if (!preparedClassicWrite && UsesClassicFullLayout && Mode == PlayerSaveMenuMode.Save && !transferring)
            {
                classicWrite = 0;
                SoundRequested?.Invoke(MenuSound.Confirm);
                return;
            }
            classicOperationPending = UsesClassicFullLayout;
            if (transferring)
            {
                int source = TransferSource!.Value;
                if (transfer is null)
                {
                    store.Transfer(source, entry.Slot);
                }
                else
                {
                    await transfer(source, entry.Slot);
                }
                RestoreTransferSource();
                Message = null;
            }
            else
            {
                if (IsSaving)
                {
                    await save(entry.Slot);
                }
                else
                {
                    await load(entry.Slot);
                }
                if (UsesClassicFullLayout && Mode == PlayerSaveMenuMode.Save && IsOpen)
                {
                    ShowClassicSaveComplete(entry.Slot);
                }
                else
                {
                    Close();
                }
            }
            SoundRequested?.Invoke(transferring || IsFf7 ? MenuSound.Confirm : MenuSound.SaveLoadComplete);
        }
        catch (OperationCanceledException)
        {
            ConfirmOverwrite = false;
            Message = IsTransferring ? TransferPrompt() : null;
            SoundRequested?.Invoke(MenuSound.Cancel);
        }
        catch (Exception exception)
        {
            ReportFailure(() => IsTransferring ? SystemText("save.update.copy", "Copy") : ModeLabel(), exception, IsTransferring || IsFf7 ? MenuSound.Cancel : MenuSound.Error);
            try
            {
                RefreshEntries();
            }
            catch (Exception refreshError) when (refreshError is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine(refreshError);
            }
        }
        finally
        {
            classicOperationPending = false;
        }
    }

    private void Navigate(InputFrame input)
    {
        if (UsesClassicFullLayout)
        {
            NavigateClassicSlots(input);
            return;
        }
        if (!IsQuick && input.MenuHorizontal != 0)
        {
            ConfirmOverwrite = false;
            Message = IsTransferring ? TransferPrompt() : null;
            SelectBank(Math.Clamp(Bank + Math.Sign(input.MenuHorizontal), 0, PlayerSaveStore.BankCount - 1));
            return;
        }
        (int Page, int Selection) previous = (Page, Selection);
        if (input.MenuPage != 0)
        {
            int nextPage = Math.Clamp(Page + Math.Sign(input.MenuPage), 0, PageCount - 1);
            Selection = Math.Min(nextPage * PageCapacity + Selection % PageCapacity, Math.Max(0, Entries.Count - 1));
        }
        else
        {
            Selection = Math.Clamp(Selection + Math.Sign(input.MenuVertical), 0, Math.Max(0, Entries.Count - 1));
        }
        Page = Selection / PageCapacity;
        ConfirmOverwrite = false;
        Message = IsTransferring ? TransferPrompt() : null;
        if (previous != (Page, Selection))
        {
            SoundRequested?.Invoke(MenuSound.Move);
        }
    }

    private void BeginTransfer()
    {
        if (Entries.Count == 0)
        {
            return;
        }
        PlayerSaveEntry entry = Entries[Selection];
        if (!entry.CanCopy)
        {
            RejectSource(entry);
            return;
        }
        RememberCursor();
        transferSource = new MenuCursor(SelectedSlot, Bank, Page);
        if (!ChangeBank(Bank == 0 ? 1 : 0))
        {
            transferSource = null;
            return;
        }
        ConfirmOverwrite = false;
        Message = TransferPrompt();
        SoundRequested?.Invoke(MenuSound.Confirm);
    }

    private bool ChangeBank(int bank, bool classicFolder = false)
    {
        try
        {
            if (BeforeBankChange?.Invoke(bank) == false)
            {
                Message = null;
                SoundRequested?.Invoke(MenuSound.Cancel);
                return false;
            }
            int row = Selection % PageCapacity;
            int page = Math.Min(Page, (store.BankSize(bank) - 1) / PageCapacity);
            IReadOnlyList<PlayerSaveEntry> nextEntries = store.ReadEntries(bank, Mode == PlayerSaveMenuMode.Load && !IsTransferring && !UsesClassicFullLayout);
            int fallback = classicFolder ? ClassicInitialSlot(nextEntries, bank) : store.FirstSlot(bank) + page * PageCapacity + row;
            int slot = classicFolder && Entries.Count > 0 && bank == Bank ? SelectedSlot : rememberedSlots.GetValueOrDefault((Mode, bank), fallback);
            RememberCursor();
            Bank = bank;
            SetEntries(nextEntries);
            SetSelectedSlot(slot);
            return true;
        }
        catch (Exception exception)
        {
            ReportFailure(() => SystemText("save.changebank.bank.selection", "Bank selection"), exception);
            return false;
        }
    }

    private string TransferPrompt()
    {
        return FormatSystemText("save.transferprompt.copy.choose.a.destination", "Copy {0}: choose a destination.", SlotLabel(TransferSource!.Value));
    }

    private void RestoreTransferSource()
    {
        MenuCursor source = transferSource!;
        transferSource = null;
        Bank = source.Bank;
        Page = source.Page;
        ConfirmOverwrite = false;
        RefreshEntries();
        SetSelectedSlot(source.Slot);
    }

    private void RejectSource(PlayerSaveEntry entry)
    {
        SetSystemMessage(() => entry.DetailsSystemId == "save.slot.empty" ? SystemText("save.rejectsource.this.slot.is.empty", "This slot is empty.") : LocalizeEntry(entry).Details);
        SoundRequested?.Invoke(UsesClassicFullLayout ? MenuSound.Error : MenuSound.Cancel);
    }

    private string ModeLabel() => Mode switch
    {
        PlayerSaveMenuMode.Save => SystemText("save.operation.save", "Save"),
        PlayerSaveMenuMode.Load => SystemText("save.operation.load", "Load"),
        PlayerSaveMenuMode.QuickSave => SystemText("save.operation.quick-save", "Quick save"),
        PlayerSaveMenuMode.QuickLoad => SystemText("save.operation.quick-load", "Quick load"),
        PlayerSaveMenuMode.CompletedSource => SystemText("ngplus.title", "New Game+"),
        PlayerSaveMenuMode.SaveCompleted => SystemText("ngplus.save", "Save Completed Game"),
        _ => throw new InvalidOperationException("Unknown save operation.")
    };

    private void ReportFailure(Func<string> readAction, Exception exception, MenuSound cue = MenuSound.Cancel)
    {
        ConfirmOverwrite = false;
        if (exception is GameSetupException setup)
        {
            Message = setup.MenuMessage;
            Console.Error.WriteLine(setup.Message);
        }
        else
        {
            SetSystemMessage(() => FormatSystemText("save.reportfailure.failed", "{0} failed: {1}", readAction(), exception.Message));
            Console.Error.WriteLine(exception);
        }
        SoundRequested?.Invoke(cue);
    }

    private void RefreshEntries()
    {
        SetEntries(Mode switch
        {
            PlayerSaveMenuMode.CompletedSource => store.ReadCompletedEntries(),
            PlayerSaveMenuMode.SaveCompleted => store.ReadEntries(0, false),
            PlayerSaveMenuMode.QuickLoad => store.ReadRecentEntries(),
            PlayerSaveMenuMode.QuickSave => [new PlayerSaveEntry(0, "New Quick Save", null, "Create a rotating quick save.", false) { DetailsSystemId = "save.slot.create-quick" }],
            _ => store.ReadEntries(Bank, Mode == PlayerSaveMenuMode.Load && !IsTransferring && !UsesClassicFullLayout)
        });
        Selection = Math.Clamp(Selection, 0, Math.Max(0, Entries.Count - 1));
        Page = Selection / PageCapacity;
    }

    private void SetEntries(IReadOnlyList<PlayerSaveEntry> entries)
    {
        Entries = entries;
        EntriesRevision++;
        LargestPortraitCount = entries.Select(entry => entry.PartyPortraits.Count).DefaultIfEmpty(0).Max();
    }

    private void SetSelectedSlot(int slot)
    {
        Selection = 0;
        for (int index = 0; index < Entries.Count; index++)
        {
            if (Entries[index].Slot == slot)
            {
                Selection = index;
                break;
            }
        }
        Page = Selection / PageCapacity;
    }

    private void RememberCursor()
    {
        if (!IsQuick && !IsTransferring && (!UsesClassicFullLayout || Entries.Count > 0))
        {
            rememberedSlots[(Mode, Bank)] = SelectedSlot;
            rememberedBanks[Mode] = Bank;
        }
    }

    private sealed record MenuCursor(int Slot, int Bank, int Page);
}
