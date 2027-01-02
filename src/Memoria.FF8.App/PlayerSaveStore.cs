using System.Collections.Concurrent;
using Memoria.FF7.Runtime;
using System.Globalization;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record PlayerSaveEntry(int Slot, string Label, DateTime? SavedAt, string Details, bool CanLoad)
{
    internal bool CanCopy { get; init; } = CanLoad;
    internal bool IsCompletedGame { get; init; }
    internal SessionGame? ActiveGame { get; init; }
    internal string? DetailsSystemId { get; init; }
    internal string? DetailsError { get; init; }
    internal Func<string?>? ReadLocation { get; init; }
    internal string? SourcePath { get; init; }
    internal SceneKind? Scene { get; init; }
    internal int FieldId { get; init; }
    internal string FieldName { get; init; } = "";
    public DateTime? SavedAtUtc { get; init; }
    public DateTimeOffset? SavedLocalAt { get; init; }
    public TimeSpan? PlayTime { get; init; }
    public IReadOnlyList<int> PartyPortraits { get; init; } = [];
    public SaveBlockPreview? ClassicPreview { get; init; }
    public string SavedAtText => (SavedLocalAt?.DateTime ?? SavedAt)?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "";
    public string PlayTimeText => PlayTime is { } time ? FormattableString.Invariant($"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}") : "--:--:--";
}

internal sealed record QuickSaveCleanupResult(int Removed, int Remaining, string? Error)
{
    public string Message => Error is not null ? $"Quick-save limit saved. Removed {Removed} quick saves; {Remaining} still need cleanup. {Error}" : Remaining > 0 ? $"Quick-save limit saved. {Remaining} older quick saves remain pending cleanup." : "Quick-save limit saved.";
}

/// <summary>Player saves have their own namespace; configured checkpoints are never menu targets.</summary>
internal sealed partial class PlayerSaveStore
{
    public const int BankCount = 3;
    public const int MemoriaSlotCount = 100;
    public const int OriginalSlotsPerBank = 30;
    public const int SlotCount = MemoriaSlotCount;
    public const int TotalSlotCount = MemoriaSlotCount + 2 * OriginalSlotsPerBank;
    public const int DefaultQuickSaveCount = 9;
    public static string DefaultDirectory => Memoria.FF8.Platform.ApplicationPaths.Current.Saves;
    private readonly string directory;
    private readonly string researchCheckpoint;
    private readonly Func<GameState, string?>? locationName;
    private readonly Func<string, GameState>? loadOriginal;
    private readonly Func<string, GameState>? loadMemoria;
    private const int MaximumCachedEntries = 512;
    private readonly ConcurrentDictionary<string, CachedSaveEntry> entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly object cacheGate = new();
    private int quickSaveCount = DefaultQuickSaveCount;

    public PlayerSaveStore(string researchCheckpoint, string? directory = null, Func<GameState, string?>? locationName = null, string? originalDirectory = null, Func<string, GameState>? loadOriginal = null, bool discoverOriginalSaves = true, Func<string, GameState>? loadMemoria = null, string? gameDirectory = null, SessionGame game = SessionGame.Ff8, string? ff7ResourceLanguage = null)
    {
        Game = game;
        this.gameDirectory = gameDirectory;
        this.ff7ResourceLanguage = ff7ResourceLanguage;
        legacyDirectory = game == SessionGame.Ff7 ? Path.GetFullPath(directory ?? DefaultDirectory) : null;
        string root = Path.GetFullPath(directory ?? DefaultDirectory);
        this.directory = game == SessionGame.Ff7 ? Path.Combine(root, "ff7") : root;
        this.researchCheckpoint = Path.GetFullPath(researchCheckpoint);
        this.locationName = locationName;
        this.loadOriginal = loadOriginal;
        this.loadMemoria = loadMemoria;
        OriginalDirectoryCandidates = [];
        if (discoverOriginalSaves)
        {
            OriginalDirectoryCandidates = game == SessionGame.Ff7 ? OriginalSaveLocation.FindFf7Candidates(gameDirectory) : OriginalSaveLocation.FindCandidates(gameDirectory: gameDirectory);
        }
        OriginalDirectory = originalDirectory is not null ? ValidateOriginalDirectory(originalDirectory) : OriginalDirectoryCandidates.Count == 1 ? OriginalDirectoryCandidates[0] : null;
    }

    public void SetQuickSaveCount(int count)
    {
        if (count < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }
        quickSaveCount = count;
    }

    internal int QuickSaveCount => quickSaveCount;

    public int PreviewQuickSaveCount(int count)
    {
        if (count < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }
        List<QuickSaveFile> files = FindQuickSaves(ownedOnly: true);
        QuickSaveFile[] obsolete = count > quickSaveCount ? [] : files.Skip(count).Where(file => !IsCompletedPath(file.Path)).ToArray();
        ValidateRemoval(obsolete);
        return obsolete.Length;
    }

    public QuickSaveCleanupResult CommitQuickSaveCount(int count, int confirmedRemovalCount, Action persist)
    {
        if (count < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }
        List<QuickSaveFile> files = FindQuickSaves(ownedOnly: true);
        QuickSaveFile[] obsolete = count > quickSaveCount ? [] : files.Skip(count).Where(file => !IsCompletedPath(file.Path)).ToArray();
        ValidateRemoval(obsolete);
        if (obsolete.Length != confirmedRemovalCount)
        {
            throw new InvalidOperationException("The quick-save list changed. Review the number to remove again.");
        }
        persist();
        SetQuickSaveCount(count);
        int removed = 0;
        foreach (QuickSaveFile file in obsolete)
        {
            try
            {
                if (!IsCompletedPath(file.Path))
                {
                    File.Delete(file.Path);
                    entries.TryRemove(file.Path, out _);
                    removed++;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return new QuickSaveCleanupResult(removed, obsolete.Length - removed, exception.Message);
            }
        }
        return new QuickSaveCleanupResult(removed, obsolete.Count(file => File.Exists(file.Path) && !IsCompletedPath(file.Path)), null);
    }

    public string GetPath(int slot)
    {
        if (Game == SessionGame.Ff9)
        {
            return GetFf9Path(slot);
        }
        if (GetAutoSaveKind(slot) is { } kind)
        {
            string autoSavePath = AutoSavePath(kind, slot);
            ValidatePath(autoSavePath);
            return autoSavePath;
        }
        if (slot > MaximumSlot)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        string path = slot switch
        {
            0 => FindQuickSaves().FirstOrDefault()?.Path ?? Path.Combine(directory, "quick.json"),
            int.MinValue => ResolveMemoriaReadPath("quick.json"),
            < 0 => ResolveMemoriaReadPath("quick-" + (-slot).ToString("D10", CultureInfo.InvariantCulture) + ".json"),
            > MemoriaSlotCount => Game == SessionGame.Ff7 ? GetFf7OriginalPath(slot) : GetOriginalPath(slot),
            _ => ResolveMemoriaReadPath($"slot-{slot:00}.json")
        };
        ValidatePath(path);
        return path;
    }

    public static string GetLabel(int slot)
    {
        if (GetAutoSaveKind(slot) is { } kind)
        {
            return AutoSaveLabel(kind);
        }
        if (slot > TotalSlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        if (slot <= 0)
        {
            return "Quick Save";
        }
        int bank = GetBank(slot);
        return bank == 0 ? $"Memoria, Slot {slot:00}" : $"ORIGINAL FF8 {(bank == 1 ? "I" : "II")}, Slot {slot - GetFirstSlot(bank) + 1:00}";
    }

    public bool ContainsPath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        return IsInDirectory(fullPath, directory) || legacyDirectory is not null && IsInDirectory(fullPath, legacyDirectory) && File.Exists(fullPath) && IsCurrentWorldSave(fullPath) || OriginalDirectory is { } original && IsInDirectory(fullPath, original);
    }

    public static bool RequiresMemoriaFormat(GameState state, bool allowGuardianForceProjection = false)
    {
        return state.Ff8Completion is not null || state.CompletedGame is not null || state.NewGamePlus is not null || state.NewGamePlusRewards is not null || RequiresMemoriaBattleRoster(state) || state.GameplayPreferences.ChocoboWorldMode is not null || state.ChocoboRewards.HasState || (!allowGuardianForceProjection && state.CharacterVitals?.GuardianForceRequiresMemoriaFormat == true) || state.GameplayPreferences.LimitOncePerTurn || state.GameplayPreferences.InvincibilityOncePerBattle || state.GameplayPreferences.SelphieCardSlots || state.GameplayPreferences.WeaponMagazineRequired || state.GameplayPreferences.WeaponUpgradeOrder || state.WeaponRecipes?.ObtainedWeaponsBits is > 0 || state.WeaponRecipes?.MagazineRecipeBits is > 0 || state.GameplayPreferences.CardModOnce || !state.RefinedCardIds.IsEmpty || state.GameplayPreferences.DrawOncePerSpell || state.GameplayPreferences.Difficulty.RequiresMemoriaSave() || state.CharacterVitals?.MagicSystem.RequiresMemoriaFormat == true || state.GameplayPreferences.SharedMagicStock || state.GameplayPreferences.InfiniteMagic || state.GameplayPreferences.GuardianFormsEnabled || state.PendingGameplayPreferences is not null;
    }

    internal static void ValidateOriginalBattleRoster(GameState state)
    {
        if (RequiresMemoriaBattleRoster(state))
        {
            throw new NotSupportedException("The original FFVIII save format cannot retain selected additional battle party members. Clear the additional selection before exporting. Choose a Memoria slot to preserve it.");
        }
    }

    private static bool RequiresMemoriaBattleRoster(GameState state) => state.CharacterVitals?.AdditionalCombatParty is { Length: > 0 };

    public void Save(int slot, GameSession session, Action<GameState>? validateContinuation = null, NativeCharacterVitals? targetSource = null, bool allowGuardianForceLoss = false, short? originalPlaceId = null, Func<string, Action<GameState>?, DateTime?, GameState>? writeGameplay = null, bool combinedSession = false, bool allowBattleLoadoutLoss = false, OriginalChocoboWorldExport? reviewedChocobo = null)
    {
        if (Game != SessionGame.Ff8)
        {
            throw new InvalidOperationException("Use the FFVII save contract in the FFVII world.");
        }
        if (slot < 0 || slot > TotalSlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        if (combinedSession && slot > MemoriaSlotCount)
        {
            throw new NotSupportedException("Combined world saves require Memoria format. Original FFVIII saves cannot preserve FFVII progress and appearance mappings.");
        }
        if (session.State.Scene == SceneKind.Title)
        {
            throw new InvalidOperationException("Start or load a game before saving.");
        }
        if (slot > MemoriaSlotCount)
        {
            ValidateOriginalBattleRoster(session.State);
        }
        if (slot != 0)
        {
            string target = GetPath(slot);
            if (slot > MemoriaSlotCount)
            {
                GameState snapshot = session.PrepareSnapshot();
                if (allowGuardianForceLoss && targetSource is null)
                {
                    throw new InvalidOperationException("Reviewed GF conversion requires the target game's source definitions.");
                }
                if (originalPlaceId.HasValue && targetSource is null)
                {
                    throw new InvalidOperationException("Original world preview projection requires target game definitions.");
                }
                OriginalChocoboWorldExport chocobo = reviewedChocobo ?? PrepareOriginalChocoboWorldExport(snapshot, target);
                if (reviewedChocobo is null && chocobo.Losses.Count != 0)
                {
                    throw new NotSupportedException("Review Chocobo World conversion before saving to this original FFVIII slot.");
                }
                snapshot = chocobo.Project(snapshot, target);
                byte[] bytes = targetSource is null ? NativePcSaveConverter.Export(snapshot) : NativePcSaveConverter.Export(snapshot, targetSource, allowGuardianForceLoss, originalPlaceId, allowBattleLoadoutLoss);
                SaveOriginal(target, bytes, validateContinuation, refreshPreview: true, reviewedChocobo: chocobo);
            }
            else
            {
                WriteMemoria(target, session, validateContinuation, null, writeGameplay);
            }
            entries.TryRemove(target, out _);
            return;
        }
        List<QuickSaveFile> files = FindQuickSaves(ownedOnly: true);
        int sequence = files.Where(file => file.Slot != int.MinValue).Select(file => -file.Slot).DefaultIfEmpty(0).Max();
        if (sequence == int.MaxValue)
        {
            throw new InvalidOperationException("The quick save sequence is exhausted.");
        }
        string path = NextQuickPath(sequence);
        ValidatePath(path);
        QuickSaveFile[] obsolete = files.Skip(quickSaveCount - 1).Where(file => !IsCompletedPath(file.Path)).ToArray();
        ValidateRemoval(obsolete);
        DateTime savedAt = DateTime.UtcNow;
        if (files.Count > 0 && files[0].SavedAtUtc >= savedAt)
        {
            savedAt = files[0].SavedAtUtc.AddMilliseconds(1);
        }
        WriteMemoria(path, session, validateContinuation, savedAt, writeGameplay);
        entries.TryRemove(path, out _);
        foreach (QuickSaveFile file in obsolete)
        {
            if (!IsCompletedPath(file.Path))
            {
                File.Delete(file.Path);
                entries.TryRemove(file.Path, out _);
            }
        }
    }

    private void WriteMemoria(string path, GameSession session, Action<GameState>? validateContinuation, DateTime? savedAtUtc, Func<string, Action<GameState>?, DateTime?, GameState>? writeGameplay)
    {
        string? revision = ValidateCompletedOverwrite(path);
        string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (writeGameplay is not null)
            {
                _ = writeGameplay(staging, validateContinuation, savedAtUtc);
            }
            else
            {
                session.Save(staging, compact: true, validateContinuation: validateContinuation, savedAtUtc: savedAtUtc);
            }
            PublishReviewed(staging, path, revision);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    public GameState Load(int slot)
    {
        if (Game != SessionGame.Ff8)
        {
            throw new InvalidOperationException("Use the FFVII load contract in the FFVII world.");
        }
        string path = GetPath(slot);
        return IsOriginalSlot(slot) ? LoadOriginal(path) : LoadPath(path);
    }

    public IReadOnlyList<PlayerSaveEntry> ReadQuickEntries()
    {
        List<QuickSaveFile> files = FindQuickSaves(includeEntries: true);
        var entries = new List<PlayerSaveEntry>(files.Count);
        for (int index = 0; index < files.Count; index++)
        {
            QuickSaveFile file = files[index];
            int slot = index == 0 ? 0 : file.Slot;
            entries.Add(file.Entry! with { Slot = slot, Label = SlotLabel(slot) });
        }
        return entries;
    }

    public IReadOnlyList<PlayerSaveEntry> ReadEntries(bool includeQuick)
    {
        return ReadEntries(0, includeQuick);
    }

    public IReadOnlyList<PlayerSaveEntry> ReadEntries(int bank, bool includeQuick, bool recoverOriginals = true)
    {
        if (Game == SessionGame.Ff9)
        {
            return ReadFf9Entries(bank, includeQuick);
        }
        var entries = new List<PlayerSaveEntry>();
        int firstSlot = FirstSlot(bank);
        if (Game == SessionGame.Ff7 && bank != 0 && OriginalDirectory is not null)
        {
            return ReadFf7BankEntries(firstSlot, BankSize(bank));
        }
        if (includeQuick && bank == 0)
        {
            entries.AddRange(ReadRecentEntries());
        }
        for (int slot = firstSlot; slot < firstSlot + BankSize(bank); slot++)
        {
            if (bank != 0 && OriginalDirectory is null)
            {
                entries.Add(new PlayerSaveEntry(slot, GetLabel(slot), null, "Choose the original FF8 save folder.", false) { DetailsSystemId = "save.slot.choose-original-folder" });
            }
            else
            {
                entries.Add(ReadEntry(slot, bank == 0 ? ResolveMemoriaReadPath($"slot-{slot:00}.json") : GetOriginalPath(slot), null, out _, recoverOriginals));
            }
        }
        return includeQuick && bank == 0 ? entries.OrderByDescending(entry => entry.SavedAtUtc.HasValue).ThenByDescending(entry => entry.SavedAtUtc).ThenBy(entry => entry.Slot > 0 ? entry.Slot : 0).ToArray() : entries;
    }

    private PlayerSaveEntry ReadEntry(int slot, string path, DateTime? savedAt)
    {
        return ReadEntry(slot, path, savedAt, out _);
    }

    private PlayerSaveEntry ReadEntry(int slot, string path, DateTime? savedAt, out bool matchesWorld, bool recoverOriginals = true)
    {
        string label = SlotLabel(slot);
        bool original = IsOriginalSlot(slot);
        matchesWorld = Game != SessionGame.Ff7 || IsInDirectory(path, directory);
        DateTime? savedAtUtc = savedAt?.ToUniversalTime();
        try
        {
            ValidatePath(path);
            if (original && recoverOriginals)
            {
                OriginalSavePublication.Recover(Path.GetDirectoryName(path)!);
            }
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                entries.TryRemove(path, out _);
                return new PlayerSaveEntry(slot, label, null, "Empty", false) { DetailsSystemId = "save.slot.empty" };
            }
            using FileStream? source = original ? null : File.OpenRead(path);
            VerifiedFileRevision? revision = source is null ? null : VerifiedFileRevision.Capture(source);
            savedAtUtc = revision is null ? file.LastWriteTimeUtc : new DateTime(revision.ModifiedTicks, DateTimeKind.Utc);
            savedAt ??= savedAtUtc.Value.ToLocalTime();
            long length = revision?.Length ?? file.Length;
            if (entries.TryGetValue(path, out CachedSaveEntry? cached) && cached.Length == length && cached.ModifiedUtc == savedAtUtc && cached.Revision == revision)
            {
                matchesWorld = cached.MatchesWorld;
                return cached.Entry with { Slot = slot, Label = label, SavedAt = savedAt, SavedAtUtc = savedAtUtc };
            }
            PlayerSaveEntry entry;
            SaveSummary? summary = null;
            bool cacheable = true;
            try
            {
                CombinedSessionSave? combined = source is null ? null : CrossoverSaveAdapter.ReadEnvelope(source);
                matchesWorld = MatchesWorld(combined);
                if (combined?.Ff7 is not null && (Game == SessionGame.Ff7 || !matchesWorld))
                {
                    entry = ReadFf7Summary(slot, label, savedAt, savedAtUtc, combined);
                }
                else
                {
                    summary = source is null ? ReadOriginalSummary(path) : combined is null ? GameSession.ReadSummary(source) : GameplaySaveCodec.CreateSummary(CrossoverSaveAdapter.ReadFf8(combined));
                    cacheable = summary is not null || source is null || OperatingSystem.IsWindows() || Game != SessionGame.Ff8 || loadMemoria is null;
                    GameState state = summary?.ToLocationState() ?? ReadLegacySummaryState(source, path);
                    if (state.Scene == SceneKind.Title && state.CompletedGame is null && summary?.IsCompletedGame != true)
                    {
                        throw new InvalidDataException("This save contains no active game.");
                    }
                    GameState locationState = summary?.ToLocationState() ?? new GameState { Scene = state.Scene, FieldId = state.FieldId, FieldName = state.FieldName, EventState = state.EventState, World = state.World is { } world ? new WorldState { X = world.X, Z = world.Z } : null };
                    string location = locationName?.Invoke(locationState) ?? "Unavailable";
                    SaveSummary display = summary ?? SaveSummary.Capture(state);
                    NativePlaytimeState? playtime = display.Playtime;
                    entry = new PlayerSaveEntry(slot, label, savedAt, Game == SessionGame.Ff7 ? "FFVIII · " + location : location, Game == SessionGame.Ff8)
                    {
                        ActiveGame = SessionGame.Ff8,
                        SourcePath = path,
                        Scene = locationState.Scene,
                        FieldId = locationState.FieldId,
                        FieldName = locationState.FieldName,
                        ReadLocation = Game == SessionGame.Ff8 ? () => locationName?.Invoke(locationState) : null,
                        SavedAtUtc = savedAtUtc,
                        SavedLocalAt = summary?.SavedLocalAt,
                        PlayTime = playtime is not null ? TimeSpan.FromSeconds(playtime.Seconds) : null,
                        PartyPortraits = display.PartyPortraits,
                        ClassicPreview = display.ClassicPreview,
                        IsCompletedGame = summary?.IsCompletedGame ?? state.CompletedGame is not null
                    };
                }
            }
            catch (Exception exception) when (IsUnavailable(exception))
            {
                entry = new PlayerSaveEntry(slot, label, savedAt, "Unavailable: " + exception.Message, false) { DetailsSystemId = "save.slot.unavailable", DetailsError = exception.Message, SavedAtUtc = savedAtUtc, SavedLocalAt = summary?.SavedLocalAt };
            }
            // The Windows read handle denies writes and replacement for the entire summary read.
            if (!OperatingSystem.IsWindows() && source is not null && VerifiedFileRevision.Capture(source) != revision)
            {
                throw new IOException("The save changed while reading its menu details. Refresh the list.");
            }
            if (cacheable)
            {
                lock (cacheGate)
                {
                    if (entries.Count >= MaximumCachedEntries && !entries.ContainsKey(path))
                    {
                        entries.Clear();
                    }
                    entries[path] = new CachedSaveEntry(length, savedAtUtc.Value, revision, matchesWorld, entry);
                }
            }
            return entry;
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            return new PlayerSaveEntry(slot, label, savedAt, "Unavailable: " + exception.Message, false) { DetailsSystemId = "save.slot.unavailable", DetailsError = exception.Message, SavedAtUtc = savedAtUtc };
        }
    }

    private GameState ReadLegacySummaryState(FileStream? source, string path)
    {
        if (source is null || Game == SessionGame.Ff8 && loadMemoria is not null)
        {
            return Game == SessionGame.Ff8 ? LoadPath(path) : GameSession.Load(path);
        }
        source.Position = 0;
        return GameSession.Load(source);
    }

    private GameState LoadPath(string path)
    {
        if (!IsCurrentWorldSave(path))
        {
            throw new InvalidDataException("Switch to the save's game world before loading it.");
        }
        GameState state = loadMemoria is null ? GameSession.Load(path) : loadMemoria(path);
        if (state.Scene == SceneKind.Title && state.CompletedGame is null)
        {
            throw new InvalidDataException("This save contains no active game.");
        }
        return state;
    }

    private List<QuickSaveFile> FindQuickSaves(bool includeEntries = false, bool ownedOnly = false)
    {
        var files = new List<QuickSaveFile>();
        foreach (string folder in new[] { directory, legacyDirectory }.OfType<string>().Where(Directory.Exists))
        {
            string legacyPath = Path.Combine(folder, "quick.json");
            if (File.Exists(legacyPath))
            {
                files.Add(new QuickSaveFile(int.MinValue, legacyPath, includeEntries ? default : File.GetLastWriteTimeUtc(legacyPath)));
            }
            foreach (string path in Directory.EnumerateFiles(folder, "quick-*.json"))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (int.TryParse(name.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int sequence) && sequence > 0 && path.Equals(Path.Combine(folder, $"quick-{sequence:D10}.json"), StringComparison.OrdinalIgnoreCase))
                {
                    files.Add(new QuickSaveFile(-sequence, path, includeEntries ? default : File.GetLastWriteTimeUtc(path)));
                }
            }
        }
        // A combined save is loadable from another world, but retention is owned by the writing bank.
        IEnumerable<QuickSaveFile> selected = includeEntries ? files.Select(ReadQuickFile).OfType<QuickSaveFile>() : files.Where(file => IsCurrentWorldSave(file.Path, ownedOnly));
        return selected.GroupBy(file => file.Slot).Select(group => group.First()).OrderByDescending(file => file.SavedAtUtc).ThenByDescending(file => file.Slot == int.MinValue ? 0 : -file.Slot).ToList();
    }

    private QuickSaveFile? ReadQuickFile(QuickSaveFile file)
    {
        PlayerSaveEntry entry = ReadEntry(file.Slot, file.Path, null, out bool matchesWorld);
        return matchesWorld && entry.DetailsSystemId != "save.slot.empty" ? file with { SavedAtUtc = entry.SavedAtUtc ?? File.GetLastWriteTimeUtc(file.Path), Entry = entry } : null;
    }

    private string GetQuickPath(int sequence)
    {
        return Path.Combine(directory, "quick-" + sequence.ToString("D10", CultureInfo.InvariantCulture) + ".json");
    }

    private void ValidateRemoval(IEnumerable<QuickSaveFile> files)
    {
        foreach (QuickSaveFile file in files)
        {
            ValidatePath(file.Path);
        }
    }

    private void ValidatePath(string path)
    {
        if (IsCheckpointPath(path))
        {
            throw new InvalidOperationException("This player slot conflicts with the configured checkpoint. Choose another slot.");
        }
    }

    private bool IsCheckpointPath(string path)
    {
        return path.Equals(researchCheckpoint, StringComparison.OrdinalIgnoreCase) || (path + ".tmp").Equals(researchCheckpoint, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnavailable(Exception exception)
    {
        return exception is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException or NotSupportedException;
    }

    private sealed record QuickSaveFile(int Slot, string Path, DateTime SavedAtUtc, PlayerSaveEntry? Entry = null);
    private sealed record CachedSaveEntry(long Length, DateTime ModifiedUtc, VerifiedFileRevision? Revision, bool MatchesWorld, PlayerSaveEntry Entry);
}
