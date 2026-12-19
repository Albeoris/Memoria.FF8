using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

/// <summary>Reads original game strings with stable resource identities and optional single-byte glyph mappings.</summary>
public static partial class Ff7GameTextExport
{
    public static IReadOnlyDictionary<string, string> Kernel(ReadOnlySpan<byte> kernel2, bool japanese = false, Func<byte, string>? glyph = null)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        IReadOnlyList<ReadOnlyMemory<byte>> sections = KernelTextArchive.Read(kernel2);
        for (int section = 0; section < sections.Count; section++)
        {
            IReadOnlyList<string> values = ReadKernelSection(sections[section].Span, japanese, glyph);
            for (int index = 0; index < values.Count; index++)
            {
                result.Add(Ff7TextKeys.Kernel(section, index), values[index]);
            }
        }
        return result;
    }

    internal static IReadOnlyList<string> ReadKernelSection(ReadOnlySpan<byte> source, bool japanese, Func<byte, string>? glyph = null)
    {
        int length = source.Length < 2 ? 0 : BinaryPrimitives.ReadUInt16LittleEndian(source);
        if (length == 0 || (length & 1) != 0)
        {
            throw new InvalidDataException("A kernel text section needs a word-aligned string directory.");
        }
        IReadOnlyList<ReadOnlyMemory<byte>> rows = KernelTextArchive.ReadExpandedStrings(source, length / 2, japanese: japanese);
        return rows.Select(row => Ff7BattleText.Decode(row.Span, japanese, glyph)).ToArray();
    }

    public static IReadOnlyDictionary<string, string> Characters(ReadOnlySpan<byte> kernelBin, bool japanese = false, Func<byte, string>? glyph = null)
    {
        IReadOnlyList<KernelSection> sections = KernelArchive.Read(kernelBin);
        if (sections.Count <= 3)
        {
            throw new InvalidDataException("FFVII kernel initial game section is absent.");
        }
        KernelInitialData initial = KernelInitialData.Read(sections[3].Data.Span);
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        for (int slot = 0; slot < initial.Characters.Count; slot++)
        {
            result.Add(Ff7TextKeys.InitialName(slot), Ff7BattleText.Decode(initial.Characters[slot].EncodedName.Span, japanese, glyph));
        }
        return result;
    }

    public static IReadOnlyDictionary<string, string> Scenes(ReadOnlySpan<byte> sceneBin, bool japanese = false, Func<byte, string>? glyph = null)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach (SceneFormation formation in SceneArchive.Read(sceneBin).Where(formation => formation.FormationId % 4 == 0))
        {
            int scene = formation.FormationId / 4;
            foreach (SceneEnemyReward enemy in formation.EnemyRewards)
            {
                if (enemy.EnemyId != -1)
                {
                    result.Add(Ff7TextKeys.SceneEnemy(scene, enemy.EnemyId), Ff7BattleText.Decode(enemy.Name.Span, japanese, glyph, fixedWidth: true));
                }
            }
            foreach (SceneBattleAttack attack in SceneBattleData.Read(formation).Attacks)
            {
                result.Add(Ff7TextKeys.SceneAttack(scene, attack.Slot), Ff7BattleText.Decode(attack.Name.Span, japanese, glyph, fixedWidth: true));
            }
            AddMessages(true);
            AddMessages(false);

            void AddMessages(bool enemies)
            {
                foreach ((int owner, int callback, ReadOnlyMemory<byte> script) in SceneBattleData.ReadSceneScripts(formation, enemies))
                {
                    IReadOnlyList<Range> messages = Ff7BattleText.MessageRanges(script.Span, japanese);
                    for (int index = 0; index < messages.Count; index++)
                    {
                        string key = enemies ? Ff7TextKeys.EnemyMessage(scene, owner, callback, index) : Ff7TextKeys.FormationMessage(owner, callback, index);
                        result.Add(key, Ff7BattleText.Decode(script.Span[messages[index]], japanese, glyph));
                    }
                }
            }
        }
        return result;
    }
}
