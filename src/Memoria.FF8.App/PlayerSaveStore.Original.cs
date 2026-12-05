using System.Buffers.Binary;
using Memoria.FF7.Runtime;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class PlayerSaveStore
{
    public string? OriginalDirectory { get; private set; }
    public IReadOnlyList<string> OriginalDirectoryCandidates { get; }
    private bool? managedOriginalRemastered;

    public void SetOriginalDirectory(string path)
    {
        OriginalDirectory = ValidateOriginalDirectory(path);
        managedOriginalRemastered = null;
        entries.Clear();
    }

    internal void OpenManagedOriginalDirectory()
    {
        bool remastered = Game == SessionGame.Ff8 && gameDirectory is not null && GamePlatformContextResolver.Resolve(gameDirectory).ResourceEdition == GameDataEdition.Remastered;
        string path = Game == SessionGame.Ff7 ? Path.Combine(directory, "original") : Path.Combine(directory, "ff8-original", remastered ? "remastered" : "classic");
        Directory.CreateDirectory(path);
        SetOriginalDirectory(path);
        managedOriginalRemastered = remastered;
    }

    internal OriginalChocoboWorldExport PrepareOriginalChocoboWorldExport(GameState snapshot, string destination)
    {
        return OriginalChocoboWorldExport.Prepare(snapshot, destination, gameDirectory, managedOriginalRemastered);
    }

    public static int GetBank(int slot)
    {
        if (slot > TotalSlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        return slot <= MemoriaSlotCount ? 0 : 1 + (slot - MemoriaSlotCount - 1) / OriginalSlotsPerBank;
    }

    public static int GetFirstSlot(int bank)
    {
        ValidateBank(bank);
        return bank == 0 ? 1 : MemoriaSlotCount + (bank - 1) * OriginalSlotsPerBank + 1;
    }

    public static int GetBankSlotCount(int bank)
    {
        ValidateBank(bank);
        return bank == 0 ? MemoriaSlotCount : OriginalSlotsPerBank;
    }

    public void Transfer(int sourceSlot, int destinationSlot, Action<GameState>? validateContinuation = null, NativeCharacterVitals? targetSource = null, bool allowGuardianForceLoss = false, GameState? reviewedSource = null, short? originalPlaceId = null, Func<GameState, string, Action<GameState>?, GameState>? writeGameplay = null, bool allowBattleLoadoutLoss = false, OriginalChocoboWorldExport? reviewedChocobo = null)
    {
        if (Game != SessionGame.Ff8)
        {
            throw new InvalidOperationException("Use the FFVII transfer contract in the FFVII world.");
        }
        if (destinationSlot <= 0 || destinationSlot > TotalSlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(destinationSlot));
        }
        string source = GetPath(sourceSlot);
        string destination = GetPath(destinationSlot);
        if (source.Equals(destination, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Choose a different destination slot.");
        }
        bool originalSource = IsOriginalSlot(sourceSlot);
        bool originalDestination = IsOriginalSlot(destinationSlot);
        if (!originalSource && originalDestination)
        {
            CrossoverSaveAdapter.EnsureOriginalExportAllowed(source);
        }
        if (originalSource && originalDestination)
        {
            OriginalSavePublication.Recover(Path.GetDirectoryName(source)!);
            SaveOriginal(destination, File.ReadAllBytes(source), validateContinuation);
        }
        else
        {
            if (reviewedSource is not null && (originalSource || !originalDestination))
            {
                throw new InvalidOperationException("A reviewed conversion state is supported only when copying a Memoria save to original FF8.");
            }
            if (!originalSource && !originalDestination)
            {
                CopyMemoria(source, destination, validateContinuation);
            }
            else
            {
                GameState state = reviewedSource ?? Load(sourceSlot);
                if (!originalDestination && writeGameplay is not null)
                {
                    WriteMemoria(destination, new GameSession(state), validateContinuation, null, (path, validate, timestamp) => writeGameplay(state, path, validate));
                }
                else
                {
                    Save(destinationSlot, new GameSession(state), validateContinuation, targetSource, allowGuardianForceLoss, originalPlaceId, allowBattleLoadoutLoss: allowBattleLoadoutLoss, reviewedChocobo: reviewedChocobo);
                }
            }
        }
        entries.TryRemove(destination, out _);
    }

    private void CopyMemoria(string source, string destination, Action<GameState>? validateContinuation)
    {
        if (!IsCurrentWorldSave(source))
        {
            throw new InvalidDataException("Switch to the save's game world before copying it.");
        }
        string? revision = ValidateCompletedOverwrite(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool temporaryCreated = false;
        try
        {
            using (FileStream input = File.OpenRead(source))
            using (FileStream output = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                temporaryCreated = true;
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            Memoria.FF7.Runtime.CombinedSessionSave? combined = CrossoverSaveAdapter.ReadEnvelope(temporary);
            if (combined?.ActiveGame != Memoria.FF7.Runtime.SessionGame.Ff7 && !IsCompletedPath(temporary))
            {
                GameState candidate = LoadPath(temporary);
                validateContinuation?.Invoke(candidate);
            }
            PublishReviewed(temporary, destination, revision);
        }
        finally
        {
            if (temporaryCreated)
            {
                File.Delete(temporary);
            }
        }
    }

    private static void ValidateBank(int bank)
    {
        if (bank < 0 || bank >= BankCount)
        {
            throw new ArgumentOutOfRangeException(nameof(bank));
        }
    }

    private string GetOriginalPath(int slot)
    {
        string original = OriginalDirectory ?? throw new InvalidOperationException("Choose the original FF8 save folder first.");
        int bank = GetBank(slot);
        return Path.Combine(original, $"slot{bank}_save{slot - GetFirstSlot(bank) + 1:00}.ff8");
    }

    private GameState LoadOriginal(string path)
    {
        OriginalSavePublication.Recover(Path.GetDirectoryName(path)!);
        GameState state = (loadOriginal ?? throw new InvalidOperationException("Original FF8 saves require initialized game resources."))(path);
        if (state.Scene == SceneKind.Title)
        {
            throw new InvalidDataException("This save contains no active game.");
        }
        return state;
    }

    private void SaveOriginal(string path, byte[] bytes, Action<GameState>? validateContinuation, bool refreshPreview = false, OriginalChocoboWorldExport? reviewedChocobo = null)
    {
        ValidatePath(path);
        NativePcSaveCodec.Decode(bytes);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            GameState candidate = LoadOriginal(temporary);
            validateContinuation?.Invoke(candidate);
            OriginalSavePublication.Publish(temporary, path, overwrite: true, refreshPreview, reviewedChocobo);
            entries.TryRemove(path, out _);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static SaveSummary ReadOriginalSummary(string path)
    {
        byte[] block = NativePcSaveCodec.Decode(File.ReadAllBytes(path)).Block;
        int main = NativePcSaveData.MainOffset;
        bool world = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(main + 3312)) == 2;
        int fieldId = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(world ? NativePcSaveData.EventBankOffset + 84 : main + 3314));
        uint seconds = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(400));
        int place = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(388));
        int worldStart = main + 4624;
        int pose = block[worldStart + 105] switch { 48 => 36, 50 => 24, _ => 0 };
        int? worldX = world ? BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(worldStart + pose)) : null;
        int? worldZ = world ? BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(worldStart + pose + 4)) : null;
        uint gil = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(396));
        int? level = block[404] == 0 ? null : block[404];
        byte? disc = block[456] < 4 ? (byte)(block[456] + 1) : null;
        return new SaveSummary(world ? SceneKind.WorldMap : SceneKind.Field, fieldId, "", new NativePlaytimeState(seconds, 0, 0), block.AsSpan(405, 3).ToArray().Where(id => id != 255).Select(id => (int)id).ToArray(), place, worldX, worldZ)
        {
            ClassicPreview = new(null, null, level, GameplayLevelRules.DefaultMaximumLevel, disc, gil, BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(460)))
        };
    }

    private static bool IsInDirectory(string path, string parent)
    {
        return path.Equals(parent, StringComparison.OrdinalIgnoreCase) || path.StartsWith(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
