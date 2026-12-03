using System.Buffers.Binary;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    public FieldWalkmesh ReadFieldWalkmesh(int fieldId)
    {
        string field = RequireFieldResourceName(fieldId);
        return FieldWalkmesh.Read(Read($"field/{field}", field + ".id"));
    }

    public FieldScriptActorModels PrepareFieldScriptActorModels(int fieldId)
    {
        string name = RequireFieldResourceName(fieldId);
        return new(fieldId, new($"field/{name}/chara.one"), ReadOne, ReadMainCharacter);
    }

    private byte[] ReadOne(int fieldId)
    {
        return Read($"field/{RequireFieldResourceName(fieldId)}", "chara.one");
    }
}

public sealed class FieldScriptActorModels
{
    private readonly int fieldId;
    private readonly Func<int, byte[]> readOne;
    private readonly Func<string, byte[]> readMainCharacter;
    private readonly Dictionary<int, byte[]> donorFiles = [];
    private readonly Dictionary<(int Field, int Model), int> imported = [];
    private readonly HashSet<(int Field, int Model)> importing = [];
    private readonly int originalCount;
    private byte[] one;

    internal FieldScriptActorModels(int fieldId, ResourceKey key, Func<int, byte[]> readOne, Func<string, byte[]> readMainCharacter)
    {
        this.fieldId = fieldId;
        this.readOne = readOne;
        this.readMainCharacter = readMainCharacter;
        Key = key;
        one = readOne(fieldId);
        originalCount = FieldModelReader.ReadDirectory(one).Count;
    }

    public ResourceKey Key { get; }
    public byte[]? Replacement => imported.Count > 0 ? one : null;

    public int Resolve(int? sourceField, int modelId, int idleAnimation, int walkAnimation, int runAnimation)
    {
        int slot;
        if (sourceField is null || sourceField == fieldId)
        {
            if ((uint)modelId >= originalCount)
            {
                throw new InvalidDataException($"Field {fieldId} has no model {modelId}.");
            }
            slot = modelId;
        }
        else
        {
            slot = Import(sourceField.Value, modelId);
        }
        FieldModel model = FieldModelReader.ReadSingle(one, readMainCharacter, slot);
        if (new[] { idleAnimation, walkAnimation, runAnimation }.Any(clip => (uint)clip >= model.Animations.Count || model.Animations[clip].Frames.Count == 0))
        {
            throw new InvalidDataException($"Field {sourceField ?? fieldId}, model {modelId} does not contain all selected nonempty actor animations.");
        }
        return slot;
    }

    private int Import(int sourceField, int modelId)
    {
        var key = (sourceField, modelId);
        if (imported.TryGetValue(key, out int slot))
        {
            return slot;
        }
        if (!importing.Add(key))
        {
            throw new InvalidDataException($"Field {sourceField}, model {modelId} uses a cyclic texture alias.");
        }
        if (!donorFiles.TryGetValue(sourceField, out byte[]? donor))
        {
            donor = readOne(sourceField);
            donorFiles.Add(sourceField, donor);
        }
        List<(int Start, int Length)> donorRanges = [];
        IReadOnlyList<NativeFieldOneModelEntry> donorEntries = FieldModelReader.ReadDirectory(donor, directoryRanges: donorRanges);
        if ((uint)modelId >= donorEntries.Count)
        {
            throw new InvalidDataException($"Field {sourceField} has no model {modelId}.");
        }
        NativeFieldOneModelEntry entry = donorEntries[modelId];
        int? textureAlias = entry.Flag >> 28 == 0xA ? Import(sourceField, (byte)(entry.Flag >> 20)) : null;
        List<(int Start, int Length)> ranges = [];
        IReadOnlyList<NativeFieldOneModelEntry> entries = FieldModelReader.ReadDirectory(one, directoryRanges: ranges);
        if (entries.Count >= 100)
        {
            throw new InvalidDataException($"Field {fieldId} exceeds its native ONE model directory.");
        }
        (int donorStart, int donorLength) = donorRanges[modelId];
        int directoryEnd = ranges.Count == 0 ? sizeof(uint) : ranges[^1].Start + ranges[^1].Length;
        if (entries.Any(item => item.Offset < directoryEnd) || entry.Offset < donorRanges[^1].Start + donorRanges[^1].Length)
        {
            throw new InvalidDataException("A native ONE model overlaps its directory.");
        }
        int payloadStart = checked(one.Length + donorLength);
        byte[] replacement = new byte[checked(payloadStart + entry.Size)];
        one.AsSpan(0, directoryEnd).CopyTo(replacement);
        donor.AsSpan(donorStart, donorLength).CopyTo(replacement.AsSpan(directoryEnd));
        one.AsSpan(directoryEnd).CopyTo(replacement.AsSpan(directoryEnd + donorLength));
        donor.AsSpan(entry.Offset, entry.Size).CopyTo(replacement.AsSpan(payloadStart));
        BinaryPrimitives.WriteUInt32LittleEndian(replacement, (uint)entries.Count + 1);
        for (int index = 0; index < entries.Count; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(replacement.AsSpan(ranges[index].Start), (uint)(entries[index].Offset + donorLength - 4));
        }
        BinaryPrimitives.WriteUInt32LittleEndian(replacement.AsSpan(directoryEnd), (uint)(payloadStart - 4));
        if (textureAlias is int alias)
        {
            uint remappedFlag = (entry.Flag & ~0x0FF00000u) | ((uint)alias << 20);
            BinaryPrimitives.WriteUInt32LittleEndian(replacement.AsSpan(directoryEnd + 12), remappedFlag);
        }
        one = replacement;
        slot = entries.Count;
        imported.Add(key, slot);
        importing.Remove(key);
        return slot;
    }
}
