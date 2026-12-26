using System.Numerics;

namespace Memoria.Unity.Formats;

/// <summary>Legacy Unity 5.2 transform curves. Times are seconds relative to the beginning of the clip.</summary>
public sealed class UnityAnimationClip
{
    private readonly Dictionary<string, Track> tracks = new(StringComparer.Ordinal);

    public string Name { get; }
    public float DurationSeconds { get; private set; }
    public float SampleRate { get; }
    public int WrapMode { get; }
    public bool HighQualityCurves { get; }
    public Vector3 BoundsCenter { get; }
    public Vector3 BoundsExtent { get; }
    public int FrameCount { get; }
    public IReadOnlyCollection<string> Paths => tracks.Keys;

    public static UnityAnimationClip Read(UnityArchive archive, UnityObject asset)
    {
        return new UnityAnimationClip(UnityModelData.Open(archive, asset, 74));
    }

    public static UnityAnimationClip Parse(byte[] bytes)
    {
        return new UnityAnimationClip(UnityModelData.Reader(bytes));
    }

    private UnityAnimationClip(UnityReader reader)
    {
        Name = reader.AlignedString();
        bool legacy = reader.Byte() != 0;
        bool compressed = reader.Byte() != 0;
        HighQualityCurves = reader.Byte() != 0;
        reader.Align();
        if (!legacy || compressed)
        {
            throw new NotSupportedException("Expected uncompressed legacy Unity transform curves.");
        }

        ReadCurves(reader, Channel.Rotation);
        if (reader.Int32() != 0)
        {
            throw new NotSupportedException("Packed Unity rotation curves are not supported.");
        }

        ReadCurves(reader, Channel.Position);
        ReadCurves(reader, Channel.Scale);
        if (reader.Int32() != 0 || reader.Int32() != 0)
        {
            throw new NotSupportedException("Unity property and object curves are not supported.");
        }

        SampleRate = reader.Number();
        if (SampleRate <= 0 || DurationSeconds * SampleRate >= int.MaxValue)
        {
            throw new InvalidDataException("Invalid Unity animation timing.");
        }

        // Include both the initial sample and the final key.
        FrameCount = (int)MathF.Round(DurationSeconds * SampleRate) + 1;
        WrapMode = reader.Int32();
        BoundsCenter = reader.Point();
        BoundsExtent = reader.Point();
        if (reader.Int32() != 0)
        {
            throw new NotSupportedException("Unity muscle animation is not supported.");
        }
    }

    private void ReadCurves(UnityReader reader, Channel channel)
    {
        bool rotation = channel == Channel.Rotation;
        int curveCount = reader.Count(16);
        for (int i = 0; i < curveCount; i++)
        {
            Key[] keys = new Key[reader.Count(rotation ? 52 : 40)];
            for (int j = 0; j < keys.Length; j++)
            {
                float time = reader.Number();
                if (time < 0 || (j != 0 && time < keys[j - 1].Time))
                {
                    throw new InvalidDataException("Invalid Unity animation key order.");
                }

                Vector4 value = ReadVector(reader, rotation);
                Vector4 incoming = ReadVector(reader, rotation, tangent: true);
                Vector4 outgoing = ReadVector(reader, rotation, tangent: true);
                keys[j] = new Key(time, value, incoming, outgoing);
                DurationSeconds = Math.Max(DurationSeconds, time);
            }

            reader.Skip(8); // Pre- and post-infinity settings do not affect sampling within a clip.
            string path = reader.AlignedString();
            if (!tracks.TryGetValue(path, out Track? track))
            {
                tracks.Add(path, track = new Track());
            }

            if (!track.Curves.TryAdd(channel, keys))
            {
                throw new InvalidDataException($"Duplicate {channel} curve for Unity transform '{path}'.");
            }
        }
    }

    private static Vector4 ReadVector(UnityReader reader, bool rotation, bool tangent = false)
    {
        return new Vector4(reader.Number(tangent), reader.Number(tangent), reader.Number(tangent), rotation ? reader.Number(tangent) : 0);
    }

    public UnityLocalTransform Sample(string path, float timeSeconds, UnityLocalTransform rest)
    {
        if (!float.IsFinite(timeSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(timeSeconds));
        }

        if (!tracks.TryGetValue(path, out Track? track))
        {
            return rest;
        }

        foreach ((Channel channel, Key[] keys) in track.Curves)
        {
            if (keys.Length == 0)
            {
                continue;
            }

            Vector4 v = Interpolate(keys, timeSeconds);
            switch (channel)
            {
                case Channel.Rotation:
                    if (v.LengthSquared() == 0)
                    {
                        throw new InvalidDataException("Unity animation produced a zero quaternion.");
                    }
                    rest = rest with { Rotation = Quaternion.Normalize(new Quaternion(v.X, v.Y, v.Z, v.W)) };
                    break;
                case Channel.Position:
                    rest = rest with { Position = new Vector3(v.X, v.Y, v.Z) };
                    break;
                case Channel.Scale:
                    rest = rest with { Scale = new Vector3(v.X, v.Y, v.Z) };
                    break;
            }
        }

        return rest;
    }

    private static Vector4 Interpolate(Key[] keys, float time)
    {
        if (time <= keys[0].Time)
        {
            return keys[0].Value;
        }

        if (time >= keys[^1].Time)
        {
            return keys[^1].Value;
        }

        int low = 0;
        int high = keys.Length - 1;
        while (high - low > 1)
        {
            int mid = (low + high) / 2;
            if (keys[mid].Time <= time)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }

        Key left = keys[low];
        Key right = keys[high];
        float duration = right.Time - left.Time;
        float t = (time - left.Time) / duration;
        float s = 1 - t;
        Vector4 value = left.Value * (s * s * (1 + 2 * t)) + right.Value * (t * t * (1 + 2 * s));
        for (int i = 0; i < 4; i++)
        {
            float outgoing = left.Outgoing[i];
            float incoming = right.Incoming[i];
            value[i] = float.IsFinite(outgoing) && float.IsFinite(incoming) ? value[i] + duration * s * t * (s * outgoing - t * incoming) : left.Value[i];
        }

        return value;
    }

    private enum Channel
    {
        Rotation,
        Position,
        Scale
    }

    private sealed class Track
    {
        public Dictionary<Channel, Key[]> Curves { get; } = [];
    }

    private readonly record struct Key(float Time, Vector4 Value, Vector4 Incoming, Vector4 Outgoing);
}
