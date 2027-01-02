using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    internal static void WriteLegacySettings(BinaryWriter writer)
    {
        writer.Write(new byte[84]); // Root, look-at, no IK goals.
        writer.Write(new byte[136]); // Two hand poses without fingers.
        writer.Write(0L); // No pose degrees of freedom.
        writer.Write(new byte[160]); // Start, foot transforms and speed.
        writer.Write(new byte[36]); // Empty muscle sample streams.
        writer.Write(0f);
        writer.Write(1f);
        writer.Write(new byte[16]);
        writer.Write(1);
        writer.Write(-1);
        writer.Write(0); // No value deltas.
        writer.Write(new byte[7]);
        writer.Write((byte)1); // Keep original Y.
        writer.Write(0);
        writer.Write(0L); // No additional bindings or object mappings.
        writer.Write(1); // One clip event.
        writer.Write(0.5f);
        writer.Write(4);
        writer.Write("mark"u8);
        writer.Write(0);
        writer.Write(0);
        writer.Write(7L);
        writer.Write(3f);
        writer.Write(-2);
        writer.Write(1);
    }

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
        WriteLegacySettings(writer);

        byte[] bytes = data.ToArray();
        UnityAnimationClip clip = UnityAnimationClip.Parse(bytes);
        Require(clip.Curves.Single() is { Channel: UnityTransformChannel.Rotation, PreInfinity: 2, PostInfinity: 2, Keys.Length: 2 }, "transform curve metadata");
        Require(clip.Motion.StopTime == 1 && clip.DurationSeconds == 2 && clip.Motion.Options.KeepOriginalPositionY && clip.Motion.Indices.Single() == -1, "motion defaults independent of legacy timing");
        Require(clip.Events.Single() is { Time: 0.5f, Function: "mark", ObjectParameter.PathId: 7, FloatParameter: 3, IntParameter: -2, MessageOptions: 1 }, "animation event parameters");
        Expect<InvalidDataException>(() => UnityAnimationClip.Parse(bytes[..^1]));
        Expect<InvalidDataException>(() => UnityAnimationClip.Parse([.. bytes, 0]));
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
