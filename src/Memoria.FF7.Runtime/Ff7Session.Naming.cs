using System.Buffers.Binary;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private Ff7CharacterNamingResources NamingResources => installation.CharacterNaming;

    private byte NamingIdentity(Ff7Menu menu)
    {
        if (menu.Mode != 6 || (uint)menu.Parameter >= NamingResources.SaveRecordIds.Count)
        {
            throw new InvalidDataException("The naming menu selects an unsupported native character identity.");
        }
        return checked((byte)menu.Parameter);
    }

    private void BeginNativeNaming(Ff7Menu menu)
    {
        byte identity = NamingIdentity(menu);
        if (!NamingResources.ResetsRecord(identity))
        {
            return;
        }
        int physical = NamingResources.RecordId(identity);
        Ff7CharacterState original = Progress.Characters.Single(character => character.Id == physical);
        byte[] record = NamingResources.CreateTemplate(identity);
        bool japanese = installation.Language == "ja";
        string name = japanese ? original.Name : Ff7NativeSaveSlot.ReadText(record.AsSpan(16, 12));
        if (japanese && !FieldText.TryEncodeName(name, japanese, record.AsSpan(16, 12)))
        {
            throw new InvalidDataException("A native FFVII character name does not fit its Japanese save record.");
        }
        Ff7CharacterState initialized = ProjectNamingRecord(original, record, record[1], name);
        Ff7Progress prepared = Progress with { Characters = Progress.Characters.Select(character => character.Id == physical ? initialized : character).ToArray() };
        prepared.Validate();
        Progress = prepared;
    }

    private void CompleteNativeNaming(Ff7Menu menu, string? nativeName)
    {
        byte identity = NamingIdentity(menu);
        int physical = NamingResources.RecordId(identity);
        Ff7CharacterState original = Progress.Characters.Single(character => character.Id == physical);
        if (original.NativeRecord[0] != identity)
        {
            throw new NotSupportedException("The naming menu's saved character profile has not undergone its required native initialization.");
        }
        byte[] record = original.NativeRecord.ToArray();
        string name = original.Name;
        if (nativeName is not null)
        {
            // A presentation default may have no representation in the twelve-byte native record.
            string defaultName = Ff7GameTextExport.OriginalCharacterName(installation, identity);
            bool useTemplate = NamingResources.ResetsRecord(identity) && original.Name == Ff7GameTextExport.OriginalTemplateName(installation, identity);
            bool useDefault = nativeName == defaultName || nativeName == Ff7GameTextExport.CharacterName(installation, identity)
                || useTemplate && (nativeName == original.Name || nativeName == Ff7CharacterDisplayName.Localize(installation, identity, original.Name));
            string encodedName = useDefault ? defaultName : nativeName;
            if ((!useDefault && encodedName.Length is < 1 or > 9) || !FieldText.TryEncodeName(encodedName, installation.Language == "ja", record.AsSpan(16, 12)))
            {
                throw new ArgumentException("FFVII names require one through nine supported font characters.", nameof(nativeName));
            }
            name = encodedName;
        }
        int level = original.Level;
        Ff7BattleRngState? randomState = Progress.BattleRng;
        if (!NamingResources.SkipsJoin(identity))
        {
            battleKernel ??= KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
            Ff7BattleRng random = new(battleKernel[2].Data.Span, randomState ?? new(new byte[8]));
            Ff7NativeGrowth growth = new(KernelGrowthTables.Read(battleKernel[2].Data.Span));
            record = growth.InitializeJoin(record, Progress.Characters, Progress.AvailableCharacters, random, null, level, AutolevelCharacterCap, out level);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(46)));
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(48), BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(50)));
            randomState = random.Capture();
        }
        Ff7CharacterState completed = ProjectNamingRecord(original, record, level, name);
        Ff7Progress prepared = Progress with { Characters = Progress.Characters.Select(character => character.Id == physical ? completed : character).ToArray(), BattleRng = randomState };
        prepared.Validate();
        Progress = prepared;
    }

    private static Ff7CharacterState ProjectNamingRecord(Ff7CharacterState original, byte[] record, int level, string name)
    {
        return original with
        {
            Name = name,
            Level = level,
            Experience = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(60)),
            HitPoints = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(44)),
            MagicPoints = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(48)),
            NativeRecord = record
        };
    }

    private void FlushNativePartyStatistics()
    {
        if (!Progress.NativePartyStatisticsDirty)
        {
            return;
        }
        PublishNativeMenuPartyStatistics();
        Progress = Progress with { NativePartyStatisticsDirty = false };
    }
}
