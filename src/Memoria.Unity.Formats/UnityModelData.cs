using System.Numerics;

namespace Memoria.Unity.Formats;

internal static class UnityModelData
{
    internal static UnityReader Open(UnityArchive archive, UnityObject asset, int expectedClass)
    {
        if (asset.ClassId != expectedClass)
        {
            throw new InvalidDataException($"Unity object {asset.PathId} has class {asset.ClassId}, expected {expectedClass}.");
        }

        return Reader(archive.ReadObject(asset));
    }

    internal static UnityReader Reader(byte[] bytes)
    {
        return new UnityReader(new MemoryStream(bytes, writable: false), 0, bytes.Length);
    }

    internal static UnityObject Resolve(this UnityArchive archive, long id)
    {
        return archive.Objects.TryGetValue(id, out UnityObject? asset) ? asset : throw new InvalidDataException($"Unresolved Unity object reference {id}.");
    }

    internal static long Reference(this UnityReader reader)
    {
        if (reader.Int32() != 0)
        {
            throw new NotSupportedException("External model references require a linked Unity archive.");
        }

        return reader.Int64();
    }

    internal static long[] References(this UnityReader reader)
    {
        long[] result = new long[reader.Count(12)];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = reader.Reference();
        }

        return result;
    }

    internal static float Number(this UnityReader reader, bool allowInfinity = false)
    {
        float value = BitConverter.Int32BitsToSingle(reader.Int32());
        if (float.IsNaN(value) || (!allowInfinity && !float.IsFinite(value)))
        {
            throw new InvalidDataException("Invalid numeric value in Unity model data.");
        }

        return value;
    }

    internal static Vector2 Point2(this UnityReader reader)
    {
        return new Vector2(reader.Number(), reader.Number());
    }

    internal static Vector4 Point4(this UnityReader reader)
    {
        return new Vector4(reader.Number(), reader.Number(), reader.Number(), reader.Number());
    }

    internal static Vector3 Point(this UnityReader reader)
    {
        return new Vector3(reader.Number(), reader.Number(), reader.Number());
    }
}

public readonly record struct UnityLocalTransform(Vector3 Position, Quaternion Rotation, Vector3 Scale)
{
    public Matrix4x4 Matrix => Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Position);
}
