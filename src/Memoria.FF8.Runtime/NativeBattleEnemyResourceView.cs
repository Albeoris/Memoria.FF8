using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public static class NativeBattleEnemyResourceView
{
    internal static bool UsesSharedStaging(NativeBattleModelCpuResourceRow row)
    {
        ReadOnlySpan<int> fields = [12, 16, 20, 24, 44, 48];
        foreach (int field in fields)
        {
            if (row.Fields.TryGetValue(field, out NativeBattleModelCpuReference? reference) && reference is { IsOwnedResource: false })
            {
                return true;
            }
        }
        return false;
    }

    public static NativeBattleGraphicsResource Resolve(NativeBattleModelCpuResources cpu, NativeBattleFileStaging staging, int index, NativeBattleGraphicsResource original)
    {
        return Resolve(cpu, staging, index, original, null);
    }

    internal static NativeBattleGraphicsResource Resolve(NativeBattleModelCpuResources cpu, NativeBattleFileStaging staging, int index, NativeBattleGraphicsResource original, NativeBattleEnemyResourceSections? sections)
    {
        NativeBattleModelCpuResourceRow row = cpu.Rows[index];
        NativeBattleModelCpuReference? selectedGeometry = null;
        NativeBattleModelCpuReference skeleton = row.Require(12);
        int boneCount = NativeBattleModelEnemyHeap.Read(cpu, staging, skeleton, 1)[0];
        int skeletonLength = checked(16 + boneCount * 48);
        (byte[] bytes, bool[] known) = NativeBattleModelResourceView.Open(cpu, staging, skeleton, skeletonLength).ReadSnapshot(0, skeletonLength);
        NativeBattlePoseSource pose = new(ImmutableCollectionsMarshal.AsImmutableArray(bytes), Block(20)) { SkeletonKnownBytes = ImmutableCollectionsMarshal.AsImmutableArray(known) };
        pose = pose with { Model8FBoneAliases = original.PoseSource?.Model8FBoneAliases ?? [] };
        bool camera = row.Fields.TryGetValue(44, out NativeBattleModelCpuReference? cameraReference) ? cameraReference is not null : throw new NotSupportedException("Native enemy action-camera pointer remains unknown.");
        NativeBattleGraphicsResource result = original with { PoseSource = pose, AnimationFrames = NativeBattlePoseDecoder.ReadFrameCounts(pose.Animations.AsSpan()), SequenceSection = Block(24), Geometry = Geometry(), PilotGeometryResource = selectedGeometry, GeometryRelocated507550 = true, HasActionCamera = camera, ActionCameraBank = camera ? new(Block(44)) : null, TextureAnimations = row.Fields.TryGetValue(48, out NativeBattleModelCpuReference? motion) && motion is not null ? Block(48) : [] };
        result.Validate();
        return result;

        ImmutableArray<byte> Block(int field)
        {
            int length = row.Lengths.TryGetValue(field, out int known) ? known : throw new NotSupportedException("Native enemy resource section extent remains unknown.");
            NativeBattleModelResourceView view = NativeBattleModelResourceView.Open(cpu, staging, row.Require(field), length);
            return sections is null ? ImmutableCollectionsMarshal.AsImmutableArray(view.Read(0, length)) : sections.ReadBlock(field, view);
        }

        ImmutableArray<NativeBattleRawMesh> Geometry()
        {
            NativeBattleModelCpuReference reference = row.Require(16);
            selectedGeometry = reference;
            int length = row.Lengths.TryGetValue(16, out int known) ? known : throw new NotSupportedException("Native enemy geometry extent remains unknown.");
            NativeBattleModelResourceView view = NativeBattleModelResourceView.Open(cpu, staging, reference, length);
            return sections is null ? NativeBattleRawGeometryReader.Read(view.ReadMemory(0, length), boneCount) : sections.ReadGeometry(view, boneCount);
        }
    }
}

/// <summary>Keep one current value per section after its live owner has supplied the actual slice.</summary>
internal sealed class NativeBattleEnemyResourceSections
{
    private readonly Dictionary<int, (ReadOnlyMemory<byte> Source, ImmutableArray<byte> Bytes)> blocks = [];
    private ReadOnlyMemory<byte> geometrySource;
    private int boneCount;
    private ImmutableArray<NativeBattleRawMesh> geometry;

    public ImmutableArray<byte> ReadBlock(int field, NativeBattleModelResourceView view)
    {
        ReadOnlyMemory<byte> source = view.ReadMemory(0, view.Length);
        if (blocks.TryGetValue(field, out var cached) && (cached.Source.Equals(source) || cached.Source.Span.SequenceEqual(source.Span)))
        {
            return cached.Bytes;
        }
        ImmutableArray<byte> bytes = ImmutableCollectionsMarshal.AsImmutableArray(source.ToArray());
        blocks[field] = (source, bytes);
        return bytes;
    }

    public ImmutableArray<NativeBattleRawMesh> ReadGeometry(NativeBattleModelResourceView view, int bones)
    {
        ReadOnlyMemory<byte> source = view.ReadMemory(0, view.Length);
        if (!geometry.IsDefault && boneCount == bones && (geometrySource.Equals(source) || geometrySource.Span.SequenceEqual(source.Span)))
        {
            return geometry;
        }
        ImmutableArray<NativeBattleRawMesh> parsed = NativeBattleRawGeometryReader.Read(source, bones);
        geometrySource = source;
        boneCount = bones;
        geometry = parsed;
        return parsed;
    }
}
