using System.Numerics;

namespace Memoria.Unity.Formats;

public enum UnityTransformChannel
{
    Rotation,
    Position,
    Scale
}

public readonly record struct UnityCurveKey(float Time, Vector4 Value, Vector4 Incoming, Vector4 Outgoing);
public readonly record struct UnityTransformCurve(string Path, UnityTransformChannel Channel, int PreInfinity, int PostInfinity, ReadOnlyMemory<UnityCurveKey> Keys);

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
    public IEnumerable<UnityTransformCurve> Curves => tracks.Values.SelectMany(track => track.Curves.Values);
    public UnityMotionSettings Motion { get; }
    public IReadOnlyList<UnityCurveBinding> Bindings { get; }
    public IReadOnlyList<UnityReference> ObjectMapping { get; }
    public IReadOnlyList<UnityAnimationEvent> Events { get; }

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

        ReadCurves(reader, UnityTransformChannel.Rotation);
        if (reader.Int32() != 0)
        {
            throw new NotSupportedException("Packed Unity rotation curves are not supported.");
        }

        ReadCurves(reader, UnityTransformChannel.Position);
        ReadCurves(reader, UnityTransformChannel.Scale);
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
        Motion = UnityMotionSettings.ReadLegacy(reader);
        UnityCurveBinding[] bindings = new UnityCurveBinding[reader.Count(24)];
        for (int i = 0; i < bindings.Length; i++)
        {
            bindings[i] = new((uint)reader.Int32(), (uint)reader.Int32(), reader.Pointer(), reader.UInt16(), reader.Byte(), reader.Byte() != 0);
        }
        Bindings = bindings;
        ObjectMapping = reader.Pointers();
        UnityAnimationEvent[] events = new UnityAnimationEvent[reader.Count(36)];
        for (int i = 0; i < events.Length; i++)
        {
            events[i] = new(reader.Number(), reader.AlignedString(), reader.AlignedString(), reader.Pointer(), reader.Number(), reader.Int32(), reader.Int32());
        }
        Events = events;
        reader.Finish();
    }

    private void ReadCurves(UnityReader reader, UnityTransformChannel channel)
    {
        bool rotation = channel == UnityTransformChannel.Rotation;
        int curveCount = reader.Count(16);
        for (int i = 0; i < curveCount; i++)
        {
            UnityCurveKey[] keys = new UnityCurveKey[reader.Count(rotation ? 52 : 40)];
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
                keys[j] = new UnityCurveKey(time, value, incoming, outgoing);
                DurationSeconds = Math.Max(DurationSeconds, time);
            }

            int preInfinity = reader.Int32();
            int postInfinity = reader.Int32();
            string path = reader.AlignedString();
            if (!tracks.TryGetValue(path, out Track? track))
            {
                tracks.Add(path, track = new Track());
            }

            if (!track.Curves.TryAdd(channel, new UnityTransformCurve(path, channel, preInfinity, postInfinity, keys)))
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

        foreach ((UnityTransformChannel channel, UnityTransformCurve curve) in track.Curves)
        {
            ReadOnlySpan<UnityCurveKey> keys = curve.Keys.Span;
            if (keys.Length == 0)
            {
                continue;
            }

            Vector4 v = Interpolate(keys, timeSeconds);
            switch (channel)
            {
                case UnityTransformChannel.Rotation:
                    if (v.LengthSquared() == 0)
                    {
                        throw new InvalidDataException("Unity animation produced a zero quaternion.");
                    }
                    rest = rest with { Rotation = Quaternion.Normalize(new Quaternion(v.X, v.Y, v.Z, v.W)) };
                    break;
                case UnityTransformChannel.Position:
                    rest = rest with { Position = new Vector3(v.X, v.Y, v.Z) };
                    break;
                case UnityTransformChannel.Scale:
                    rest = rest with { Scale = new Vector3(v.X, v.Y, v.Z) };
                    break;
            }
        }

        return rest;
    }

    internal static Vector4 Interpolate(ReadOnlySpan<UnityCurveKey> keys, float time)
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

        UnityCurveKey left = keys[low];
        UnityCurveKey right = keys[high];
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

    private sealed class Track
    {
        public Dictionary<UnityTransformChannel, UnityTransformCurve> Curves { get; } = [];
    }
}
