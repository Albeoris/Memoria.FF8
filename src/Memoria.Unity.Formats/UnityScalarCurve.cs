using System.Numerics;

namespace Memoria.Unity.Formats;

/// <summary>A serialized scalar AnimationCurve with Unity 5 keyframes.</summary>
public sealed class UnityScalarCurve
{
    private readonly UnityCurveKey[] keys;

    public UnityScalarCurve(UnityField field)
    {
        if (field["m_PreInfinity"].Int32() != 2 || field["m_PostInfinity"].Int32() != 2)
        {
            throw new NotSupportedException("Expected a clamped Unity scalar curve.");
        }
        keys = field["m_Curve"].Elements().Select(ReadKey).ToArray();
        if (keys.Length == 0)
        {
            throw new InvalidDataException("A Unity scalar curve has no keys.");
        }
        for (int i = 1; i < keys.Length; i++)
        {
            if (keys[i].Time <= keys[i - 1].Time)
            {
                throw new InvalidDataException("Invalid Unity scalar curve key order.");
            }
        }
    }

    private static UnityCurveKey ReadKey(UnityField field)
    {
        ReadOnlySpan<byte> raw = field.Raw.Span;
        if (raw.Length != 16)
        {
            throw new InvalidDataException("Invalid Unity scalar curve key size.");
        }
        float time = BitConverter.ToSingle(raw);
        float value = BitConverter.ToSingle(raw[4..]);
        float incoming = BitConverter.ToSingle(raw[8..]);
        float outgoing = BitConverter.ToSingle(raw[12..]);
        if (!float.IsFinite(time) || !float.IsFinite(value) || float.IsNaN(incoming) || float.IsNaN(outgoing))
        {
            throw new InvalidDataException("Invalid Unity scalar curve key.");
        }
        return new UnityCurveKey(time, new Vector4(value, 0, 0, 0), new Vector4(incoming, 0, 0, 0), new Vector4(outgoing, 0, 0, 0));
    }

    public float Sample(float time) => UnityAnimationClip.Interpolate(keys, time).X;
}
