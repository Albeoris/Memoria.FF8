using System.Numerics;

namespace Memoria.Unity.Formats;

public readonly record struct UnityPoseTransform(Vector4 Translation, Vector4 Rotation, Vector4 Scale);
public readonly record struct UnityPoseGoal(UnityPoseTransform Transform, float PositionWeight, float RotationWeight, Vector4 Hint, float HintWeight);
public sealed record UnityHandPose(UnityPoseTransform GrabTransform, IReadOnlyList<float> DegreesOfFreedom, float Override, float CloseOpen, float InOut, float Grab);
public sealed record UnityHumanPose(
    UnityPoseTransform Root,
    Vector4 LookAtPosition,
    Vector4 LookAtWeight,
    IReadOnlyList<UnityPoseGoal> Goals,
    UnityHandPose LeftHand,
    UnityHandPose RightHand,
    IReadOnlyList<float> DegreesOfFreedom,
    IReadOnlyList<Vector4> TranslationDegreesOfFreedom);

public readonly record struct UnityMotionOptions(
    bool Mirror,
    bool LoopTime,
    bool LoopBlend,
    bool LoopBlendOrientation,
    bool LoopBlendPositionY,
    bool LoopBlendPositionXZ,
    bool KeepOriginalOrientation,
    bool KeepOriginalPositionY,
    bool KeepOriginalPositionXZ,
    bool HeightFromFeet);

/// <summary>Unity serializes the default human pose and motion settings even for legacy clips.
/// StartTime and StopTime here do not determine the duration of a legacy transform curve.</summary>
public sealed record UnityMotionSettings(
    UnityHumanPose DeltaPose,
    UnityPoseTransform Start,
    UnityPoseTransform LeftFootStart,
    UnityPoseTransform RightFootStart,
    Vector4 AverageSpeed,
    float StartTime,
    float StopTime,
    float OrientationOffsetY,
    float Level,
    float CycleOffset,
    float AverageAngularSpeed,
    IReadOnlyList<int> Indices,
    UnityMotionOptions Options)
{
    internal static UnityMotionSettings ReadLegacy(UnityReader reader)
    {
        UnityPoseTransform root = Transform();
        Vector4 position = reader.Point4();
        Vector4 weight = reader.Point4();
        UnityPoseGoal[] goals = new UnityPoseGoal[reader.Count(76)];
        for (int i = 0; i < goals.Length; i++)
        {
            goals[i] = new(Transform(), reader.Number(), reader.Number(), reader.Point4(), reader.Number());
        }
        UnityHandPose leftHand = Hand();
        UnityHandPose rightHand = Hand();
        float[] degrees = Degrees();
        Vector4[] translations = new Vector4[reader.Count(16)];
        for (int i = 0; i < translations.Length; i++)
        {
            translations[i] = reader.Point4();
        }
        UnityHumanPose pose = new(root, position, weight, goals, leftHand, rightHand, degrees, translations);
        UnityPoseTransform start = Transform();
        UnityPoseTransform leftFoot = Transform();
        UnityPoseTransform rightFoot = Transform();
        Vector4 speed = reader.Point4();

        // The serialized legacy profile has no streamed, dense, constant or bound muscle samples.
        if (reader.Int32() != 0 || reader.Int32() != 0 || reader.Int32() != 0 || reader.Int32() != 0 ||
            reader.Number() != 0 || reader.Number() != 0 || reader.Int32() != 0 || reader.Int32() != 0 || reader.Int32() != 0)
        {
            throw new NotSupportedException("Unexpected Unity muscle samples in a legacy clip.");
        }

        float startTime = reader.Number();
        float stopTime = reader.Number();
        float offset = reader.Number();
        float level = reader.Number();
        float cycle = reader.Number();
        float angularSpeed = reader.Number();
        int[] indices = new int[reader.Count(4)];
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = reader.Int32();
        }
        if (reader.Int32() != 0)
        {
            throw new NotSupportedException("Unexpected Unity muscle deltas in a legacy clip.");
        }

        UnityMotionOptions options = new(Flag(), Flag(), Flag(), Flag(), Flag(), Flag(), Flag(), Flag(), Flag(), Flag());
        reader.Align();
        return new UnityMotionSettings(pose, start, leftFoot, rightFoot, speed, startTime, stopTime, offset, level, cycle, angularSpeed, indices, options);

        bool Flag()
        {
            return reader.Byte() switch
            {
                0 => false,
                1 => true,
                _ => throw new InvalidDataException("Invalid Unity motion flag.")
            };
        }

        UnityPoseTransform Transform()
        {
            return new(reader.Point4(), reader.Point4(), reader.Point4());
        }

        UnityHandPose Hand()
        {
            return new(Transform(), Degrees(), reader.Number(), reader.Number(), reader.Number(), reader.Number());
        }

        float[] Degrees()
        {
            float[] values = new float[reader.Count(4)];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = reader.Number();
            }
            return values;
        }
    }
}

public readonly record struct UnityCurveBinding(uint Path, uint Attribute, UnityReference Script, ushort ClassId, byte CustomType, bool ObjectCurve);
public sealed record UnityAnimationEvent(float Time, string Function, string Data, UnityReference ObjectParameter, float FloatParameter, int IntParameter, int MessageOptions);
