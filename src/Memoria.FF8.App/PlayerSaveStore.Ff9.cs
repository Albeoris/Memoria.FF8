using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class PlayerSaveStore
{
    internal string? Ff9NativePath { get; init; }

    private static (int Bank, int Index) Ff9Address(int slot)
    {
        int position = slot - MemoriaSlotCount - 1;
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)position, (uint)(Ff9NativeSaveBank.SlotCount * Ff9NativeSaveBank.SaveCount));
        return Math.DivRem(position, Ff9NativeSaveBank.SaveCount);
    }

    private string GetFf9Path(int slot)
    {
        if (slot < 0 || slot > MaximumSlot)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        if (slot == 0)
        {
            return researchCheckpoint;
        }
        if (IsOriginalSlot(slot))
        {
            return Ff9NativePath ?? throw new InvalidOperationException("The original FFIX save directory is unavailable.");
        }
        string path = Path.Combine(directory, $"slot-{slot:00}.ffsave");
        ValidatePath(path);
        return path;
    }

    private Ff9NativeSaveBank ReadFf9Bank(string path)
    {
        using FileStream file = File.OpenRead(path);
        if (file.Length != Ff9NativeSaveBank.FileSize)
        {
            throw new InvalidDataException("Unexpected FFIX save bank size.");
        }
        byte[] source = new byte[file.Length];
        file.ReadExactly(source);
        return Ff9NativeSaveBank.Decode(gameDirectory!, source);
    }

    private IReadOnlyList<PlayerSaveEntry> ReadFf9Entries(int bank, bool includeQuick)
    {
        List<PlayerSaveEntry> result = [];
        int first = FirstSlot(bank);
        if (bank == 0)
        {
            if (includeQuick)
            {
                result.AddRange(ReadRecentEntries());
            }
            for (int slot = 1; slot <= MemoriaSlotCount; slot++)
            {
                result.Add(ReadFf9Entry(slot));
            }
            return result;
        }

        string path = GetPath(first);
        Ff9NativeSaveBank? native = File.Exists(path) ? ReadFf9Bank(path) : null;
        for (int slot = first; slot < first + BankSize(bank); slot++)
        {
            (int group, int index) = Ff9Address(slot);
            Ff9NativeSavePreview? preview = native?.GetPreview(group, index);
            if (preview == null)
            {
                result.Add(new(slot, SlotLabel(slot), null, "Empty", false));
                continue;
            }
            DateTime stamp = DateTime.UnixEpoch.AddSeconds(preview.Timestamp);
            result.Add(new(slot, SlotLabel(slot), stamp.ToLocalTime(), $"{preview.Name}  Lv {preview.Level}  ·  {preview.Location}  ·  {preview.Gil} Gil", true)
            {
                ActiveGame = SessionGame.Ff9,
                SourcePath = path,
                SavedAtUtc = stamp,
                PlayTime = TimeSpan.FromSeconds(preview.ElapsedSeconds)
            });
        }
        return result;
    }

    private PlayerSaveEntry ReadFf9Entry(int slot)
    {
        try
        {
            string path = GetPath(slot);
            if (!File.Exists(path))
            {
                return new(slot, SlotLabel(slot), null, "Empty", false);
            }
            using FileStream file = File.OpenRead(path);
            CombinedSessionSave? envelope = CrossoverSaveAdapter.ReadEnvelope(file);
            if (file.Length > CrossWorldSession.MaximumStandaloneBytes && envelope == null)
            {
                throw new InvalidDataException("The selected save exceeds the supported size.");
            }
            using JsonDocument document = envelope == null ? JsonDocument.Parse(file) : JsonDocument.Parse(envelope.Ff9Payload ?? throw new InvalidDataException("No FFIX continuation."));
            JsonElement root = document.RootElement;
            JsonElement progress = root.GetProperty("Progress");
            int map = root.GetProperty("Field").GetProperty("Map").GetInt32();
            long ticks = progress.GetProperty("Ticks").GetInt64();
            long battle = progress.TryGetProperty("BattleTicks", out JsonElement value) ? value.GetInt64() : 0;
            long seconds = (ticks - battle) / Ff9Session.FieldTicksPerSecond + battle / Ff9Session.BattleTicksPerSecond;
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            return new(slot, SlotLabel(slot), stamp.ToLocalTime(), $"FFIX  ·  {root.GetProperty("Language").GetString()}  ·  Map {map}  ·  {progress.GetProperty("Gil").GetInt64()} Gil", true)
            {
                ActiveGame = SessionGame.Ff9,
                SourcePath = path,
                SavedAtUtc = stamp,
                FieldId = map,
                CanCopy = envelope == null,
                PlayTime = TimeSpan.FromSeconds(seconds)
            };
        }
        catch (Exception error) when (error is JsonException or IOException or InvalidOperationException or InvalidDataException or ArgumentException or FormatException or UnauthorizedAccessException or KeyNotFoundException or OverflowException)
        {
            return new(slot, SlotLabel(slot), null, error.Message, false);
        }
    }

    internal Ff9Session LoadFf9Native(int slot, Ff9Resources resources, bool headless = false)
    {
        (int bank, int index) = Ff9Address(slot);
        return ReadFf9Bank(GetPath(slot)).Restore(resources, bank, index, retainEffectGraphics: !headless);
    }

    internal void SaveFf9(int slot, Ff9Session session, CrossoverFf9Host? guests)
    {
        string path = GetPath(slot);
        if (!IsOriginalSlot(slot))
        {
            CrossWorldSession.WriteFf9(path, session, guests);
            return;
        }
        if (guests != null)
        {
            throw new InvalidOperationException("Save linked worlds in a Memoria slot.");
        }

        (int bank, int index) = Ff9Address(slot);
        string sidecar = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}_Memoria_{bank}_{index}.dat");
        if (File.Exists(sidecar))
        {
            throw new InvalidOperationException("That slot contains extra mod data. Choose a different slot.");
        }
        bool replace = File.Exists(path);
        Ff9NativeSaveBank original = replace ? ReadFf9Bank(path) : Ff9NativeSaveBank.Create(gameDirectory!);
        byte[] updated = original.WithSave(bank, index, session).Encode();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, updated);
            if (replace)
            {
                File.Replace(temp, path, path + ".bak");
            }
            else
            {
                File.Move(temp, path);
            }
        }
        finally
        {
            File.Delete(temp);
        }
    }

    internal void TransferFf9(int source, int destination, Ff9Resources resources)
    {
        if (IsOriginalSlot(source) == IsOriginalSlot(destination))
        {
            throw new InvalidOperationException("Select one Memoria slot and one original FFIX slot.");
        }
        if (IsOriginalSlot(source))
        {
            SaveFf9(destination, LoadFf9Native(source, resources, headless: true), null);
            return;
        }
        string path = GetPath(source);
        using FileStream file = File.OpenRead(path);
        if (CrossoverSaveAdapter.ReadEnvelope(file) != null || file.Length > CrossWorldSession.MaximumStandaloneBytes)
        {
            throw new InvalidDataException("Select a standalone FFIX save.");
        }
        byte[] payload = new byte[file.Length];
        file.ReadExactly(payload);
        SaveFf9(destination, Ff9Session.Restore(resources, payload, retainEffectGraphics: false), null);
    }
}
