using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

/// <summary>Imports bounded native data through logical resources shared by both game editions.</summary>
public static partial class NativeTableMods
{
    private const int ScanEntries = 160;
    private const int ScanDirectoryLength = ScanEntries * sizeof(ushort);
    private const int MaximumDescriptionBytes = ushort.MaxValue;
    private const uint ClassicScanDirectory = 0x1487474;
    private const uint ClassicCardMenu = 0x796508;
    private const uint ClassicCardMatch = 0x874D00;
    private const uint ClassicCardNames = 0x875074;
    private const uint ClassicCardDescriptions = 0x875526;
    private const int ClassicCardNameLength = 1200;
    private const uint ClassicSalary = 0x78E474;
    private const int SalaryBytes = 32 * sizeof(ushort);
    private const int CardRowSize = 8;
    private const int MaximumDocument = 128 * 1024;
    private const string DecodedDirectory = "tables/imported/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<CardField>(allowIntegerValues: false), new JsonStringEnumConverter<TripleTriadElement>(allowIntegerValues: false) }
    };

    private sealed record ScanDocument([property: JsonRequired] int SchemaVersion, [property: JsonRequired] ushort[] DirectorySuffix, [property: JsonRequired] byte[] DescriptionBank);
    private sealed record CardDocument([property: JsonRequired] int SchemaVersion, [property: JsonRequired] CardChange[] Changes);
    private sealed record CardChange([property: JsonRequired] int Card, [property: JsonRequired] CardField Field, [property: JsonRequired] byte Value);
    private sealed record CardTextDocument([property: JsonRequired] int SchemaVersion, [property: JsonRequired] NameByteChange[] NameChanges, [property: JsonRequired] byte[][] Descriptions);
    private sealed record NameByteChange([property: JsonRequired] int BankOffset, [property: JsonRequired] byte Value);
    private enum CardField
    {
        Top,
        Bottom,
        Left,
        Right,
        Element
    }
    private sealed record SalaryDocument([property: JsonRequired] int SchemaVersion, [property: JsonRequired] SalaryChange[] Changes);
    private sealed record SalaryChange([property: JsonRequired] int Rank, byte? Low, byte? High);
    private sealed record AuthoredScan([property: JsonRequired] int SchemaVersion, [property: JsonRequired] IndexedText[] Descriptions);
    private sealed record AuthoredCardText([property: JsonRequired] int SchemaVersion, IndexedText[]? Names, IndexedText[]? Descriptions);
    private sealed record IndexedText([property: JsonRequired] int Id, [property: JsonRequired] string Text);
    private sealed record AuthoredCardValues([property: JsonRequired] int SchemaVersion, [property: JsonRequired] CardValues[] Cards);
    private sealed record CardValues([property: JsonRequired] int Id, byte? Top, byte? Bottom, byte? Left, byte? Right, TripleTriadElement? Element);
    private sealed record AuthoredSalary([property: JsonRequired] int SchemaVersion, [property: JsonRequired] RankedSalary[] Salaries);
    private sealed record RankedSalary([property: JsonRequired] int Rank, [property: JsonRequired] int Gil);

    internal static bool IsPath(string path)
    {
        return Prescription(path) is not null;
    }

    private static string? Prescription(string path)
    {
        if (path.StartsWith(CombatFormulaResources.Directory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return CombatFormulaResources.Contract;
        }
        if (path.StartsWith(NativeActionFormulaResources.DamageStagesDirectory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return NativeActionFormulaResources.DamageStagesContract;
        }
        if (path.StartsWith(NativeDamagePreparationResources.Directory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return NativeDamagePreparationResources.Contract;
        }
        if (NativeCinematicProgramAliases.IsContractFile(path))
        {
            return NativeCinematicProgramAliases.Contract;
        }
        if (NativeEffectProgramAliases.IsContractFile(path))
        {
            return NativeEffectProgramAliases.Contract;
        }
        if (path.StartsWith(NativeBattleStatusBarrierResources.Directory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return NativeBattleStatusBarrierResources.Contract;
        }
        if (path.StartsWith(NativeEffectPresentationPolicies.Directory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return NativeEffectPresentationPolicies.Contract;
        }
        if (path.StartsWith(NativeBattleEffectScriptPolicies.Directory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return NativeBattleEffectScriptPolicies.Contract;
        }
        if (path.StartsWith(NativeActionFormulaResources.WeaponDamageDirectory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return NativeActionFormulaResources.WeaponDamageContract;
        }
        if (path.StartsWith(NativeEnemyFixedLevelResources.Directory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return NativeEnemyFixedLevelResources.Contract;
        }
        if (path.StartsWith(NativeBattleCommandVariantResources.Directory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return NativeBattleCommandVariantResources.Contract;
        }
        return path.ToLowerInvariant() switch
        {
            "tables/scan-text.json" => CompatibilityPackages.ScanTextContract,
            "tables/triple-triad-definitions.json" => CompatibilityPackages.TripleTriadDefinitionsContract,
            "tables/triple-triad-text.json" => CompatibilityPackages.TripleTriadTextContract,
            "tables/seed-salary.json" => CompatibilityPackages.SeeDSalaryContract,
            "tables/action-formulas.json" => NativeActionFormulaResources.Contract,
            "tables/primary-damage-limit.json" => NativeActionFormulaResources.PrimaryDamageLimitContract,
            NativeBattleCommandVariantResources.DocumentPath => NativeBattleCommandVariantResources.Contract,
            NativeStockIdentityResources.DocumentPath => NativeStockIdentityResources.Contract,
            NativeBattleStageMotionResources.DocumentPath => NativeBattleStageMotionResources.Contract,
            NativeBattlePresentationRateResources.DocumentPath => NativeBattlePresentationRateResources.Contract,
            NativeGunbladeTriggerResources.DocumentPath => NativeGunbladeTriggerResources.Contract,
            _ => null
        };
    }

    internal static (string Path, byte[] Content) DecodeReviewed(string contract, JunctionHextSection source)
    {
        if (source.DirectiveFingerprint is not null || source.Writes.Count == 0 || source.Writes.Any(write => write.Payload.IsDefault || write.Payload.Length != write.Length))
        {
            throw new InvalidDataException("A native table decoder requires all reviewed data writes.");
        }
        return contract switch
        {
            CompatibilityPackages.ScanTextContract => (DecodedDirectory + "scan-text.json", JsonSerializer.SerializeToUtf8Bytes(DecodeScan(source), Json)),
            CompatibilityPackages.TripleTriadDefinitionsContract => (DecodedDirectory + "triple-triad-definitions.json", JsonSerializer.SerializeToUtf8Bytes(DecodeCards(source), Json)),
            CompatibilityPackages.TripleTriadTextContract => (DecodedDirectory + "triple-triad-text.json", JsonSerializer.SerializeToUtf8Bytes(DecodeCardText(source), Json)),
            CompatibilityPackages.SeeDSalaryContract => (DecodedDirectory + "seed-salary.json", JsonSerializer.SerializeToUtf8Bytes(DecodeSalary(source), Json)),
            _ => throw new InvalidDataException($"Unsupported native table decoder '{contract}'.")
        };
    }

    private static ScanDocument DecodeScan(JunctionHextSection source)
    {
        JunctionHextWrite write = source.Writes.Count == 1 ? source.Writes[0] : throw new InvalidDataException("A Scan text bank requires one contiguous directory and text record.");
        if (write.Rva < ClassicScanDirectory || write.Rva >= ClassicScanDirectory + ScanDirectoryLength || (write.Rva - ClassicScanDirectory) % sizeof(ushort) != 0)
        {
            throw new InvalidDataException("Scan text must begin on a WORD in the reviewed description directory.");
        }
        int directoryBytes = ScanDirectoryLength - checked((int)(write.Rva - ClassicScanDirectory));
        if (write.Length <= directoryBytes || write.Length - directoryBytes + 1 > MaximumDescriptionBytes)
        {
            throw new InvalidDataException("The selected Scan text bank exceeds its native directory or payload bound.");
        }
        ushort[] directory = Enumerable.Range(0, directoryBytes / sizeof(ushort)).Select(index => BinaryPrimitives.ReadUInt16LittleEndian(write.Payload.AsSpan()[(index * sizeof(ushort))..])).ToArray();
        byte[] text = write.Payload.AsSpan()[directoryBytes..].ToArray();
        if (text[^1] != 0)
        {
            // A complete typed bank supplies its terminal string delimiter.
            Array.Resize(ref text, text.Length + 1);
        }
        return new(1, directory, text);
    }

    private static CardDocument DecodeCards(JunctionHextSection source)
    {
        Dictionary<int, byte> menu = [];
        Dictionary<int, byte> match = [];
        foreach (JunctionHextWrite write in source.Writes)
        {
            bool menuWrite = write.Rva >= ClassicCardMenu && write.EndRva <= ClassicCardMenu + TripleTriadCatalog.CardCount * CardRowSize;
            bool matchWrite = write.Rva >= ClassicCardMatch && write.EndRva <= ClassicCardMatch + TripleTriadCatalog.CardCount * CardRowSize;
            if (!menuWrite && !matchWrite)
            {
                throw new InvalidDataException("Card definition writes must belong to an installed menu or match row.");
            }
            Dictionary<int, byte> bank = menuWrite ? menu : match;
            int offset = checked((int)(write.Rva - (menuWrite ? ClassicCardMenu : ClassicCardMatch)));
            foreach (byte value in write.Payload)
            {
                if (offset % CardRowSize >= 5 || !bank.TryAdd(offset, value))
                {
                    throw new InvalidDataException("Card definitions can change side ranks and elements once per table.");
                }
                offset++;
            }
        }
        if (!menu.OrderBy(row => row.Key).SequenceEqual(match.OrderBy(row => row.Key)))
        {
            throw new InvalidDataException("The reviewed menu and match card definition writes disagree.");
        }
        return new(1, menu.OrderBy(row => row.Key).Select(row => new CardChange(row.Key / CardRowSize, (CardField)(row.Key % CardRowSize), row.Value)).ToArray());
    }

    private static SalaryDocument DecodeSalary(JunctionHextSection source)
    {
        byte?[] changes = new byte?[SalaryBytes];
        foreach (JunctionHextWrite write in source.Writes)
        {
            if (write.Rva < ClassicSalary || write.EndRva > ClassicSalary + SalaryBytes)
            {
                throw new InvalidDataException("Salary writes must remain within the 32 native rank entries.");
            }
            int offset = checked((int)(write.Rva - ClassicSalary));
            foreach (byte value in write.Payload)
            {
                if (changes[offset].HasValue)
                {
                    throw new InvalidDataException("Repeated salary byte.");
                }
                changes[offset++] = value;
            }
        }
        return new(1, Enumerable.Range(0, SalaryBytes / sizeof(ushort)).Where(index => changes[index * 2].HasValue || changes[index * 2 + 1].HasValue)
            .Select(index => new SalaryChange(index, changes[index * 2], changes[index * 2 + 1])).ToArray());
    }

    private static CardTextDocument DecodeCardText(JunctionHextSection source)
    {
        const int indexedCards = NativeTableResources.IndexedCardDescriptions;
        List<NameByteChange> names = [];
        byte[][]? descriptions = null;
        foreach (JunctionHextWrite write in source.Writes)
        {
            if (write.Rva >= ClassicCardNames && write.EndRva <= ClassicCardNames + ClassicCardNameLength)
            {
                for (int index = 0; index < write.Payload.Length; index++)
                {
                    names.Add(new(checked((int)(write.Rva - ClassicCardNames) + index), write.Payload[index]));
                }
                continue;
            }
            if (write.Rva != ClassicCardDescriptions || write.Length <= indexedCards * 4 || descriptions is not null)
            {
                throw new InvalidDataException("Card text writes require a complete description bank and bounded primary card name edits.");
            }
            descriptions = new byte[indexedCards][];
            ReadOnlySpan<byte> bank = write.Payload.AsSpan();
            for (int card = 0; card < descriptions.Length; card++)
            {
                int offset = BinaryPrimitives.ReadUInt16LittleEndian(bank[(card * 4)..]) - 2;
                if (offset < indexedCards * 4 || offset >= bank.Length)
                {
                    throw new InvalidDataException($"Card {card} description leaves the reviewed text bank.");
                }
                int length = bank[offset..].IndexOf((byte)0);
                // The native table's unchanged zero after the final authored byte terminates its last record.
                length = length < 0 && card == indexedCards - 1 ? bank.Length - offset : length;
                if (length < 0)
                {
                    throw new InvalidDataException($"Card {card} description has no bounded terminator.");
                }
                descriptions[card] = bank.Slice(offset, length).ToArray();
            }
        }
        return descriptions is not null ? new(1, names.ToArray(), descriptions) : throw new InvalidDataException("The selected source omitted its lower-card description bank.");
    }

    public static bool TryBuildResources(ModCatalogSnapshot catalog, ResourceService selected, out IReadOnlyList<EncodedResource> resources, out IReadOnlyList<string> packageIds, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        HashSet<ResourceKey> keys = [];
        Dictionary<ResourceKey, List<TableContribution>> tables = [];
        Dictionary<ResourceKey, List<(ModFile File, byte[] Bytes)>> damageDocuments = [];
        List<(ModFile File, NativeStockIdentityResources Document)> stockIdentities = [];
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        List<EncodedResource> result = [];
        List<ModDiagnostic> failures = [];
        Dictionary<string, ModPackage> active = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        foreach (ModFile file in catalog.Files.Where(file => file.Format == ModFormat.Memoria))
        {
            string? contract = file.CompatibilityContract ?? Prescription(file.RelativePath);
            if (contract is not (CompatibilityPackages.ScanTextContract or CompatibilityPackages.TripleTriadDefinitionsContract or CompatibilityPackages.TripleTriadTextContract or CompatibilityPackages.SeeDSalaryContract or NativeActionFormulaResources.Contract or CombatFormulaResources.Contract or NativeActionFormulaResources.PrimaryDamageLimitContract or NativeActionFormulaResources.DamageStagesContract or NativeActionFormulaResources.WeaponDamageContract or NativeBattleEffectScriptPolicies.Contract or NativeEffectPresentationPolicies.Contract or NativeEffectProgramAliases.Contract or NativeCinematicProgramAliases.Contract or NativeBattleStageMotionResources.Contract or NativeBattlePresentationRateResources.Contract or NativeGunbladeTriggerResources.Contract or NativeBattleStatusBarrierResources.Contract or NativeDamagePreparationResources.Contract or NativeEnemyFixedLevelResources.Contract or NativeStockIdentityResources.Contract or NativeBattleCommandVariantResources.Contract)
                || !active.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }
            try
            {
                if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                {
                    throw new InvalidDataException("A native table requires a native mod descriptor.");
                }
                if (file.AbsolutePath is { } physical && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != physical)
                {
                    throw new InvalidDataException("Native table documents must be inside their mod directory.");
                }
                if (file.ContentStamp is { Length: > MaximumDocument })
                {
                    throw new InvalidDataException("The native table document exceeds its size limit.");
                }
                byte[] input = file.ReadBytes();
                if (input.Length > MaximumDocument)
                {
                    throw new InvalidDataException("The native table document exceeds its size limit.");
                }
                if (contract == NativeStockIdentityResources.Contract)
                {
                    stockIdentities.Add((file, NativeStockIdentityResources.ReadDocument(input)));
                    continue;
                }
                if (contract is NativeActionFormulaResources.WeaponDamageContract or NativeActionFormulaResources.Contract or CombatFormulaResources.Contract)
                {
                    ResourceKey key = contract switch
                    {
                        CombatFormulaResources.Contract => CombatFormulaResources.Key,
                        NativeActionFormulaResources.Contract => NativeActionFormulaResources.Key,
                        _ => NativeActionFormulaResources.ValidateWeaponDamage(input)
                    };
                    if (!damageDocuments.TryGetValue(key, out List<(ModFile File, byte[] Bytes)>? contributions))
                    {
                        damageDocuments.Add(key, contributions = []);
                    }
                    contributions.Add((file, input));
                    continue;
                }
                bool imported = file.CompatibilityDescriptor is not null && file.RelativePath.Contains("/" + DecodedDirectory, StringComparison.Ordinal);
                if (TryPrepareTable(selected, file, contract, input, imported, tables))
                {
                    continue;
                }
                (ResourceKey Key, byte[] Bytes) prepared = contract switch
                {
                    NativeActionFormulaResources.PrimaryDamageLimitContract => (NativeActionFormulaResources.PrimaryDamageLimit, NativeActionFormulaResources.ValidatePrimaryDamageLimit(input)),
                    NativeActionFormulaResources.DamageStagesContract => (NativeActionFormulaResources.ValidateDamageStage(input), input),
                    NativeEnemyFixedLevelResources.Contract => (NativeEnemyFixedLevelResources.Validate(input), input),
                    NativeDamagePreparationResources.Contract => (NativeDamagePreparationResources.Validate(input), input),
                    NativeBattleCommandVariantResources.Contract => (NativeBattleCommandVariantResources.Validate(file.RelativePath, input), input),
                    NativeEffectPresentationPolicies.Contract => (NativeEffectPresentationPolicies.Validate(input), input),
                    NativeBattleStageMotionResources.Contract => (NativeBattleStageMotionResources.Validate(input), input),
                    NativeBattleStatusBarrierResources.Contract => (NativeBattleStatusBarrierResources.Validate(input), input),
                    NativeBattlePresentationRateResources.Contract => (NativeBattlePresentationRateResources.Validate(input), input),
                    NativeGunbladeTriggerResources.Contract => (NativeGunbladeTriggerResources.ValidateSelected(input, selected ?? throw new NotSupportedException("Gunblade trigger windows require the selected game resources.")), input),
                    NativeCinematicProgramAliases.Contract => (NativeCinematicProgramAliases.ValidateSelected(input, selected ?? throw new NotSupportedException("Cinematic aliases require selected trusted game resources.")), input),
                    NativeEffectProgramAliases.Contract => (NativeEffectProgramAliases.ValidateSelected(input, selected ?? throw new NotSupportedException("Native effect aliases require selected trusted game resources.")), input),
                    _ => (NativeBattleEffectScriptPolicies.Validate(input), input)
                };
                if (keys.Add(prepared.Key))
                {
                    result.Add(new(prepared.Key, contract, catalog.Generation, $"{file.PackageId}:{file.RelativePath}", prepared.Bytes));
                    owners.Add(file.PackageId);
                }
            }
            catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or NotSupportedException or ArgumentException or OverflowException)
            {
                failures.Add(new("Memoria.InvalidNativeTable", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        if (stockIdentities.Count > 0)
        {
            try
            {
                byte[] bytes = NativeStockIdentityResources.Compose(stockIdentities.Select(item => item.Document));
                result.Add(new(NativeStockIdentityResources.Key, NativeStockIdentityResources.Contract, catalog.Generation, string.Join(";", stockIdentities.Select(item => $"{item.File.PackageId}:{item.File.RelativePath}")), bytes));
                owners.UnionWith(stockIdentities.Select(item => item.File.PackageId));
            }
            catch (InvalidDataException exception)
            {
                ModFile file = stockIdentities[0].File;
                failures.Add(new("Memoria.InvalidNativeTable", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        foreach (var (key, contributions) in damageDocuments)
        {
            try
            {
                byte[][] documents = contributions.Select(item => item.Bytes).ToArray();
                bool actionFormulas = key == NativeActionFormulaResources.Key;
                bool combat = key == CombatFormulaResources.Key;
                byte[] bytes = combat ? CombatFormulaResources.Compose(documents, selected.Read(new ResourceKey("main/kernel.bin"))) : actionFormulas ? NativeActionFormulaResources.ComposeFormulas(documents) : NativeActionFormulaResources.ComposeWeaponDamage(documents);
                string contract = combat ? CombatFormulaResources.Contract : actionFormulas ? NativeActionFormulaResources.Contract : NativeActionFormulaResources.WeaponDamageContract;
                result.Add(new(key, contract, catalog.Generation, string.Join(";", contributions.Select(item => $"{item.File.PackageId}:{item.File.RelativePath}")), bytes));
                owners.UnionWith(contributions.Select(item => item.File.PackageId));
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException)
            {
                ModFile file = contributions[0].File;
                failures.Add(new("Memoria.InvalidNativeTable", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        foreach (var (key, contributions) in tables)
        {
            try
            {
                result.Add(ComposeTable(key, contributions, selected, catalog.Generation, owners));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException or OverflowException)
            {
                ModFile file = contributions[0].File;
                failures.Add(new("Memoria.InvalidNativeTable", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        diagnostics = failures.AsReadOnly();
        resources = failures.Count == 0 ? result.AsReadOnly() : [];
        packageIds = failures.Count == 0 ? owners.Order(StringComparer.Ordinal).ToArray() : [];
        return failures.Count == 0;
    }

    private static byte[] BuildScan(ResourceService selected, ScanDocument? document)
    {
        if (document is not { SchemaVersion: 1, DirectorySuffix.Length: > 0 and <= ScanEntries, DescriptionBank.Length: > 0 and <= MaximumDescriptionBytes } || document.DescriptionBank[^1] != 0)
        {
            throw new InvalidDataException("Scan text requires a complete terminated bank and a bounded directory suffix.");
        }
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(selected);
        int prefix = (ScanEntries - document.DirectorySuffix.Length) * sizeof(ushort);
        byte[] result = new byte[ScanDirectoryLength + document.DescriptionBank.Length];
        if (prefix != 0)
        {
            if (selected.Source.Edition == GameDataEdition.Remastered)
            {
                selected.Read(NativeTableResources.ScanText).AsSpan(0, prefix).CopyTo(result);
            }
            else
            {
                memory.Read(0x1887474, prefix).CopyTo(result, 0);
            }
        }
        for (int index = 0; index < document.DirectorySuffix.Length; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(prefix + index * sizeof(ushort)), document.DirectorySuffix[index]);
        }
        document.DescriptionBank.CopyTo(result, ScanDirectoryLength);
        _ = NativeBattleScanTextResourcesReader.Read(memory, selected.Read(new ResourceKey("main/kernel.bin")), result);
        return result;
    }

    private static byte[] BuildCards(ResourceService selected, CardDocument? document)
    {
        if (document is not { SchemaVersion: 1, Changes.Length: > 0 and <= TripleTriadCatalog.CardCount * 5 } || document.Changes.Any(change => change is null ||
            change.Card is < 0 or >= TripleTriadCatalog.CardCount || !Enum.IsDefined(change.Field) ||
            (change.Field == CardField.Element ? change.Value != 0 && !System.Numerics.BitOperations.IsPow2(change.Value) : change.Value is < 1 or > 10)) ||
            document.Changes.Select(change => (change.Card, change.Field)).Distinct().Count() != document.Changes.Length)
        {
            throw new InvalidDataException("Card changes require distinct side ranks or native element values.");
        }
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(selected);
        ImmutableArray<TripleTriadCard> original = TripleTriadCatalog.ReadOriginalCards(memory);
        ImmutableArray<TripleTriadCard> effective = selected.GetSource<IGameTableOverrideSource>()?.TableOverrides?.Cards ?? original;
        byte[] rows = memory.Read(0xB96508, TripleTriadCatalog.CardCount * CardRowSize);
        foreach (TripleTriadCard card in effective)
        {
            int offset = card.Id * CardRowSize;
            rows[offset] = checked((byte)card.Top);
            rows[offset + 1] = checked((byte)card.Bottom);
            rows[offset + 2] = checked((byte)card.Left);
            rows[offset + 3] = checked((byte)card.Right);
            rows[offset + 4] = EncodeElement(card.Element);
        }
        foreach (CardChange change in document.Changes)
        {
            rows[change.Card * CardRowSize + (int)change.Field] = change.Value;
        }
        return rows;
    }

    private static byte[] BuildSalary(ResourceService selected, SalaryDocument? document)
    {
        if (document is not { SchemaVersion: 1, Changes.Length: > 0 and <= SalaryBytes / sizeof(ushort) } || document.Changes.Any(change => change is null ||
            !change.Low.HasValue && !change.High.HasValue || change.Rank is < 0 or >= SalaryBytes / sizeof(ushort)) ||
            document.Changes.Select(change => change.Rank).Distinct().Count() != document.Changes.Length)
        {
            throw new InvalidDataException("Salary changes require distinct ranks with at least one selected byte of their unsigned WORD.");
        }
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(selected);
        byte[] bytes = memory.Read(0xB8E474, SalaryBytes);
        if (selected.GetSource<IGameTableOverrideSource>()?.TableOverrides?.Salary is { } table)
        {
            for (int rank = 0; rank < table.Entries.Length; rank++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(rank * sizeof(ushort)), table.Entries[rank]);
            }
        }
        foreach (SalaryChange change in document.Changes)
        {
            int offset = change.Rank * sizeof(ushort);
            bytes[offset] = change.Low ?? bytes[offset];
            bytes[offset + 1] = change.High ?? bytes[offset + 1];
        }
        return bytes;
    }

    private static byte[] BuildImportedCardNames(ResourceService selected, CardTextDocument? document)
    {
        const int header = 2 + TripleTriadCatalog.CardCount * 2;
        if (document is not { SchemaVersion: 1, NameChanges.Length: <= 256, Descriptions.Length: NativeTableResources.IndexedCardDescriptions }
            || document.NameChanges.Any(change => change is null || change.BankOffset < header || change.Value == 0)
            || document.NameChanges.Select(change => change.BankOffset).Distinct().Count() != document.NameChanges.Length
            || document.Descriptions.Any(row => row is null || row.Length > 1024 || row.Contains((byte)0)))
        {
            throw new InvalidDataException("Card text requires bounded lower-card descriptions and distinct nonterminating name bytes.");
        }
        byte[] names = NativeTableResources.ReadCardNames(selected);
        if (names.Length < header || BinaryPrimitives.ReadUInt16LittleEndian(names) != TripleTriadCatalog.CardCount)
        {
            throw new InvalidDataException("The selected resource has no valid native card name directory.");
        }
        HashSet<int> available = [];
        for (int id = 0; id < TripleTriadCatalog.CardCount; id++)
        {
            int start = BinaryPrimitives.ReadUInt16LittleEndian(names.AsSpan(2 + id * 2));
            int end = start >= header && start < names.Length ? Array.IndexOf(names, (byte)0, start) : -1;
            if (end < 0)
            {
                throw new InvalidDataException($"The selected resource has no bounded card {id} name.");
            }
            for (int position = start; position < end; position++)
            {
                available.Add(position);
            }
        }
        foreach (NameByteChange change in document.NameChanges)
        {
            if (!available.Contains(change.BankOffset))
            {
                throw new InvalidDataException("A name change must affect an installed name glyph.");
            }
            names[change.BankOffset] = change.Value;
        }
        return names;
    }

    private static CardDocument ReadAuthoredCards(AuthoredCardValues? document)
    {
        if (document is not { SchemaVersion: 1, Cards.Length: > 0 and <= TripleTriadCatalog.CardCount } ||
            document.Cards.Any(card => card is null || card.Id is < 0 or >= TripleTriadCatalog.CardCount ||
                card.Element is { } element && !Enum.IsDefined(element) ||
                card is { Top: null, Bottom: null, Left: null, Right: null, Element: null }) ||
            document.Cards.Select(card => card.Id).Distinct().Count() != document.Cards.Length)
        {
            throw new InvalidDataException("A card definition requires distinct card IDs and one or more ranks or elements.");
        }
        List<CardChange> fields = [];
        foreach (CardValues card in document.Cards)
        {
            (CardField Field, byte? Value)[] edits = [(CardField.Top, card.Top), (CardField.Bottom, card.Bottom), (CardField.Left, card.Left), (CardField.Right, card.Right),
                (CardField.Element, card.Element is { } element ? EncodeElement(element) : null)];
            fields.AddRange(edits.Where(edit => edit.Value.HasValue).Select(edit => new CardChange(card.Id, edit.Field, edit.Value!.Value)));
        }
        return new(1, fields.ToArray());
    }

    private static byte EncodeElement(TripleTriadElement element)
    {
        return element == TripleTriadElement.None ? (byte)0 : checked((byte)(1 << ((int)element - 1)));
    }

    private static SalaryDocument ReadAuthoredSalary(AuthoredSalary? document)
    {
        if (document is not { SchemaVersion: 1, Salaries.Length: > 0 and <= SalaryBytes / sizeof(ushort) } ||
            document.Salaries.Any(salary => salary is null || salary.Gil % 10 != 0 || salary.Gil is < 0 or > ushort.MaxValue * 10))
        {
            throw new InvalidDataException("A salary amount must be a nonnegative multiple of ten Gil within the native range.");
        }
        return new(1, document.Salaries.Select(salary => new SalaryChange(salary.Rank, (byte)(salary.Gil / 10), (byte)((salary.Gil / 10) >> 8))).ToArray());
    }

    private static Dictionary<int, byte[]> ReadIndexedText(ResourceService selected, IndexedText[] rows, int count)
    {
        FF8Encoding encoding = NativeTextEncoding.Create(selected.Source.Language);
        Dictionary<int, byte[]> values = [];
        foreach (IndexedText row in rows)
        {
            if (row is null || row.Id < 0 || row.Id >= count || row.Text is null || row.Text.Length > 1024)
            {
                throw new InvalidDataException("Native text requires a valid target ID and bounded text.");
            }
            byte[] bytes = encoding.GetBytes(row.Text);
            if (bytes.Contains((byte)0) || !values.TryAdd(row.Id, bytes))
            {
                throw new InvalidDataException("Native text requires distinct target IDs and cannot contain a zero terminator.");
            }
        }
        return values;
    }
}
