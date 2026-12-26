using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial record Ff7BattleSummonModelDraw(bool FatChocobo, int Clip, int Frame, Ff7BattleSummonPosition Position, int Yaw)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ModelBank { get; init; }

    public int Pitch { get; init; }
    public int Scale { get; init; } = 4096;
    public int Transparency { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string ArchivePrefix => ModelBank ?? Ff7BattleSummonModel.ChocoMogBank(FatChocobo);

    public Matrix4x4 WorldTransform()
    {
        if (KnightBasis is not null)
        {
            return Matrix4x4.CreateScale(Scale / 4096f) * KnightRotation() * Matrix4x4.CreateTranslation(Position.ToVector());
        }
        return Matrix4x4.CreateRotationX(Pitch * (MathF.Tau / 4096)) * BattleRigidPose.WorldTransform(Position.ToVector(), Yaw * (MathF.Tau / 4096), new(Scale: Scale / 4096f));
    }
}
public readonly record struct Ff7BattleSummonPosition(int X, int Y, int Z)
{
    public System.Numerics.Vector3 ToVector() => new(X, Y, Z);
}

public sealed record Ff7BattleSummonClipSequence(IReadOnlyList<int> Clips, int? LoopFrom)
{
    public int HiddenFrames { get; init; }
    public bool FadeIn { get; init; }
}

public sealed record Ff7BattleSummonModel(Ff7BattleSummonAnimation Animation, IReadOnlyList<PcPolygonModel?> Parts, IReadOnlyList<PcTexture> Textures)
{
    public BattleModelData Model => Animation.Model;
    public Ff7BattleSummonClipSequence Sequence => Animation.Sequence;
    public BattleClipFrame Frame(int clip, int frame) => Animation.Frame(clip, frame);

    public static string ChocoMogBank(bool fatChocobo) => fatChocobo ? "debcyoda" : "mogurida";

    public static Ff7BattleSummonModel Load(LgpArchive archive, bool fatChocobo) => Load(archive, ChocoMogBank(fatChocobo));

    public static Ff7BattleSummonModel Load(LgpArchive archive, string prefix) => Ff7BattleSummonAnimation.Load(archive, prefix).LoadModel(archive);
}

/// <summary>One skeleton and clip bank shared by the action script, camera and renderer.</summary>
public sealed class Ff7BattleSummonAnimation
{
    private readonly int textureCount;
    private readonly IReadOnlyList<BattleClipFrame>?[] frames;

    public string Bank { get; }
    public BattleModelData Model { get; }
    public Ff7BattleSummonClipSequence Sequence { get; }

    private Ff7BattleSummonAnimation(string bank, BattleModelData model, Ff7BattleSummonClipSequence sequence, int textureCount)
    {
        Bank = bank;
        Model = model;
        Sequence = sequence;
        this.textureCount = textureCount;
        frames = new IReadOnlyList<BattleClipFrame>?[model.BodyClips.Count];
    }

    public BattleClipFrame Frame(int clip, int frame)
    {
        IReadOnlyList<BattleClipFrame>? animation = Volatile.Read(ref frames[clip]);
        if (animation is null)
        {
            IReadOnlyList<BattleClipFrame> decoded = BattleClipDecoder.Decode(Model.BodyClips[clip]);
            animation = Interlocked.CompareExchange(ref frames[clip], decoded, null) ?? decoded;
        }
        return animation[frame % animation.Count];
    }

    public static Ff7BattleSummonAnimation Load(LgpArchive archive, string prefix)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        byte[] skeleton = Read(archive, prefix + ".d");
        BattleModelData model = BattleModelData.Read(skeleton, Read(archive, prefix + ".a00"));
        uint textureCount = BinaryPrimitives.ReadUInt32LittleEndian(skeleton.AsSpan(24));
        if (textureCount > 100)
        {
            throw new InvalidDataException("The FFVII summon model has an invalid texture count.");
        }
        IReadOnlyList<LgpEntry> scripts = archive.Find(prefix + ".b");
        Ff7BattleSummonClipSequence sequence = scripts.Count switch
        {
            1 => ReadClipSequence(archive.ReadEntry(scripts[0]), model.BodyClips.Count),
            0 when model.BodyClips.Count == 1 => new(Array.AsReadOnly(new[] { 0 }), null),
            _ => throw new InvalidDataException("The FFVII summon model has no unique actor clip sequence.")
        };
        return new(prefix, model, sequence, (int)textureCount);
    }

    public Ff7BattleSummonModel LoadModel(LgpArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        PcPolygonModel?[] parts = new PcPolygonModel?[Model.Bones.Count];
        for (int index = 0; index < parts.Length; index++)
        {
            if (Model.Bones[index].HasModel)
            {
                parts[index] = PcPolygonModel.Read(Read(archive, $"{Bank}.p{index:D2}"));
            }
        }
        PcTexture[] textures = new PcTexture[textureCount];
        for (int index = 0; index < textures.Length; index++)
        {
            textures[index] = PcTexture.Read(Read(archive, $"{Bank}.t{index:D2}"));
        }
        return new(this, Array.AsReadOnly(parts), Array.AsReadOnly(textures));
    }

    private static byte[] Read(LgpArchive archive, string name)
    {
        IReadOnlyList<LgpEntry> entries = archive.Find(name);
        if (entries.Count != 1)
        {
            throw new InvalidDataException($"FFVII summon model member {name} is absent or ambiguous.");
        }
        return archive.ReadEntry(entries[0]);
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
        bool visible = true;
        bool fadeIn = false;
        int hiddenFrames = 0;
        byte wait = 0;
        for (int position = headerSize; position < allocation.Length; position++)
        {
            byte opcode = allocation[position];
            if (clips.Count == 0 && label is null && opcode is 0xE7 or 0xE1 or 0xF4 or 0xF3)
            {
                switch (opcode)
                {
                    case 0xE7 when position + 1 < allocation.Length:
                        visible = allocation[++position] != 0;
                        break;
                    case 0xE1:
                        fadeIn = true;
                        break;
                    case 0xF4 when position + 1 < allocation.Length:
                        wait = allocation[++position];
                        break;
                    case 0xF3 when !visible:
                        hiddenFrames += wait;
                        wait = 0;
                        break;
                    default:
                        throw new InvalidDataException("The FFVII model has an unsupported visibility or wait instruction.");
                }
            }
            else if (!visible)
            {
                throw new InvalidDataException("The FFVII model starts its clip sequence while hidden.");
            }
            else if (opcode < clipCount)
            {
                clips.Add(opcode);
            }
            else if (opcode == 0xC9)
            {
                label ??= clips.Count;
            }
            else if (clips.Count != 0 && (opcode == 0xF1 || opcode == 0xFE && position + 1 < allocation.Length && allocation[position + 1] == 0xC0))
            {
                return new(clips.AsReadOnly(), null) { HiddenFrames = hiddenFrames, FadeIn = fadeIn };
            }
            else if (opcode == 0xC1 && label is int start && start < clips.Count)
            {
                return new(clips.AsReadOnly(), start) { HiddenFrames = hiddenFrames, FadeIn = fadeIn };
            }
            else
            {
                throw new InvalidDataException($"The FFVII summon model has an unsupported actor clip opcode 0x{opcode:X2}.");
            }
        }
        throw new InvalidDataException("The FFVII summon model script has no terminal instruction.");
    }
}
