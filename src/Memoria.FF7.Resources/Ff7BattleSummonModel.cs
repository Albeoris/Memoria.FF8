using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleSummonModelDraw(bool FatChocobo, int Clip, int Frame, Ff7BattleSummonPosition Position, int Yaw)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ModelBank { get; init; }

    public int Pitch { get; init; }
    public int Scale { get; init; } = 4096;
    public int Transparency { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string ArchivePrefix => ModelBank ?? Ff7BattleSummonModel.ChocoMogBank(FatChocobo);
}
public readonly record struct Ff7BattleSummonPosition(int X, int Y, int Z)
{
    public System.Numerics.Vector3 ToVector() => new(X, Y, Z);
}

public sealed record Ff7BattleSummonClipSequence(IReadOnlyList<int> Clips, int? LoopFrom);

public sealed record Ff7BattleSummonModel(BattleModelData Model, IReadOnlyList<PcPolygonModel?> Parts, IReadOnlyList<PcTexture> Textures)
{
    private readonly Dictionary<int, IReadOnlyList<BattleClipFrame>> frames = [];

    public Ff7BattleSummonClipSequence? Sequence { get; init; }

    public BattleClipFrame Frame(int clip, int frame)
    {
        if (!frames.TryGetValue(clip, out IReadOnlyList<BattleClipFrame>? animation))
        {
            animation = BattleClipDecoder.Decode(Model.BodyClips[clip]);
            frames.Add(clip, animation);
        }
        return animation[frame % animation.Count];
    }

    public static string ChocoMogBank(bool fatChocobo) => fatChocobo ? "debcyoda" : "mogurida";

    public static Ff7BattleSummonModel Load(LgpArchive archive, bool fatChocobo) => Load(archive, ChocoMogBank(fatChocobo));

    public static Ff7BattleSummonModel Load(LgpArchive archive, string prefix)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        byte[] skeleton = Read(".d");
        BattleModelData model = BattleModelData.Read(skeleton, Read(".a00"));
        PcPolygonModel?[] parts = new PcPolygonModel?[model.Bones.Count];
        for (int index = 0; index < parts.Length; index++)
        {
            if (model.Bones[index].HasModel)
            {
                parts[index] = PcPolygonModel.Read(Read($".p{index:D2}"));
            }
        }
        uint textureCount = BinaryPrimitives.ReadUInt32LittleEndian(skeleton.AsSpan(24));
        if (textureCount > 100)
        {
            throw new InvalidDataException("The FFVII summon model has an invalid texture count.");
        }
        PcTexture[] textures = new PcTexture[textureCount];
        for (int index = 0; index < textures.Length; index++)
        {
            textures[index] = PcTexture.Read(Read($".t{index:D2}"));
        }
        IReadOnlyList<LgpEntry> scripts = archive.Find(prefix + ".b");
        Ff7BattleSummonClipSequence sequence = scripts.Count switch
        {
            1 => ReadClipSequence(archive.ReadEntry(scripts[0]), model.BodyClips.Count),
            0 when model.BodyClips.Count == 1 => new(Array.AsReadOnly(new[] { 0 }), null),
            _ => throw new InvalidDataException("The FFVII summon model has no unique actor clip sequence.")
        };
        return new(model, Array.AsReadOnly(parts), Array.AsReadOnly(textures)) { Sequence = sequence };

        byte[] Read(string suffix)
        {
            IReadOnlyList<LgpEntry> entries = archive.Find(prefix + suffix);
            if (entries.Count != 1)
            {
                throw new InvalidDataException($"FFVII summon model member {prefix + suffix} is absent or ambiguous.");
            }
            return archive.ReadEntry(entries[0]);
        }
    }

    private static Ff7BattleSummonClipSequence ReadClipSequence(ReadOnlySpan<byte> allocation, int clipCount)
    {
        const int headerSize = 56;
        if (allocation.Length <= headerSize || BinaryPrimitives.ReadUInt32LittleEndian(allocation) != headerSize)
        {
            throw new InvalidDataException("The native FFVII summon model script header is invalid.");
        }
        List<int> clips = [];
        int? label = null;
        for (int position = headerSize; position < allocation.Length; position++)
        {
            byte opcode = allocation[position];
            if (opcode < clipCount)
            {
                clips.Add(opcode);
            }
            else if (opcode == 0xC9)
            {
                label ??= clips.Count;
            }
            else if (clips.Count != 0 && (opcode == 0xF1 || opcode == 0xFE && position + 1 < allocation.Length && allocation[position + 1] == 0xC0))
            {
                return new(clips.AsReadOnly(), null);
            }
            else if (opcode == 0xC1 && label is int start && start < clips.Count)
            {
                return new(clips.AsReadOnly(), start);
            }
            else
            {
                throw new InvalidDataException($"The FFVII summon model has an unsupported actor clip opcode 0x{opcode:X2}.");
            }
        }
        throw new InvalidDataException("The FFVII summon model script has no terminal instruction.");
    }
}
