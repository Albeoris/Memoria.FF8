using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private PartyTransitions? partyTransitions;

    public PartyTransitions PartyTransitions => partyTransitions ??= new PartyTransitions(UiRoot);
}

public sealed class PartyTransitions
{
    private readonly UnityScalarCurve movement;
    private readonly float startX;
    private readonly float duration;
    private readonly float[] delays;
    public float ClipSeconds { get; }
    public float MinimumHeight { get; }
    public float MinimumClip { get; }
    public float Shift { get; }

    internal PartyTransitions(HudNode root)
    {
        HudNode main = root.Child("Main Menu Container");
        UnityField position = main.Child("Transition").Child("Character Bar Transition").Component("HonoTweenPosition");
        UnityField clip = root.Child("Submenu Container").Child("Transition").Child("Submenu Transition").Component("HonoTweenClipping");
        movement = new UnityScalarCurve(position["transitionCurve"]);
        startX = position["animatedInStartPosition"].Point3().X;
        duration = position["duration"].Single();
        delays = position["delayList"].Elements().Select(delay => delay.Single()).ToArray();
        ClipSeconds = clip["AnimationTime"].Single();
        MinimumHeight = clip["TweenSpriteTo"].Point2().Y;
        MinimumClip = clip["TweenClipTo"].Point2().Y;
        Shift = clip["ShiftContentClip"].Point2().Y;
        if (position["animatePositionType"].Int32() != 0 || position["snapYPosition"].Byte() == 0 || delays.Length != main.Child("Characters Panel").Children.Count || clip["ClipPosition"].Int32() != 1 || clip["ClipX"].Byte() != 0 || clip["ClipY"].Byte() == 0)
        {
            throw new NotSupportedException("Unsupported party menu transition.");
        }
        if (!float.IsFinite(duration) || duration <= 0 || !float.IsFinite(ClipSeconds) || ClipSeconds <= 0 || !float.IsFinite(startX) || delays.Any(delay => !float.IsFinite(delay) || delay < 0))
        {
            throw new InvalidDataException("Invalid party menu timing.");
        }
    }

    public float CharacterOffset(int index, float seconds)
    {
        float progress = Math.Clamp((seconds - delays[index]) / duration, 0, 1);
        return startX * (1 - movement.Sample(progress));
    }
}
