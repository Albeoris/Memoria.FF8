using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeCharacterInitialization
{
    private const string ClassicKernelSha256 = "E378FB8F198EDE3DAE858F0DED6670F9BA423AA79ABFFF7237E701DFC7F9E7F6";
    private const string RemasteredKernelSha256 = "6A9E9AA4B99B98AEC966D42537E9E119BF1BC1AF668CE8B791E7EAD00934397B";
    private const string SharedStatusPassiveFlagsSha256 = "5F072E4739C4B5CC796BDB779609A2E58D48588C9FB70252D130668DDB2FA914";
    public static bool NeedsLegacyGuardianForceDefinitions(GameState saved)
    {
        return saved.CharacterVitals?.LegacyGuardianForceRows.HasValue == true || NeedsCheckpoint(saved.EventState) || NeedsCheckpoint(saved.DepartingFieldState);

        static bool NeedsCheckpoint(JsonElement? checkpoint)
        {
            return checkpoint is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(nameof(GameState.CharacterVitals), out JsonElement vitals) &&
                vitals.ValueKind == JsonValueKind.Object && vitals.TryGetProperty(nameof(NativeCharacterVitals.LegacyGuardianForceRows), out JsonElement rows) && rows.ValueKind == JsonValueKind.Number;
        }
    }

    /// <summary>Completes omitted legacy GF data from the selected original initialization without replacing retained progression.</summary>
    public static GameState RestoreLegacyGuardianForceDefinitions(GameState saved, NativeCharacterVitals source)
    {
        source.Validate();
        if (source.LegacyGuardianForceRows.HasValue)
        {
            throw new InvalidDataException("Installing legacy GF definitions requires a complete original resource owner.");
        }
        JsonSerializerOptions checkpointOptions = new() { Converters = { new JsonStringEnumConverter() } };
        return saved with
        {
            CharacterVitals = saved.CharacterVitals is { } vitals ? Restore(vitals) : null,
            EventState = RestoreCheckpoint(saved.EventState),
            DepartingFieldState = RestoreCheckpoint(saved.DepartingFieldState)
        };

        NativeCharacterVitals Restore(NativeCharacterVitals vitals)
        {
            if (vitals.LegacyGuardianForceRows is not ushort legacyRows)
            {
                return vitals;
            }
            vitals.Validate();
            if (!string.Equals(vitals.InitOutSha256, source.InitOutSha256, StringComparison.OrdinalIgnoreCase) || !string.Equals(vitals.KernelSha256, source.KernelSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException("Restoring legacy GF definitions requires the saved original initialization and kernel.");
            }
            NativeGuardianForceVital[] rows = vitals.GuardianForces.ToArray();
            for (int id = 0; id < rows.Length; id++)
            {
                if ((legacyRows & (1 << id)) == 0)
                {
                    continue;
                }
                NativeGuardianForceVital retained = rows[id];
                NativeGuardianForceVital installed = source.GuardianForces[id];
                rows[id] = retained with
                {
                    LearnedBank = (vitals.LegacyGuardianForceFullLearnedBanks & (1 << id)) != 0 ? retained.LearnedBank : retained.LearnedBank with { Low = installed.LearnedBank.Low },
                    AbilityProgress = installed.AbilityProgress,
                    Learning = installed.Learning,
                    ForgottenAbilities = installed.ForgottenAbilities
                };
            }
            NativeCharacterVitals restored = vitals with { GuardianForces = rows, MenuDefinitions = vitals.MenuDefinitions ?? source.MenuDefinitions, LegacyGuardianForceRows = null, LegacyGuardianForceFullLearnedBanks = 0 };
            restored.Validate();
            return restored;
        }

        JsonElement? RestoreCheckpoint(JsonElement? checkpoint)
        {
            if (checkpoint is not { ValueKind: JsonValueKind.Object } value || !value.TryGetProperty(nameof(GameState.CharacterVitals), out JsonElement characters) ||
                characters.ValueKind != JsonValueKind.Object || !characters.TryGetProperty(nameof(NativeCharacterVitals.LegacyGuardianForceRows), out JsonElement rows) || rows.ValueKind != JsonValueKind.Number)
            {
                return checkpoint;
            }
            NativeCharacterVitals vitals = characters.Deserialize<NativeCharacterVitals>(checkpointOptions) ?? throw new InvalidDataException("Empty event character vitals.");
            NativeCharacterVitals restored = Restore(vitals);
            JsonObject result = JsonNode.Parse(value.GetRawText())!.AsObject();
            result[nameof(GameState.CharacterVitals)] = JsonSerializer.SerializeToNode(restored, checkpointOptions);
            return JsonSerializer.SerializeToElement(result);
        }
    }

    public static GameState RestoreMissingStatusPassiveFlags(GameState saved, NativeCharacterVitals source)
    {
        if (saved.CharacterVitals is not { } vitals || !vitals.Definitions.CharacterStatusPassiveFlags.IsDefault)
        {
            return saved;
        }
        JsonElement? RestoreCheckpoint(JsonElement? checkpoint)
        {
            if (checkpoint is not { } value || !value.TryGetProperty("CharacterVitals", out JsonElement characters) || characters.ValueKind == JsonValueKind.Null)
            {
                return checkpoint;
            }
            NativeCharacterVitals current = characters.Deserialize<NativeCharacterVitals>(new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } }) ?? throw new InvalidDataException("Empty event character vitals.");
            NativeCharacterVitals restored = RestoreMissingStatusPassiveFlags(current, source);
            JsonObject result = JsonNode.Parse(value.GetRawText())!.AsObject();
            result["CharacterVitals"]!["Definitions"]!["CharacterStatusPassiveFlags"] = JsonSerializer.SerializeToNode(restored.Definitions.CharacterStatusPassiveFlags);
            return JsonSerializer.SerializeToElement(result);
        }
        return saved with
        {
            CharacterVitals = RestoreMissingStatusPassiveFlags(vitals, source),
            EventState = RestoreCheckpoint(saved.EventState),
            DepartingFieldState = RestoreCheckpoint(saved.DepartingFieldState)
        };
    }

    /// <summary>Restores an omitted table from the same kernel or an authenticated identical vanilla flag table, preserving saved progress.</summary>
    public static NativeCharacterVitals RestoreMissingStatusPassiveFlags(NativeCharacterVitals saved, NativeCharacterVitals source)
    {
        saved.Validate();
        if (!saved.Definitions.CharacterStatusPassiveFlags.IsDefault)
        {
            return saved;
        }
        source.Validate();
        if (!string.Equals(saved.KernelSha256, source.KernelSha256, StringComparison.OrdinalIgnoreCase) && !HasCompatibleStatusPassiveFlags(saved.KernelSha256, source))
        {
            throw new NotSupportedException("Restoring character ability definitions requires the same kernel or an authenticated identical flag table.");
        }
        if (source.Definitions.CharacterStatusPassiveFlags.IsDefault || source.Definitions.CharacterStatusPassiveFlags.Length != 20)
        {
            throw new NotSupportedException("Restoring character ability definitions requires all twenty original kernel flag records.");
        }
        return saved with { Definitions = saved.Definitions with { CharacterStatusPassiveFlags = source.Definitions.CharacterStatusPassiveFlags } };
    }

    private static bool HasCompatibleStatusPassiveFlags(string savedKernel, NativeCharacterVitals source)
    {
        static bool KnownKernel(string hash) => hash.Equals(ClassicKernelSha256, StringComparison.OrdinalIgnoreCase) || hash.Equals(RemasteredKernelSha256, StringComparison.OrdinalIgnoreCase);
        ImmutableArray<uint> flags = source.Definitions.CharacterStatusPassiveFlags;
        if (!KnownKernel(savedKernel) || !KnownKernel(source.KernelSha256) || flags.IsDefault || flags.Length != 20)
        {
            return false;
        }
        Span<byte> bytes = stackalloc byte[20 * sizeof(uint)];
        for (int index = 0; index < flags.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[(index * sizeof(uint))..], flags[index]);
        }
        return Convert.ToHexString(SHA256.HashData(bytes)) == SharedStatusPassiveFlagsSha256;
    }

    public static NativeCharacterVitals Read(byte[] initial, byte[] kernel, NativeGuardianForceAbilityResource? abilityResource = null)
    {
        NativeInitialData.Validate(initial);
        abilityResource?.Validate(kernel, initial);
        int[] sections = NativeKernelDirectory.Read(kernel);
        ReadOnlySpan<byte> Section(int index, int recordSize, int count)
        {
            return NativeKernelDirectory.ReadRecords(kernel, sections, index, recordSize, count, count);
        }
        NativeStatCurve[] characters = new NativeStatCurve[11];
        ReadOnlySpan<byte> characterSection = Section(6, 36, characters.Length);
        for (int id = 0; id < characters.Length; id++)
        {
            ReadOnlySpan<byte> row = characterSection.Slice(id * 36, 36);
            characters[id] = new NativeStatCurve(row[6], row[7], row[8], row[9], row[10]);
        }
        ReadOnlySpan<byte> magicSection = NativeKernelDirectory.ReadMagic(kernel, sections);
        byte[] magicHitPoints = new byte[magicSection.Length / NativeKernelDirectory.MagicRecordSize];
        for (int id = 0; id < magicHitPoints.Length; id++)
        {
            magicHitPoints[id] = magicSection[id * NativeKernelDirectory.MagicRecordSize + 23];
        }
        NativeStatModifier[] passives = new NativeStatModifier[19];
        ReadOnlySpan<byte> passiveSection = Section(13, 8, passives.Length);
        for (int id = 0; id < passives.Length; id++)
        {
            ReadOnlySpan<byte> row = passiveSection.Slice(id * 8, 8);
            passives[id] = new NativeStatModifier(row[4], row[5], row[6]);
        }
        NativeStatCurve[] guardianForces = new NativeStatCurve[16];
        ImmutableArray<NativeGuardianForceLearningRule>[] learning = new ImmutableArray<NativeGuardianForceLearningRule>[16];
        ReadOnlySpan<byte> guardianForceSection = Section(2, 132, guardianForces.Length);
        for (int id = 0; id < guardianForces.Length; id++)
        {
            ReadOnlySpan<byte> row = guardianForceSection.Slice(id * 132, 132);
            guardianForces[id] = new NativeStatCurve(row[24], row[25], row[20], row[21], row[22]);
            NativeGuardianForceLearningRule[] rules = new NativeGuardianForceLearningRule[21];
            for (int index = 0; index < rules.Length; index++)
            {
                rules[index] = new NativeGuardianForceLearningRule(row[28 + index * 4], row[29 + index * 4], row[30 + index * 4]);
            }
            learning[id] = rules.ToImmutableArray();
        }
        NativeStatModifier[] guardianForceModifiers = new NativeStatModifier[9];
        ReadOnlySpan<byte> guardianForceModifierSection = Section(16, 8, guardianForceModifiers.Length);
        for (int id = 0; id < guardianForceModifiers.Length; id++)
        {
            ReadOnlySpan<byte> row = guardianForceModifierSection.Slice(id * 8, 8);
            guardianForceModifiers[id] = new NativeStatModifier(row[5], row[6], row[7]);
        }
        NativeStatDefinitions definitions = new(characters.ToImmutableArray(), magicHitPoints.ToImmutableArray(), passives.ToImmutableArray(), guardianForces.ToImmutableArray(), guardianForceModifiers.ToImmutableArray());
        List<byte> abilityPoints = [];
        ImmutableArray<uint>.Builder abilityDefinitions = ImmutableArray.CreateBuilder<uint>(116);
        int[] abilityCounts = [20, 19, 19, 20, 5, 9, 24];
        byte[] commandMappings = new byte[19];
        byte[] partyAbilityFlags = new byte[5];
        uint[] characterStatusFlags = new uint[20];
        for (int section = 11; section <= 17; section++)
        {
            ReadOnlySpan<byte> table = Section(section, 8, abilityCounts[section - 11]);
            for (int id = 0; id < abilityCounts[section - 11]; id++)
            {
                abilityPoints.Add(table[8 * id + 4]);
                abilityDefinitions.Add(BinaryPrimitives.ReadUInt32LittleEndian(table[(8 * id + 4)..]));
                if (section == 12)
                {
                    commandMappings[id] = table[8 * id + 5];
                }
                if (section == 15)
                {
                    partyAbilityFlags[id] = table[8 * id + 5];
                }
                if (section == 14)
                {
                    characterStatusFlags[id] = (uint)(table[8 * id + 5] | table[8 * id + 6] << 8 | table[8 * id + 7] << 16);
                }
            }
        }
        definitions = definitions with { CharacterStatusPassiveFlags = characterStatusFlags.ToImmutableArray(), AbilityExtensions = abilityResource?.Extensions ?? default };
        NativeGuardianForceMenuDefinitions menuDefinitions = new(learning.ToImmutableArray(), abilityPoints.ToImmutableArray(), commandMappings.ToImmutableArray(), partyAbilityFlags.ToImmutableArray())
        {
            Extensions = abilityResource?.Extensions ?? default,
            RemovedAbilities = abilityResource?.Removed ?? default,
            CanonicalInitializationGuardianForces = abilityResource?.CanonicalInitializationGuardianForces ?? default,
            CanonicalAbilityDefinitionWords = abilityDefinitions.MoveToImmutable(),
            BattleCommandDefinitionFingerprints = ReadBattleCommandDefinitionFingerprints(kernel, sections)
        };
        NativeCharacterVital[] records = new NativeCharacterVital[8];
        for (int index = 0; index < records.Length; index++)
        {
            ReadOnlySpan<byte> row = initial.AsSpan(1088 + index * 152, 152);
            byte character = row[8];
            if (character != index)
            {
                throw new NotSupportedException("New Game character identities differ from their native saved row initialization.");
            }
            NativeMagicStock[] inventory = new NativeMagicStock[32];
            for (int slot = 0; slot < inventory.Length; slot++)
            {
                inventory[slot] = new NativeMagicStock(row[16 + slot * 2], row[17 + slot * 2]);
            }
            ushort hp = BinaryPrimitives.ReadUInt16LittleEndian(row);
            NativeCharacterJunction junction = new(BinaryPrimitives.ReadUInt16LittleEndian(row[88..]), BinaryPrimitives.ReadUInt32LittleEndian(row[80..]), BinaryPrimitives.ReadUInt32LittleEndian(row[84..]), row.Slice(92, 20).ToArray());
            records[index] = new NativeCharacterVital(character, new NativeHpWord(hp, hp), BinaryPrimitives.ReadUInt16LittleEndian(row[150..]), junction, BinaryPrimitives.ReadUInt32LittleEndian(row[4..]), BinaryPrimitives.ReadUInt16LittleEndian(row[2..]), row[9], row.Slice(10, 6).ToArray(), inventory, BinaryPrimitives.ReadUInt16LittleEndian(row[148..]), BinaryPrimitives.ReadUInt16LittleEndian(row[144..])) { NativeByte90 = row[90], DeathCount = BinaryPrimitives.ReadUInt16LittleEndian(row[146..]), GuardianForceCompatibility = Enumerable.Range(0, 16).Select(gf => BinaryPrimitives.ReadUInt16LittleEndian(initial.AsSpan(1088 + index * 152 + 112 + gf * 2, 2))).ToArray() };
            records[index] = records[index].WithBonusSources(NativeStatBonusSources.FromInitial(records[index].HitPointBonus, records[index].StatBonuses));
        }
        NativeGuardianForceVital[] savedGuardianForces = new NativeGuardianForceVital[16];
        for (int id = 0; id < savedGuardianForces.Length; id++)
        {
            ReadOnlySpan<byte> row = initial.AsSpan(id * 68, 68);
            NativeGuardianForceLearnedBank learned = new(BinaryPrimitives.ReadUInt64LittleEndian(row[20..]), BinaryPrimitives.ReadUInt64LittleEndian(row[28..]));
            if (abilityResource is not null)
            {
                foreach (NativeGuardianForceInitialAbilityExtension initialAbility in abilityResource.InitialExtensions.Where(entry => entry.GuardianForce == id))
                {
                    learned = learned.Add(initialAbility.Ability);
                }
            }
            savedGuardianForces[id] = new NativeGuardianForceVital(BinaryPrimitives.ReadUInt32LittleEndian(row[12..]), row[17], BinaryPrimitives.ReadUInt16LittleEndian(row[18..]), learned, null, row.Slice(36, 21).ToArray().ToImmutableArray(), row[64], (uint)(row[65] | row[66] << 8 | row[67] << 16)) { NativeOpaqueBytes = new(row[16], row[57], row[58], row[59]), KillCount = BinaryPrimitives.ReadUInt16LittleEndian(row[60..]), DeathCount = BinaryPrimitives.ReadUInt16LittleEndian(row[62..]) };
        }
        NativeCharacterVitals state = new()
        {
            Version = 1,
            Rule = NativeCharacterVitals.InitializationRule,
            InitOutSha256 = Convert.ToHexString(SHA256.HashData(initial)),
            KernelSha256 = Convert.ToHexString(SHA256.HashData(kernel)),
            Records = records,
            CombatParty = initial.AsSpan(2724, 3).ToArray(),
            GuardianForces = savedGuardianForces,
            Definitions = definitions,
            MenuDefinitions = menuDefinitions,
            DreamWeapons = initial.AsSpan(2744, 3).ToArray(),
            // Executed52CA90(1) clears248 event-bank bytes, including188..193.
            JunctionPartyBackup = new byte[6],
            // Native56D9F0 clears the global junction flag; the template has no such global.
            DreamEnabled = false
        };
        // Capture template defaults while the only progression owner is the original init.out.
        ImmutableArray<ImmutableArray<GuardianForceAbilityTemplate>> templates = state.ResolveGuardianForceTemplates();
        state = state with { MenuDefinitions = menuDefinitions with { Templates = templates, SourceTemplates = templates, InitialStates = savedGuardianForces.Select(gf => new NativeGuardianForceInitialState(gf.LearnedBank, gf.AbilityProgress, gf.Learning, gf.ForgottenAbilities)).ToImmutableArray() } };
        state = state.RebuildParty();
        byte[] party = state.CombatParty.ToArray();
        for (int slot = 0; slot < party.Length; slot++)
        {
            if (party[slot] != 255 && (state.Records[party[slot]].MemberFlags & 1) == 0)
            {
                party[slot] = 255;
            }
        }
        if ((state.Records[0].MemberFlags & 1) == 0)
        {
            throw new NotSupportedException("Native New Game field-party Squall lacks its original membership flag.");
        }
        return state with { CombatParty = party };
    }

    private static ImmutableArray<string> ReadBattleCommandDefinitionFingerprints(byte[] kernel, int[] sections)
    {
        const int commandSize = 8;
        const int actionSize = 16;
        ReadOnlySpan<byte> commands = kernel.AsSpan(sections[0], sections[1] - sections[0]);
        ReadOnlySpan<byte> actions = kernel.AsSpan(sections[10], sections[11] - sections[10]);
        if (commands.Length % commandSize != 0 || actions.Length % actionSize != 0)
        {
            throw new InvalidDataException("Battle command definitions require complete command and additional action records.");
        }
        ImmutableArray<string>.Builder hashes = ImmutableArray.CreateBuilder<string>(commands.Length / commandSize);
        Span<byte> definition = stackalloc byte[4 + actionSize];
        for (int id = 0; id < hashes.Capacity; id++)
        {
            ReadOnlySpan<byte> command = commands.Slice(id * commandSize, commandSize)[4..];
            command.CopyTo(definition);
            int length = command.Length;
            if (BattleActionKernelReader.UsesAdditionalActionRecord(id))
            {
                int offset = command[0] * actionSize;
                if (offset > actions.Length - actionSize)
                {
                    throw new InvalidDataException($"Native command {id} points outside its additional action records.");
                }
                actions.Slice(offset, actionSize).CopyTo(definition[command.Length..]);
                length += actionSize;
            }
            hashes.Add(Convert.ToHexString(SHA256.HashData(definition[..length])));
        }
        return hashes.MoveToImmutable();
    }
}
