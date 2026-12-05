using System.Text.Json;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal static class FieldEditorSaveCatalog
{
    internal static int Run(string[] arguments)
    {
        if (arguments is not ([_, "--game-dir", _] or [_, "--game-dir", _, "--graphics-backend", _]))
        {
            throw new ArgumentException("Supply a save catalog output path and an installed FFVIII directory.");
        }
        ApplicationPaths paths = ApplicationPaths.Current;
        LaunchOptions options = new() { GameDirectory = Path.GetFullPath(arguments[2]), Ff7GameDirectory = null };
        string? originalDirectory = SaveBankPreferences.ReadOriginalDirectory(new GlobalSettingsPaths().SaveBanksPath);
        PlayerSaveStore store = new(paths.DefaultCheckpoint, paths.Saves, originalDirectory: originalDirectory, loadMemoria: path => PlayerStateLoader.LoadEditorBaseline(path, options, null), gameDirectory: options.GameDirectory);
        using FileStream target = new(arguments[0], FileMode.CreateNew, FileAccess.Write, FileShare.None);
        Write(target, store);
        return 0;
    }

    internal static void Write(Stream target, PlayerSaveStore store)
    {
        JsonSerializer.Serialize(target, Read(store), FieldEditorWire.Json);
    }

    private static FieldEditorSaveBank[] Read(PlayerSaveStore store)
    {
        List<FieldEditorSaveBank> banks = [ReadBank(0, null)];
        IEnumerable<string> originals = store.OriginalDirectory is { } selected ? [selected] : store.OriginalDirectoryCandidates;
        foreach (string directory in originals)
        {
            store.SetOriginalDirectory(directory);
            for (int bank = 1; bank < PlayerSaveStore.BankCount; bank++)
            {
                banks.Add(ReadBank(bank, directory));
            }
        }
        return banks.ToArray();

        FieldEditorSaveBank ReadBank(int bank, string? directory)
        {
            List<FieldEditorSaveEntry> entries = [];
            foreach (PlayerSaveEntry entry in store.ReadEntries(bank, includeQuick: bank == 0, recoverOriginals: false))
            {
                if (!entry.CanLoad || entry.IsCompletedGame || entry.Scene is not (SceneKind.Field or SceneKind.WorldMap) || entry.SourcePath is not { } path)
                {
                    continue;
                }
                FieldEditorSaveKind kind = PlayerSaveStore.GetAutoSaveKind(entry.Slot) switch
                {
                    AutoSaveKind.Location => FieldEditorSaveKind.LocationAutosave,
                    AutoSaveKind.Interval => FieldEditorSaveKind.IntervalAutosave,
                    _ => entry.Slot <= 0 ? FieldEditorSaveKind.Quick : FieldEditorSaveKind.Manual
                };
                int number = kind == FieldEditorSaveKind.Manual ? entry.Slot - PlayerSaveStore.GetFirstSlot(bank) + 1 : 0;
                entries.Add(new(path, kind, number, entry.Scene == SceneKind.Field ? entry.FieldId : null, entry.FieldName, entry.SavedLocalAt?.DateTime ?? entry.SavedAt, entry.PlayTime));
            }
            return new(bank, directory, entries.ToArray());
        }
    }
}
