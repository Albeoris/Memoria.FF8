namespace Memoria.FF8.Runtime;

public sealed record WorldCameraSettings(bool Modern = true, bool Free = false, int MouseSensitivityPercent = 100, int StickSensitivityPercent = 100, bool InvertX = false, bool InvertY = false, int ReturnDelayMilliseconds = 2000, int ReturnSpeedPercent = 100)
{
    public void Validate()
    {
        if (MouseSensitivityPercent is < 10 or > 300 || StickSensitivityPercent is < 10 or > 300 || ReturnSpeedPercent is < 10 or > 300 || ReturnDelayMilliseconds is < 0 or > 5000)
        {
            throw new InvalidDataException("World camera sensitivity and speed must be 10–300 percent and return delay 0–5000 milliseconds.");
        }
    }
}

/// <summary>Optional presentation state. The movement motor and the view share WorldState.CameraYaw.</summary>
public sealed record WorldOrbitCamera
{
    public bool Active { get; init; }
    public bool Free { get; init; }
    public bool PreferredFree { get; init; }
    public int Pitch { get; init; } = -112;
    public float Zoom { get; init; } = 1;
    public float YawRemainder { get; init; }
    public float PitchRemainder { get; init; }
    public int MovingFrames { get; init; }
    public int? CenterYaw { get; init; }
    public int? FollowYaw { get; init; }

    public void Validate()
    {
        if (Pitch is < -512 or > 0 || !float.IsFinite(Zoom) || Zoom is < 0.6f or > 1.5f
            || !float.IsFinite(YawRemainder) || Math.Abs(YawRemainder) > 0.5f || !float.IsFinite(PitchRemainder) || Math.Abs(PitchRemainder) > 0.5f
            || MovingFrames < 0 || CenterYaw is < 0 or >= 4096 || FollowYaw is < 0 or >= 4096)
        {
            throw new InvalidDataException("Invalid world orbit camera.");
        }
    }
}
