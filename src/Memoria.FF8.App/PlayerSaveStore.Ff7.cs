using Memoria.FF7.Resources;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed partial class PlayerSaveStore
{
    private readonly string? gameDirectory;
    private readonly string? ff7ResourceLanguage;
    private readonly string? legacyDirectory;
    internal SessionGame Game { get; }
    internal int MaximumSlot => Game is SessionGame.Ff7 or SessionGame.Ff9 ? MemoriaSlotCount + 150 : TotalSlotCount;
    internal bool IsOriginalSlot(int slot) => slot > MemoriaSlotCount && slot <= MaximumSlot;

    internal int BankSize(int bank)
    {
        ValidateBank(bank);
        return Game is SessionGame.Ff7 or SessionGame.Ff9 && bank > 0 ? 75 : GetBankSlotCount(bank);
    }

    internal int FirstSlot(int bank)
    {
        ValidateBank(bank);
        return Game is SessionGame.Ff7 or SessionGame.Ff9 && bank > 0 ? MemoriaSlotCount + (bank - 1) * 75 + 1 : GetFirstSlot(bank);
    }

    internal string SlotLabel(int slot)
    {
        if (GetAutoSaveKind(slot) is { } kind)
        {
            return AutoSaveLabel(kind);
        }
        if (Game == SessionGame.Ff9)
        {
            return slot <= 0 ? "FFIX Quick Save" : slot <= MemoriaSlotCount ? $"FFIX Memoria, Slot {slot:00}" : $"ORIGINAL FFIX {Ff9Address(slot).Bank + 1:00}, Slot {Ff9Address(slot).Index + 1:00}";
        }
        if (Game != SessionGame.Ff7)
        {
            return GetLabel(slot);
        }
        if (slot <= 0)
        {
            return "FFVII Quick Save";
        }
        return slot <= MemoriaSlotCount ? $"FFVII Memoria, Slot {slot:00}" : $"ORIGINAL FFVII {(slot - MemoriaSlotCount - 1) / 15:00}, Slot {(slot - MemoriaSlotCount - 1) % 15 + 1:00}";
    }

    private string ValidateOriginalDirectory(string path)
    {
        if (Game == SessionGame.Ff8)
        {
            return OriginalSaveLocation.ValidateDirectory(path);
        }
        string fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException("Choose an existing FFVII save folder.");
        }
        return fullPath;
    }

    private string GetFf7OriginalPath(int slot)
    {
        if (slot <= MemoriaSlotCount || slot > MaximumSlot)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        string folder = OriginalDirectory ?? throw new InvalidOperationException("Choose the original FFVII save folder first.");
        return Path.Combine(folder, $"save{(slot - MemoriaSlotCount - 1) / 15:00}.ff7");
    }

    internal Func<Ff7Installation>? ResolveFf7Installation { get; init; }

    private Ff7Installation Ff7Installation => ResolveFf7Installation?.Invoke() ?? Memoria.FF7.Resources.Ff7Installation.Discover(gameDirectory ?? throw new InvalidOperationException("Select the FINAL FANTASY VII installation first."), ff7ResourceLanguage);

    internal CombinedSessionSave LoadFf7(int slot)
    {
        EnsureFf7();
        string path = GetPath(slot);
        if (IsOriginalSlot(slot))
        {
            Ff7NativeSaveSlot native = Ff7NativeSaveBank.Decode(File.ReadAllBytes(path)).GetSlot((slot - MemoriaSlotCount - 1) % 15);
            return new CombinedSessionSave { ActiveGame = SessionGame.Ff7, Ff7 = Ff7NativeSaveCodec.Import(native, Ff7Installation) };
        }
        CombinedSessionSave saved = CrossoverSaveAdapter.ReadEnvelope(path) ?? throw new InvalidDataException("This is not an FFVII save.");
        return CrossoverSaveAdapter.SelectWorld(saved, SessionGame.Ff7);
    }

    internal void SaveFf7(int slot, CombinedSessionSave saved)
    {
        Ff7SessionSave state = ValidateFf7Save(saved);
        if (slot < 0 || slot > MaximumSlot)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        if (slot > MemoriaSlotCount)
        {
            string path = GetPath(slot);
            Ff7NativeSaveBank bank = File.Exists(path) ? Ff7NativeSaveBank.Decode(File.ReadAllBytes(path)) : Ff7NativeSaveBank.Create();
            // The original bank receives the native FFVII records and current native party.
            Ff7NativeSaveSlot native = Ff7NativeSaveCodec.Export(state, Ff7Installation);
            byte[] bytes = bank.WithSlot((slot - MemoriaSlotCount - 1) % 15, native).Encode();
            WriteFf7Bank(path, bytes);
            return;
        }
        if (slot != 0)
        {
            string path = Path.Combine(directory, $"slot-{slot:00}.json");
            ValidatePath(path);
            WriteReviewedCombined(path, saved);
            entries.TryRemove(path, out _);
            return;
        }
        List<QuickSaveFile> files = FindQuickSaves(ownedOnly: true);
        int sequence = files.Where(file => file.Slot != int.MinValue).Select(file => -file.Slot).DefaultIfEmpty(0).Max();
        if (sequence == int.MaxValue)
        {
            throw new InvalidOperationException("The quick save sequence is exhausted.");
        }
        string target = NextQuickPath(sequence);
        ValidatePath(target);
        QuickSaveFile[] obsolete = files.Skip(quickSaveCount - 1).Where(file => !IsCompletedPath(file.Path)).ToArray();
        ValidateRemoval(obsolete);
        WriteReviewedCombined(target, saved);
        if (files.Count > 0 && File.GetLastWriteTimeUtc(target) <= files[0].SavedAtUtc)
        {
            File.SetLastWriteTimeUtc(target, files[0].SavedAtUtc.AddMilliseconds(1));
        }
        foreach (QuickSaveFile file in obsolete)
        {
            if (!IsCompletedPath(file.Path))
            {
                File.Delete(file.Path);
                entries.TryRemove(file.Path, out _);
            }
        }
    }

    internal void TransferFf7(int source, int destination)
    {
        EnsureFf7();
        if (destination <= 0 || destination > MaximumSlot)
        {
            throw new ArgumentOutOfRangeException(nameof(destination));
        }
        if (source == destination)
        {
            throw new InvalidOperationException("Choose a different destination slot.");
        }
        if (IsOriginalSlot(source) && IsOriginalSlot(destination))
        {
            Ff7NativeSaveSlot native = Ff7NativeSaveBank.Decode(File.ReadAllBytes(GetPath(source))).GetSlot((source - MemoriaSlotCount - 1) % 15);
            if (native.IsEmpty || !native.ChecksumValid)
            {
                throw new InvalidDataException("The source FFVII save is empty or corrupt.");
            }
            string target = GetPath(destination);
            Ff7NativeSaveBank bank = File.Exists(target) ? Ff7NativeSaveBank.Decode(File.ReadAllBytes(target)) : Ff7NativeSaveBank.Create();
            WriteFf7Bank(target, bank.WithSlot((destination - MemoriaSlotCount - 1) % 15, native).Encode());
            return;
        }
        SaveFf7(destination, LoadFf7(source));
    }

    private void WriteFf7Bank(string path, byte[] bytes)
    {
        ValidatePath(path);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private IReadOnlyList<PlayerSaveEntry> ReadFf7BankEntries(int firstSlot, int count)
    {
        var rows = new List<PlayerSaveEntry>(count);
        for (int first = firstSlot; first < firstSlot + count; first += Ff7NativeSaveBank.SlotCount)
        {
            string path = GetFf7OriginalPath(first);
            DateTime? savedUtc = null;
            Ff7NativeSaveBank? bank = null;
            string? error = null;
            try
            {
                ValidatePath(path);
                if (File.Exists(path))
                {
                    using FileStream source = File.OpenRead(path);
                    savedUtc = File.GetLastWriteTimeUtc(source.SafeFileHandle);
                    if (source.Length != Ff7NativeSaveBank.FileSize)
                    {
                        throw new InvalidDataException("Expected a classic PC FFVII save bank with fifteen slots.");
                    }
                    byte[] data = new byte[Ff7NativeSaveBank.FileSize];
                    source.ReadExactly(data);
                    bank = Ff7NativeSaveBank.Decode(data);
                }
            }
            catch (Exception failure) when (IsUnavailable(failure))
            {
                error = failure.Message;
            }
            for (int index = 0; index < Ff7NativeSaveBank.SlotCount; index++)
            {
                rows.Add(ReadFf7BankEntry(first + index, index, bank, savedUtc, error));
            }
        }
        return rows;
    }

    private PlayerSaveEntry ReadFf7BankEntry(int slot, int index, Ff7NativeSaveBank? bank, DateTime? savedUtc, string? error)
    {
        string label = SlotLabel(slot);
        try
        {
            if (error is null)
            {
                Ff7NativeSaveSlot? native = bank?.GetSlot(index);
                if (native is null || native.IsEmpty)
                {
                    return new(slot, label, null, "Empty", false) { DetailsSystemId = "save.slot.empty" };
                }
                if (!native.ChecksumValid)
                {
                    throw new InvalidDataException("The FFVII slot checksum is invalid.");
                }
                bool japanese = ff7ResourceLanguage == "ja";
                return new(slot, label, savedUtc?.ToLocalTime(), native.ReadLocation(japanese) + " · " + native.ReadName(japanese) + (native.Module == 1 ? "" : " · Native import for this game module is unsupported."), native.Module == 1) { CanCopy = true, ActiveGame = SessionGame.Ff7, SavedAtUtc = savedUtc, PlayTime = TimeSpan.FromSeconds(native.ElapsedSeconds) };
            }
        }
        catch (Exception failure) when (IsUnavailable(failure))
        {
            error = failure.Message;
        }
        return new(slot, label, savedUtc?.ToLocalTime(), "Unavailable: " + error, false) { DetailsSystemId = "save.slot.unavailable", DetailsError = error };
    }

    private PlayerSaveEntry ReadFf7Summary(int slot, string label, DateTime? savedAt, DateTime? savedAtUtc, CombinedSessionSave saved)
    {
        Ff7SessionSave state = saved.Ff7!;
        string location = state.World is null ? state.FieldName : "World map";
        Ff7ClockState clock = state.Progress.Clock ?? Ff7NativeClock.RestoreRecorded(new(state.Vm.PersistentVariables, new byte[256]));
        string party = string.Join(", ", state.Progress.Party.Where(id => id != 255).Select(id => state.Progress.Characters.FirstOrDefault(character => character.Id == id)?.Name).OfType<string>());
        return new(slot, label, savedAt, $"FFVII · {location}" + (party.Length > 0 ? $" · {party}" : ""), Game == SessionGame.Ff7)
        {
            ActiveGame = SessionGame.Ff7,
            SavedAtUtc = savedAtUtc,
            PlayTime = TimeSpan.FromSeconds(clock.ElapsedSeconds)
        };
    }

    private void EnsureFf7()
    {
        if (Game != SessionGame.Ff7)
        {
            throw new InvalidOperationException("Switch to the FFVII world before accessing its save bank.");
        }
    }

    private Ff7SessionSave ValidateFf7Save(CombinedSessionSave saved)
    {
        EnsureFf7();
        saved.Validate();
        if (saved.ActiveGame != SessionGame.Ff7 || saved.Ff7 is null)
        {
            throw new InvalidDataException("Only the current FFVII world can be saved in the FFVII bank.");
        }
        return saved.Ff7;
    }

    private string ResolveMemoriaReadPath(string name)
    {
        string current = Path.Combine(directory, name);
        if (!File.Exists(current) && legacyDirectory is not null)
        {
            string legacy = Path.Combine(legacyDirectory, name);
            if (File.Exists(legacy) && IsCurrentWorldSave(legacy))
            {
                return legacy;
            }
        }
        return current;
    }

    private string NextQuickPath(int sequence)
    {
        while (sequence < int.MaxValue)
        {
            string path = GetQuickPath(++sequence);
            if (!File.Exists(path))
            {
                return path;
            }
        }
        throw new InvalidOperationException("The quick save sequence is exhausted.");
    }

    private bool MatchesWorld(CombinedSessionSave? saved)
    {
        if (Game == SessionGame.Ff7)
        {
            return saved?.Ff7 != null;
        }
        return saved == null || saved.HasWorld(Game) && saved.Ff8PayloadFormat == CrossoverSaveAdapter.Ff8Codec;
    }

    private bool IsCurrentWorldSave(string path, bool ownedOnly = false)
    {
        try
        {
            CombinedSessionSave? saved = CrossoverSaveAdapter.ReadEnvelope(path);
            return MatchesWorld(saved) && (!ownedOnly || IsInDirectory(path, directory) || saved?.ActiveGame == Game);
        }
        catch (Exception error) when (IsUnavailable(error))
        {
            return Game != SessionGame.Ff7 || IsInDirectory(path, directory);
        }
    }
}
