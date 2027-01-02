using System.Buffers.Binary;
using Albeoris.Games.FF8.TextEncoding;
using Albeoris.Games.FF8.TextEncoding.Tags;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class BattleAssets
{
    private readonly Dictionary<(int Model, int MaximumLevel, byte? HpLinearCoefficient, bool ReadVitZeroResistance), NativeBattleEnemyTemplate> enemyTemplates = [];
    public NativeBattleEnemyTemplate ReadEnemyTemplate(int modelId, byte sceneLevel, int maximumLevel = GameplayLevelRules.DefaultMaximumLevel, byte? hpLinearCoefficient = null, bool readVitZeroResistance = false)
    {
        if (maximumLevel is < 1 or > GameplayLevelRules.HighestLevel)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumLevel));
        }
        if (enemyTemplates.TryGetValue((modelId, maximumLevel, hpLinearCoefficient, readVitZeroResistance), out NativeBattleEnemyTemplate? cached))
        {
            return cached with { SceneLevel = sceneLevel };
        }
        byte[] bytes = Read($"c0m{modelId:000}.dat");
        BattleEnemyNativeStats stats = BattleEnemyNativeStats.ReadMonster(bytes);
        int information = EnemyDrawInformation(bytes);
        NativeBattleDrawSlot[][] drawTables = ReadEnemyDrawTables(bytes, information);
        BattleDrawSpell[][] spells = drawTables.Select(band => band.Where(slot => slot.Id is > 0 and < 64).Select(slot => new BattleDrawSpell(slot.Id, slot.Resistance)).ToArray()).ToArray();
        int[][] guardianForces = drawTables.Select(band => band.Where(slot => slot.Id >= 64).Select(slot => slot.Id - 64).ToArray()).ToArray();
        NativeBattleEnemyLevel[] levels = new NativeBattleEnemyLevel[maximumLevel + 1];
        for (int level = 0; level < levels.Length; level++)
        {
            BattleEnemyNativeProjection projection = stats.Project(level, hpLinearCoefficient);
            int band = EnemyLevelBand(bytes, information, level);
            levels[level] = new(projection.MaximumHp, projection.Strength, projection.Vitality, projection.Magic, projection.Spirit, projection.Speed, projection.ElementDefenses.Select(value => (int)value).ToArray(), spells[band], guardianForces[band], band) { Evasion = projection.Evasion, BaseStatistics = projection.BaseStatistics.ToArray() };
        }
        NativeBattleEnemyTemplate template = new(sceneLevel, levels) { NativeDrawTables = drawTables, Information246 = ReadEnemyNativeInformation246(modelId), Information254 = ReadEnemyNativeEntryFlags(modelId), NativeMug = ReadEnemyNativeMugData(modelId), NativeSpecial = ReadNativeEnemySpecial(modelId), NativeCombatantFlags = ReadEnemyNativeCombatantFlags(modelId), NativeStatusAllocation = DecodeEnemyNativeStatusData(bytes, readVitZeroResistance) };
        enemyTemplates.Add((modelId, maximumLevel, hpLinearCoefficient, readVitZeroResistance), template);
        return template;
    }

    public int[] ReadEnemyDrawGuardianForces(int modelId, int level)
    {
        byte[] bytes = Read($"c0m{modelId:000}.dat");
        int sections = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        if (sections is not (2 or 11))
        {
            throw new NotSupportedException("Enemy GF Draw metadata requires the original information section.");
        }
        int information = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(sections == 11 ? 28 : 4));
        if (information < 0 || information > bytes.Length - 284)
        {
            throw new InvalidDataException("Enemy GF Draw metadata exceeds the original information section.");
        }
        int band = EnemyLevelBand(bytes, information, level);
        return Enumerable.Range(0, 4).Select(slot => (int)bytes[information + 260 + band * 8 + 2 * slot]).Where(id => id >= 64).Select(id => id - 64).ToArray();
    }

    private static (Range[] Callbacks, int TextIndices, int Text) ReadEnemyAiCallbacks(byte[] bytes, int section, int end)
    {
        if (section < 0 || end < section || end > bytes.Length || end - section < 16 || BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(section)) != 3)
        {
            throw new InvalidDataException("Enemy AI requires its original bounded script/text directory.");
        }
        int script = ReadOffset(section, 4);
        int textIndices = ReadOffset(section, 8);
        int text = ReadOffset(section, 12);
        if (script < section + 16 || script > textIndices - 20 || textIndices > text || (text - textIndices) % 2 != 0)
        {
            throw new InvalidDataException("Enemy AI script/text offsets are not ordered within their native section.");
        }
        Range[] callbacks = new Range[5];
        int start = ReadOffset(script, 0);
        for (int index = 0; index < callbacks.Length; index++)
        {
            int finish = index == 4 ? textIndices : ReadOffset(script, 4 * (index + 1));
            if (start < script + 20 || finish < start || finish > textIndices)
            {
                throw new InvalidDataException("Enemy AI callback exceeds its original script bank.");
            }
            callbacks[index] = start..finish;
            start = finish;
        }
        return (callbacks, textIndices, text);

        int ReadOffset(int origin, int index)
        {
            int relative = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(origin + index));
            if ((uint)relative > end - origin)
            {
                throw new InvalidDataException("Enemy AI offset exceeds its original section.");
            }
            return origin + relative;
        }
    }

    public NativeBattleAiDefinition ReadEnemyAi(int modelId, int level, bool includeDeathLifecycle = false)
    {
        byte[] bytes = Read($"c0m{modelId:000}.dat");
        int sections = bytes.Length >= 16 ? BinaryPrimitives.ReadInt32LittleEndian(bytes) : 0;
        if (sections is not (2 or 11))
        {
            throw new NotSupportedException("Enemy AI requires its original two- or eleven-section monster directory.");
        }
        int information = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(sections == 11 ? 28 : 4));
        int section = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(sections == 11 ? 32 : 8));
        int end = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(sections == 11 ? 36 : 12));
        if (information < 0 || information > bytes.Length - 246)
        {
            throw new InvalidDataException("Enemy AI requires its original bounded information section.");
        }
        (Range[] callbacks, int textIndices, int text) = ReadEnemyAiCallbacks(bytes, section, end);
        byte[][] scripts = Array.ConvertAll(callbacks, range => bytes[range]);
        int loadedEnd = sections == 11 ? BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(40)) : end;
        (string[] texts, byte[][] nameBuffers, string[] displayNames) = DecodeEnemyTextBank(bytes, textIndices, text, end, EnemyLanguage(modelId), loadedEnd);
        NativeBattleAiAbility[] abilities = new NativeBattleAiAbility[48];
        for (int index = 0; index < abilities.Length; index++)
        {
            int offset = information + 52 + 4 * index;
            byte command = bytes[offset];
            byte sequence = bytes[offset + 1];
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset + 2));
            if (command == 8)
            {
                if (id >= battleKernel.EnemyAttacks.Count)
                {
                    throw new InvalidDataException("Enemy AI ability references an absent original kernel attack.");
                }
                var attack = battleKernel.EnemyAttacks[id];
                abilities[index] = new(command, sequence, id, attack.AttackType, attack.AttackPower, (int)attack.Element, attack.Statuses0, attack.Statuses1, attack.StatusAttack) { NativeAttackFlags = (byte)attack.AttackFlags };
            }
            else
            {
                abilities[index] = new(command, sequence, id);
            }
        }
        int band = EnemyLevelBand(bytes, information, level);
        bool? deathSequenceReleasesAllocation = includeDeathLifecycle ? false : null;
        if (includeDeathLifecycle && sections == 11)
        {
            int modelSequenceStart = NativeBattleDatDirectory.Section(bytes, 4);
            int modelSequenceEnd = Enumerable.Range(0, sections).Select(index => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4 + 4 * index))).Where(offset => offset > modelSequenceStart).DefaultIfEmpty(bytes.Length).Min();
            deathSequenceReleasesAllocation = new BattleSequenceSet(bytes[modelSequenceStart..modelSequenceEnd]).DeathSequenceRequestsAllocationRelease();
        }
        return new NativeBattleAiDefinition(scripts, abilities, band, texts)
        {
            NameBuffers = nameBuffers, DisplayNames = displayNames, DeathSequenceReleasesAllocation = deathSequenceReleasesAllocation,
            HeapTextDirectory = sections == 11 && textIndices == text && text == loadedEnd ? new(text - section, EnemyLanguage(modelId)) : null
        };
    }

    private System.Collections.Immutable.ImmutableArray<string> ReadEnemyGraphicsTextBank(byte[] bytes, int modelId)
    {
        int sections = bytes.Length >= 16 ? BinaryPrimitives.ReadInt32LittleEndian(bytes) : 0;
        if (sections is not (2 or 11))
        {
            throw new InvalidDataException("Enemy graphics text requires its original DAT section directory.");
        }
        int section = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(sections == 11 ? 32 : 8));
        int end = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(sections == 11 ? 36 : 12));
        if (section < 0 || end > bytes.Length || end - section < 16 || BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(section)) != 3)
        {
            throw new InvalidDataException("Enemy graphics text requires its bounded original script/text section.");
        }
        int textIndices = checked(section + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(section + 8)));
        int text = checked(section + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(section + 12)));
        if (textIndices < section + 16 || textIndices > text || text > end || (text - textIndices) % 2 != 0)
        {
            throw new InvalidDataException("Enemy graphics text directory leaves its original section.");
        }
        (string[] texts, _, _) = DecodeEnemyTextBank(bytes, textIndices, text, end, EnemyLanguage(modelId));
        return System.Collections.Immutable.ImmutableArray.CreateRange(texts);
    }

    private (string[] Texts, byte[][] NameBuffers, string[] DisplayNames) DecodeEnemyTextBank(byte[] bytes, int textIndices, int text, int end, string language, int? loadedEnd = null)
    {
        int copyEnd = loadedEnd ?? end;
        if (copyEnd < end || copyEnd > bytes.Length)
        {
            throw new InvalidDataException("Enemy AI name source leaves its original loaded resource extent.");
        }
        string[] texts = new string[(text - textIndices) / 2];
        byte[][] nameBuffers = new byte[texts.Length][];
        string[] displayNames = new string[texts.Length];
        for (int index = 0; index < texts.Length; index++)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(textIndices + 2 * index));
            if (offset == ushort.MaxValue)
            {
                texts[index] = "";
                nameBuffers[index] = new byte[24];
                displayNames[index] = "";
                continue;
            }
            int start = checked(text + offset);
            if (start >= end)
            {
                throw new InvalidDataException("Enemy AI text exceeds its original text bank.");
            }
            int terminator = bytes.AsSpan(start, end - start).IndexOf((byte)0);
            if (terminator < 0)
            {
                throw new InvalidDataException("Enemy AI text has no original terminator.");
            }
            texts[index] = NativeTextEncoding.Create(language).GetString(bytes.AsSpan(start, terminator));
            //37 copies24 encoded bytes from the contiguous loaded resource, across text-section boundaries.
            nameBuffers[index] = start <= copyEnd - 24 ? bytes.AsSpan(start, 24).ToArray() : [];
            displayNames[index] = DecodeNativeNamePrefix(bytes.AsSpan(start, Math.Min(24, terminator)), language);
        }
        return (texts, nameBuffers, displayNames);
    }

    private static string DecodeNativeNamePrefix(ReadOnlySpan<byte> bytes, string language)
    {
        int complete = 0;
        while (complete < bytes.Length && bytes[complete] != 0)
        {
            TextTagCode code = (TextTagCode)bytes[complete];
            bool escaped = language is "ja" or "jp" && bytes[complete] is >= 0x19 and <= 0x1C or 0x1F;
            int width = escaped || code is TextTagCode.Char or TextTagCode.Var or TextTagCode.Key or TextTagCode.Color or TextTagCode.Pause or TextTagCode.Dialog or TextTagCode.Option or TextTagCode.Term or TextTagCode.Name ? 2 : 1;
            if (width > bytes.Length - complete)
            {
                break;
            }
            complete += width;
        }
        return NativeTextEncoding.Create(language).GetString(bytes[..complete]);
    }
}
