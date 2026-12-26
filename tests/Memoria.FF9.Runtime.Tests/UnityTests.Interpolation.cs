using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private static void TestRotationTiming()
    {
        using MemoryStream data = new();
        using BinaryWriter writer = new(data);
        writer.Write(0);
        writer.Write(0x10001); // Uncompressed legacy clip with high-quality curves.
        writer.Write(1);
        writer.Write(2);
        WriteKey(0, new Vector4(0, 0, 0, 1), Vector4.Zero, Vector4.UnitY);
        WriteKey(2, new Vector4(0, 1, 0, 0), -Vector4.UnitW * 2, Vector4.Zero);
        writer.Write(2);
        writer.Write(2);
        writer.Write(0);
        writer.Write(new byte[20]);
        writer.Write(30f);
        writer.Write(new byte[32]);

        UnityAnimationClip clip = UnityAnimationClip.Parse(data.ToArray());
        FieldAnimationState actor = new() { Clip = 1, Frame = 5, FrameCount = 10 };
        UnityLocalTransform rest = new(new Vector3(3, 0, -4), Quaternion.Identity, Vector3.One);
        UnityLocalTransform sample = clip.Sample("", actor.SampleTime(clip, 9), rest);
        // Halfway through a two-second segment the two basis weights are 1/2
        // and the tangent multipliers are +1/4 and -1/4.
        Quaternion expected = Quaternion.Normalize(new Quaternion(0, 0.75f, 0, 1));
        Require(Quaternion.Dot(sample.Rotation, expected) > 0.999999f && sample.Position == rest.Position && sample.Scale == rest.Scale, "normalized quaternion Hermite sample");
        Require(clip.Sample("", 0, rest).Rotation == Quaternion.Identity && clip.Sample("", 2, rest).Rotation == new Quaternion(0, 1, 0, 0), "rotation endpoints");

        void WriteKey(float time, Vector4 value, Vector4 incoming, Vector4 outgoing)
        {
            writer.Write(time);
            foreach (Vector4 vector in new[] { value, incoming, outgoing })
            {
                writer.Write(vector.X);
                writer.Write(vector.Y);
                writer.Write(vector.Z);
                writer.Write(vector.W);
            }
        }
    }
}
