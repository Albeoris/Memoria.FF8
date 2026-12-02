using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public static partial class NativeTableMods
{
    private sealed record TableContribution(ModFile File, string Contract, IReadOnlyDictionary<int, byte[]> Rows, byte[]? NativeBank = null);

    private static bool TryPrepareTable(ResourceService selected, ModFile file, string contract, byte[] input, bool imported, Dictionary<ResourceKey, List<TableContribution>> tables)
    {
        void Add(ResourceKey key, IReadOnlyDictionary<int, byte[]> rows, byte[]? bank = null)
        {
            if (!tables.TryGetValue(key, out List<TableContribution>? contributions))
            {
                tables.Add(key, contributions = []);
            }
            contributions.Add(new(file, contract, rows, bank));
        }

        switch (contract)
        {
            case CompatibilityPackages.ScanTextContract:
                if (imported)
                {
                    byte[] bank = BuildScan(selected, JsonSerializer.Deserialize<ScanDocument>(input, Json));
                    byte[][] original = ReadScanRows(selected);
                    byte[][] changed = ReadIndexedBank(bank, ScanEntries, 0, ScanDirectoryLength, relativeOffsets: true);
                    Add(NativeTableResources.ScanText, ChangedRows(original, changed), bank);
                }
                else
                {
                    AuthoredScan? document = JsonSerializer.Deserialize<AuthoredScan>(input, Json);
                    if (document is not { SchemaVersion: 1, Descriptions.Length: > 0 })
                    {
                        throw new InvalidDataException("A Scan text document requires schema version 1 and at least one description.");
                    }
                    Add(NativeTableResources.ScanText, ReadIndexedText(selected, document.Descriptions, ScanEntries));
                }
                return true;
            case CompatibilityPackages.TripleTriadDefinitionsContract:
                CardDocument? cards = imported ? JsonSerializer.Deserialize<CardDocument>(input, Json) : ReadAuthoredCards(JsonSerializer.Deserialize<AuthoredCardValues>(input, Json));
                byte[] cardBank = BuildCards(selected, cards);
                Add(NativeTableResources.CardDefinitions, cards!.Changes.ToDictionary(change => change.Card * CardRowSize + (int)change.Field, change => new[] { change.Value }), cardBank);
                return true;
            case CompatibilityPackages.TripleTriadTextContract:
                if (imported)
                {
                    CardTextDocument? document = JsonSerializer.Deserialize<CardTextDocument>(input, Json);
                    byte[] bank = BuildImportedCardNames(selected, document);
                    byte[][] original = ReadCardNameRows(NativeTableResources.ReadCardNames(selected));
                    byte[][] changed = ReadCardNameRows(bank);
                    Dictionary<int, byte[]> names = ChangedRows(original, changed);
                    if (names.Count > 0)
                    {
                        Add(NativeTableResources.CardNames, names);
                    }
                    Add(NativeTableResources.CardDescriptions, document!.Descriptions.Select((row, id) => (row, id)).ToDictionary(item => item.id, item => item.row));
                }
                else
                {
                    AuthoredCardText? document = JsonSerializer.Deserialize<AuthoredCardText>(input, Json);
                    if (document is not { SchemaVersion: 1 } || (document.Names?.Length ?? 0) + (document.Descriptions?.Length ?? 0) == 0)
                    {
                        throw new InvalidDataException("Card text requires schema version 1 and at least one name or description.");
                    }
                    Dictionary<int, byte[]> names = ReadIndexedText(selected, document.Names ?? [], TripleTriadCatalog.CardCount);
                    Dictionary<int, byte[]> descriptions = ReadIndexedText(selected, document.Descriptions ?? [], NativeTableResources.IndexedCardDescriptions);
                    if (names.Count > 0)
                    {
                        Add(NativeTableResources.CardNames, names);
                    }
                    if (descriptions.Count > 0)
                    {
                        Add(NativeTableResources.CardDescriptions, descriptions);
                    }
                }
                return true;
            case CompatibilityPackages.SeeDSalaryContract:
                SalaryDocument? salary = imported ? JsonSerializer.Deserialize<SalaryDocument>(input, Json) : ReadAuthoredSalary(JsonSerializer.Deserialize<AuthoredSalary>(input, Json));
                byte[] salaryBank = BuildSalary(selected, salary);
                Add(NativeTableResources.Salary, salary!.Changes.ToDictionary(change => change.Rank * sizeof(ushort), change => salaryBank.AsSpan(change.Rank * sizeof(ushort), sizeof(ushort)).ToArray()), salaryBank);
                return true;
            default:
                return false;
        }
    }

    private static EncodedResource ComposeTable(ResourceKey key, List<TableContribution> contributions, ResourceService selected, long generation, HashSet<string> owners)
    {
        TableContribution first = contributions[0];
        Dictionary<int, byte[]> cells = [];
        List<ModFile> winners = [];
        foreach (TableContribution contribution in contributions)
        {
            bool ownsCell = false;
            foreach ((int id, byte[] bytes) in contribution.Rows)
            {
                ownsCell |= cells.TryAdd(id, bytes);
            }
            if (ownsCell)
            {
                winners.Add(contribution.File);
            }
        }

        byte[] bank;
        if (key == NativeTableResources.ScanText)
        {
            if (contributions.Count == 1 && first.NativeBank is { } reviewedBank)
            {
                bank = reviewedBank;
                if (winners.Count == 0)
                {
                    winners.Add(first.File);
                }
            }
            else
            {
                bank = ComposeIndexedBank(ReadScanRows(selected), cells, isScan: true);
            }
        }
        else if (key == NativeTableResources.CardNames)
        {
            bank = ComposeIndexedBank(ReadCardNameRows(NativeTableResources.ReadCardNames(selected)), cells, isScan: false);
        }
        else if (key == NativeTableResources.CardDescriptions)
        {
            byte[]?[] rows = Enumerable.Range(0, NativeTableResources.IndexedCardDescriptions).Select(cells.GetValueOrDefault).ToArray();
            bank = JsonSerializer.SerializeToUtf8Bytes(rows, Json);
        }
        else
        {
            bank = first.NativeBank!;
            foreach ((int offset, byte[] bytes) in cells)
            {
                bytes.CopyTo(bank, offset);
            }
        }

        owners.UnionWith(winners.Select(file => file.PackageId));
        return new(key, first.Contract, generation, string.Join(";", winners.Select(file => $"{file.PackageId}:{file.RelativePath}")), bank);
    }

    private static byte[][] ReadScanRows(ResourceService selected)
    {
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(selected);
        byte[] kernel = selected.Read(new ResourceKey("main/kernel.bin"));
        byte[]? editionBank = selected.Source.Edition == GameDataEdition.Remastered ? selected.Read(NativeTableResources.ScanText) : null;
        NativeBattleScanTextResources original = NativeBattleScanTextResourcesReader.Read(memory, kernel, editionBank);
        byte[][] rows = new byte[ScanEntries][];
        for (int id = 0; id < rows.Length; id++)
        {
            ReadOnlySpan<byte> row = original.DescriptionBytes.AsSpan()[original.DescriptionOffsets[id]..];
            rows[id] = row[..row.IndexOf((byte)0)].ToArray();
        }
        return rows;
    }

    private static byte[][] ReadCardNameRows(byte[] bank)
    {
        if (bank.Length < sizeof(ushort) || BinaryPrimitives.ReadUInt16LittleEndian(bank) != TripleTriadCatalog.CardCount)
        {
            throw new InvalidDataException("The selected native card name directory is malformed.");
        }
        return ReadIndexedBank(bank, TripleTriadCatalog.CardCount, sizeof(ushort), sizeof(ushort) * (1 + TripleTriadCatalog.CardCount), relativeOffsets: false);
    }

    private static byte[][] ReadIndexedBank(byte[] bank, int count, int directoryStart, int dataStart, bool relativeOffsets)
    {
        if (bank.Length < dataStart)
        {
            throw new InvalidDataException("A native text bank has an incomplete directory.");
        }
        byte[][] rows = new byte[count][];
        for (int id = 0; id < count; id++)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(bank.AsSpan(directoryStart + id * sizeof(ushort)));
            int start = relativeOffsets ? dataStart + offset : offset;
            int end = start >= dataStart && start < bank.Length ? Array.IndexOf(bank, (byte)0, start) : -1;
            if (end < 0)
            {
                throw new InvalidDataException($"Native text row {id} has no bounded terminator.");
            }
            rows[id] = bank.AsSpan(start, end - start).ToArray();
        }
        return rows;
    }

    private static Dictionary<int, byte[]> ChangedRows(byte[][] original, byte[][] changed)
    {
        Dictionary<int, byte[]> edits = [];
        for (int id = 0; id < changed.Length; id++)
        {
            if (!original[id].AsSpan().SequenceEqual(changed[id]))
            {
                edits.Add(id, changed[id]);
            }
        }
        return edits;
    }

    private static byte[] ComposeIndexedBank(byte[][] baseline, IReadOnlyDictionary<int, byte[]> cells, bool isScan)
    {
        int directoryStart = isScan ? 0 : sizeof(ushort);
        int dataStart = directoryStart + baseline.Length * sizeof(ushort);
        using MemoryStream data = new();
        data.SetLength(dataStart);
        data.Position = dataStart;
        ushort[] offsets = new ushort[baseline.Length];
        for (int id = 0; id < baseline.Length; id++)
        {
            offsets[id] = checked((ushort)(data.Position - (isScan ? dataStart : 0)));
            data.Write(cells.TryGetValue(id, out byte[]? replacement) ? replacement : baseline[id]);
            data.WriteByte(0);
        }
        if (data.Length - dataStart > MaximumDescriptionBytes)
        {
            throw new InvalidDataException("The combined native text bank exceeds its size limit.");
        }
        byte[] bank = data.ToArray();
        if (!isScan)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bank, checked((ushort)baseline.Length));
        }
        for (int id = 0; id < offsets.Length; id++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bank.AsSpan(directoryStart + id * sizeof(ushort)), offsets[id]);
        }
        return bank;
    }
}
