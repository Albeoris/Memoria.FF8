using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed record NativeGuardianForceAbilityIdentity([property: JsonRequired] int SourceId, [property: JsonRequired] int CanonicalId, string? ExtensionId = null);

public sealed record NormalizedGuardianForceAbilityResources(byte[] Kernel, byte[] Initialization, NativeGuardianForceAbilityResource AbilityResource);

/// <summary>Translates expressly mapped foreign ability references before any canonical reader consumes them.</summary>
public sealed record NativeGuardianForceAbilityIdentityMap([property: JsonRequired] int SchemaVersion, [property: JsonRequired] string SourceKernelSha256, [property: JsonRequired] string SourceInitSha256, [property: JsonRequired] NativeGuardianForceAbilityIdentity[] Rules, int[]? CanonicalInitializationGuardianForces = null, string? SourceMitemSha256 = null)
{
    public void Validate()
    {
        if (SchemaVersion != 1 || !IsHash(SourceKernelSha256) || !IsHash(SourceInitSha256) || Rules is null || Rules.Length is < 1 or > 254 || Rules.Any(rule => rule is null || rule.SourceId is < 1 or >= byte.MaxValue || (rule.ExtensionId is null ? rule.CanonicalId <= 0 || rule.CanonicalId >= NativeAbilityLayout.Original.Count : !NativeGuardianForceAbilityExtension.IsStableIdentity(rule.ExtensionId) || EngineGuardianAbilities.IsKnown(rule.ExtensionId) || rule.CanonicalId is < NativeGuardianForceAbilityExtension.FirstAbility or >= NativeGuardianForceAbilityExtension.EndAbility)) || Rules.Select(rule => rule.SourceId).Distinct().Count() != Rules.Length || Rules.Select(rule => rule.CanonicalId).Distinct().Count() != Rules.Length || Rules.Where(rule => rule.ExtensionId is not null).GroupBy(rule => rule.ExtensionId, StringComparer.Ordinal).Any(group => group.Count() > 1))
        {
            throw new InvalidDataException("GF ability translations require a one-to-one map, bounded identity assignments and both selected resource hashes.");
        }
        if (CanonicalInitializationGuardianForces is { } inherited && (inherited.Any(id => id is < 0 or >= 16) || inherited.Distinct().Count() != inherited.Length))
        {
            throw new InvalidDataException("Canonical New Game learned-bank ownership requires distinct native GF row IDs.");
        }
        if (SourceMitemSha256 is not null && !IsHash(SourceMitemSha256))
        {
            throw new InvalidDataException("Foreign GF teaching operands require their selected field item table fingerprint.");
        }
    }

    public byte[] NormalizeTeachingItems(byte[] sourceItems)
    {
        Validate();
        if (SourceMitemSha256 is null || !Matches(sourceItems, SourceMitemSha256) || sourceItems.Length is < 4 or > 1024 || sourceItems.Length % 4 != 0)
        {
            throw new InvalidDataException("GF teaching item translation requires the exact selected four-byte field item rows.");
        }
        Dictionary<int, int> map = Rules.ToDictionary(rule => rule.SourceId, rule => rule.CanonicalId);
        byte[] output = sourceItems.ToArray();
        for (int position = 0; position < output.Length; position += 4)
        {
            if (output[position] != 17 || output[position + 2] == 0)
            {
                continue;
            }
            byte source = output[position + 2];
            if (!map.TryGetValue(source, out int canonical))
            {
                throw new InvalidDataException($"Foreign field item {position / 4} teaches GF ability {source} without an explicit canonical identity.");
            }
            output[position + 2] = (byte)canonical;
        }
        return output;
    }

    public NormalizedGuardianForceAbilityResources Normalize(byte[] sourceKernel, byte[] sourceInitialization, byte[] canonicalKernel, byte[] canonicalInitialization, string language = "en")
    {
        ValidateSelectedResources(sourceKernel, sourceInitialization);
        NativeInitialData.Validate(sourceInitialization);
        NativeInitialData.Validate(canonicalInitialization);
        int[] sourceSections = NativeKernelDirectory.Read(sourceKernel);
        int[] canonicalSections = NativeKernelDirectory.Read(canonicalKernel);
        NativeAbilityLayout sourceLayout = NativeKernelDirectory.ReadAbilityLayout(sourceKernel, sourceSections);
        NativeAbilityLayout canonicalLayout = NativeAbilityLayout.Original;
        if (NativeKernelDirectory.ReadAbilityLayout(canonicalKernel, canonicalSections) != canonicalLayout)
        {
            throw new InvalidDataException("GF ability translations require canonical baseline ability records.");
        }

        Dictionary<int, int> sourcesByCanonical = new();
        Dictionary<int, int> canonicalBySource = new();
        List<NativeGuardianForceAbilityExtension> extensions = [];
        int[] sourceStarts = Starts(sourceLayout);
        foreach (NativeGuardianForceAbilityIdentity rule in Rules)
        {
            if (Group(sourceLayout, rule.SourceId) is not int group)
            {
                throw new InvalidDataException($"GF ability {rule.SourceId} leaves its source kernel groups.");
            }
            if (rule.ExtensionId is not null)
            {
                int record = sourceSections[11 + group] + (rule.SourceId - sourceStarts[group]) * 8;
                ReadOnlySpan<byte> row = sourceKernel.AsSpan(record, 8);
                string? Text(int field)
                {
                    int textSection = 41 + group;
                    ushort relative = BinaryPrimitives.ReadUInt16LittleEndian(sourceKernel.AsSpan(record + field));
                    if (relative == ushort.MaxValue)
                    {
                        return null;
                    }
                    ReadOnlySpan<byte> text = ReadTerminated(sourceKernel, sourceSections, textSection, relative);
                    return NativeTextEncoding.Create(language).GetString(text[..^1]);
                }
                extensions.Add(new(rule.ExtensionId, rule.CanonicalId, (NativeGuardianForceAbilityKind)group, row[4], row[5], row[6], row[7], Text(0), Text(2)));
            }
            else if (Group(canonicalLayout, rule.CanonicalId) == group)
            {
                ValidateCanonicalRole(sourceKernel, sourceSections, sourceStarts, canonicalKernel, canonicalSections, Starts(canonicalLayout), group, rule);
                sourcesByCanonical.Add(rule.CanonicalId, rule.SourceId);
            }
            else
            {
                throw new InvalidDataException($"GF ability {rule.SourceId} cannot map to canonical ability {rule.CanonicalId} in a different group.");
            }
            canonicalBySource.Add(rule.SourceId, rule.CanonicalId);
        }
        ImmutableArray<NativeGuardianForceAbilityExtension> builtExtensions = extensions.OrderBy(extension => extension.Ability).ToImmutableArray();
        NativeGuardianForceAbilityExtension.Validate(builtExtensions);

        byte Map(byte source, string owner)
        {
            if (source == 0)
            {
                return 0;
            }
            if (!canonicalBySource.TryGetValue(source, out int canonical))
            {
                throw new InvalidDataException($"Foreign {owner} references GF ability {source} without an explicit canonical identity.");
            }
            return (byte)canonical;
        }

        byte[][] payloads = Enumerable.Range(0, sourceSections.Length - 1).Select(index => sourceKernel.AsSpan(sourceSections[index], sourceSections[index + 1] - sourceSections[index]).ToArray()).ToArray();
        const int guardianRecordSize = 132;
        if (payloads[2].Length != 16 * guardianRecordSize)
        {
            throw new InvalidDataException("GF ability translation requires all sixteen complete learning tables.");
        }
        for (int guardian = 0; guardian < 16; guardian++)
        {
            for (int slot = 0; slot < 21; slot++)
            {
                int position = guardian * guardianRecordSize + 30 + slot * 4;
                payloads[2][position] = Map(payloads[2][position], $"kernel GF {guardian} learning slot {slot}");
            }
        }

        const int firstDataSection = 11;
        const int firstTextSection = 41;
        const int recordSize = 8;
        int[] targetStarts = Starts(canonicalLayout);
        for (int group = 0; group < 7; group++)
        {
            int dataSection = firstDataSection + group;
            int textSection = firstTextSection + group;
            int count = targetStarts[group + 1] - targetStarts[group];
            byte[] records = new byte[count * recordSize];
            using MemoryStream text = new();
            Dictionary<(bool Selected, ushort Offset), ushort> relocated = new();
            for (int index = 0; index < count; index++)
            {
                bool selected = sourcesByCanonical.TryGetValue(targetStarts[group] + index, out int mappedId);
                byte[] kernel = selected ? sourceKernel : canonicalKernel;
                int[] sections = selected ? sourceSections : canonicalSections;
                int record = selected ? mappedId - sourceStarts[group] : index;
                Span<byte> output = records.AsSpan(index * recordSize, recordSize);
                kernel.AsSpan(sections[dataSection] + record * recordSize, recordSize).CopyTo(output);
                foreach (int field in new[] { 0, 2 })
                {
                    Span<byte> offsetBytes = output[field..];
                    ushort relative = BinaryPrimitives.ReadUInt16LittleEndian(offsetBytes);
                    if (relative == ushort.MaxValue)
                    {
                        continue;
                    }
                    if (!relocated.TryGetValue((selected, relative), out ushort destination))
                    {
                        if (text.Length >= ushort.MaxValue)
                        {
                            throw new InvalidDataException("GF ability text exceeds its selected WORD-offset bank.");
                        }
                        destination = (ushort)text.Length;
                        text.Write(ReadTerminated(kernel, sections, textSection, relative));
                        relocated.Add((selected, relative), destination);
                    }
                    BinaryPrimitives.WriteUInt16LittleEndian(offsetBytes, destination);
                }
            }
            payloads[dataSection] = records;
            payloads[textSection] = text.ToArray();
        }

        byte[] initialization = sourceInitialization.ToArray();
        List<NativeGuardianForceInitialAbilityExtension> initialExtensions = [];
        const int guardianSaveRecordSize = 68;
        for (int id = 0; id < 16; id++)
        {
            Span<byte> row = initialization.AsSpan(id * guardianSaveRecordSize, guardianSaveRecordSize);
            ReadOnlySpan<byte> original = sourceInitialization.AsSpan(id * guardianSaveRecordSize, guardianSaveRecordSize);
            if (CanonicalInitializationGuardianForces?.Contains(id) == true)
            {
                ReadOnlySpan<byte> baseline = canonicalInitialization.AsSpan(id * guardianSaveRecordSize, guardianSaveRecordSize);
                if (!original.Slice(20, 16).SequenceEqual(baseline.Slice(20, 16)) || original[64] != baseline[64])
                {
                    throw new InvalidDataException($"Foreign initial GF {id} no longer matches the installed canonical learned bank or learning target declared for it.");
                }
                continue;
            }
            NormalizeGuardianProgress(row, original, id, "initial", Map, initialExtensions);
        }
        for (int id = 0; id < 8; id++)
        {
            Span<byte> row = initialization.AsSpan(1088 + id * 152, 152);
            for (int slot = 0; slot < 8; slot++)
            {
                byte source = row[80 + slot];
                byte canonical = source == byte.MaxValue ? (byte)0 : Map(source, $"initial character {id} equipped slot {slot}");
                int? group = canonical == 0 ? null : Group(sourceLayout, source);
                if (canonical != 0 && (slot < 4 ? group != 1 : group is not (2 or 3 or 4)))
                {
                    throw new InvalidDataException($"Foreign initial character {id} equipped slot {slot} references GF ability {source} of the wrong kind.");
                }
                row[80 + slot] = canonical;
            }
        }

        byte[] normalized = new byte[checked(sourceSections[0] + payloads.Sum(payload => payload.Length))];
        sourceKernel.AsSpan(0, sourceSections[0]).CopyTo(normalized);
        int positionInKernel = sourceSections[0];
        for (int index = 0; index < payloads.Length; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(normalized.AsSpan(4 + index * 4), positionInKernel);
            payloads[index].CopyTo(normalized, positionInKernel);
            positionInKernel += payloads[index].Length;
        }
        ImmutableArray<byte> removed = Enumerable.Range(1, canonicalLayout.Count - 1).Where(id => !sourcesByCanonical.ContainsKey(id)).Select(id => (byte)id).ToImmutableArray();
        return new(normalized, initialization, new(Convert.ToHexString(SHA256.HashData(normalized)), Convert.ToHexString(SHA256.HashData(initialization)), builtExtensions, removed, initialExtensions.ToImmutableArray(), (CanonicalInitializationGuardianForces ?? []).Select(id => (byte)id).ToImmutableArray(), this));
    }

    internal NativeGuardianForceAbilityResource NormalizeTutorialProgress(byte[] template, NativeGuardianForceAbilityResource selected)
    {
        Dictionary<int, int> identities = Rules.ToDictionary(rule => rule.SourceId, rule => rule.CanonicalId);
        byte Map(byte source, string owner)
        {
            if (source == 0)
            {
                return 0;
            }
            if (!identities.TryGetValue(source, out int canonical))
            {
                throw new InvalidDataException($"Foreign {owner} references GF ability {source} without an explicit canonical identity.");
            }
            return (byte)canonical;
        }

        List<NativeGuardianForceInitialAbilityExtension> learned = [];
        for (int id = 0; id < 16; id++)
        {
            Span<byte> row = template.AsSpan(id * 68, 68);
            NormalizeGuardianProgress(row, row.ToArray(), id, "tutorial", Map, learned);
        }
        for (int id = 0; id < 8; id++)
        {
            Span<byte> passives = template.AsSpan(1088 + id * 152 + 84, 4);
            for (int slot = 0; slot < passives.Length; slot++)
            {
                passives[slot] = passives[slot] == byte.MaxValue ? (byte)0 : Map(passives[slot], $"tutorial character {id} equipped passive {slot}");
            }
        }
        return selected with
        {
            InitializationSha256 = Convert.ToHexString(SHA256.HashData(template)),
            InitialExtensions = learned.ToImmutableArray(),
            CanonicalInitializationGuardianForces = []
        };
    }

    private static void NormalizeGuardianProgress(Span<byte> row, ReadOnlySpan<byte> original, int guardian, string sourceOwner, Func<byte, string, byte> map, List<NativeGuardianForceInitialAbilityExtension> extensions)
    {
        row.Slice(20, 16).Clear();
        row[20] = (byte)(original[20] & 1);
        for (int source = 1; source < 128; source++)
        {
            if ((original[20 + source / 8] & (1 << (source % 8))) == 0)
            {
                continue;
            }
            byte canonical = map((byte)source, $"{sourceOwner} GF {guardian} learned bank");
            if (canonical < 128)
            {
                row[20 + canonical / 8] |= (byte)(1 << (canonical % 8));
            }
            else
            {
                extensions.Add(new(guardian, canonical));
            }
        }
        if (row[64] != byte.MaxValue)
        {
            row[64] = map(row[64], $"{sourceOwner} GF {guardian} learning target");
        }
    }

    public void ValidateSelectedResources(byte[] sourceKernel, byte[] sourceInitialization)
    {
        Validate();
        if (!Matches(sourceKernel, SourceKernelSha256) || !Matches(sourceInitialization, SourceInitSha256))
        {
            throw new InvalidDataException("GF ability translations do not match the selected kernel and initialization resources.");
        }
    }

    private static ReadOnlySpan<byte> ReadTerminated(byte[] kernel, int[] sections, int section, ushort relative)
    {
        int size = sections[section + 1] - sections[section];
        if (relative >= size)
        {
            throw new InvalidDataException("GF ability text exceeds its selected WORD-offset bank.");
        }
        ReadOnlySpan<byte> original = kernel.AsSpan(sections[section] + relative, size - relative);
        int terminator = original.IndexOf((byte)0);
        if (terminator < 0)
        {
            throw new InvalidDataException("Selected GF ability text is not terminated within its section.");
        }
        return original[..(terminator + 1)];
    }

    private static void ValidateCanonicalRole(byte[] source, int[] sourceSections, int[] sourceStarts, byte[] canonical, int[] canonicalSections, int[] canonicalStarts, int group, NativeGuardianForceAbilityIdentity rule)
    {
        int section = 11 + group;
        ReadOnlySpan<byte> selected = source.AsSpan(sourceSections[section] + (rule.SourceId - sourceStarts[group]) * 8, 8);
        ReadOnlySpan<byte> original = canonical.AsSpan(canonicalSections[section] + (rule.CanonicalId - canonicalStarts[group]) * 8, 8);
        bool matches = (NativeGuardianForceAbilityKind)group switch
        {
            NativeGuardianForceAbilityKind.Junction or NativeGuardianForceAbilityKind.Character => selected[5..8].SequenceEqual(original[5..8]),
            NativeGuardianForceAbilityKind.Guardian => selected[5..7].SequenceEqual(original[5..7]),
            _ => selected[5] == original[5]
        };
        if (!matches)
        {
            throw new InvalidDataException($"Foreign GF ability {rule.SourceId} changes the native role of canonical ability {rule.CanonicalId}. Declare a distinct extension identity for it.");
        }
    }

    private static int[] Starts(NativeAbilityLayout layout) => [0, layout.FirstCommand, layout.FirstStat, layout.FirstCharacter, layout.FirstParty, layout.FirstGuardian, layout.FirstMenu, layout.Count];

    private static int? Group(NativeAbilityLayout layout, int id)
    {
        int[] starts = Starts(layout);
        for (int group = 0; group < starts.Length - 1; group++)
        {
            if (id >= starts[group] && id < starts[group + 1])
            {
                return group;
            }
        }
        return null;
    }

    private static bool IsHash(string value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static bool Matches(byte[] bytes, string hash) => Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase);
}
