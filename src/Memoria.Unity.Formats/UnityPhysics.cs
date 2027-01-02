using System.Numerics;

namespace Memoria.Unity.Formats;

public sealed record UnityRigidbody(UnityReference Owner, float Mass, float Drag, float AngularDrag, bool UseGravity, bool Kinematic, byte Interpolation, int Constraints, int CollisionDetection);
public readonly record struct UnityCollider(UnityReference Owner, UnityReference Material, bool Trigger, bool Enabled);
public sealed record UnityBoxCollider(UnityCollider Collider, Vector3 Size, Vector3 Center);
public sealed record UnityCapsuleCollider(UnityCollider Collider, float Radius, float Height, int Direction, Vector3 Center);
public sealed record UnityMeshCollider(UnityCollider Collider, bool Convex, UnityReference Mesh);

public sealed partial class UnityArchive
{
    public UnityRigidbody ReadRigidbody(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 54);
        UnityReference owner = reader.Pointer();
        float mass = reader.Number();
        float drag = reader.Number();
        float angular = reader.Number();
        bool gravity = reader.Byte() != 0;
        bool kinematic = reader.Byte() != 0;
        byte interpolation = reader.Byte();
        reader.Align();
        UnityRigidbody body = new(owner, mass, drag, angular, gravity, kinematic, interpolation, reader.Int32(), reader.Int32());
        reader.Finish();
        return body;
    }

    public UnityMeshCollider ReadMeshCollider(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 64);
        UnityMeshCollider collider = new(ReadCollider(reader), AlignedFlag(reader), reader.Pointer());
        reader.Finish();
        return collider;
    }

    public UnityBoxCollider ReadBoxCollider(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 65);
        UnityBoxCollider collider = new(ReadCollider(reader), reader.Point(), reader.Point());
        reader.Finish();
        return collider;
    }

    public UnityCapsuleCollider ReadCapsuleCollider(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 136);
        UnityCapsuleCollider collider = new(ReadCollider(reader), reader.Number(), reader.Number(), reader.Int32(), reader.Point());
        reader.Finish();
        return collider;
    }

    private static UnityCollider ReadCollider(UnityReader reader)
    {
        return new UnityCollider(reader.Pointer(), reader.Pointer(), reader.Byte() != 0, AlignedFlag(reader));
    }
}
