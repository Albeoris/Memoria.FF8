using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private BattleRewardTransitions? battleRewardTransitions;

    public BattleRewardTransitions BattleRewardTransitions => battleRewardTransitions ??= new BattleRewardTransitions(UiRoot);
}

public sealed class BattleRewardTransitions
{
    public HudFade ToBlack { get; }
    public HudFade FromBlack { get; }
    public RewardMovement Info { get; }
    public RewardMovement Help { get; }
    public RewardMovement Left { get; }
    public RewardMovement Right { get; }
    public RewardClip Items { get; }
    public RewardClip Overflow { get; }
    public IReadOnlyList<RewardMovement> Promotions { get; }
    public IReadOnlyList<RewardClip> Abilities { get; }

    internal BattleRewardTransitions(HudNode root)
    {
        UnityField fade = root.Child("Submenu Container").Child("Fading Sprite").Component("HonoFading");
        ToBlack = new HudFade(fade, "fadeIn");
        FromBlack = new HudFade(fade, "fadeOut");
        HudNode transition = root.Child("Battle Result Container").Child("Transition");
        Info = new RewardMovement(transition.Child("Info Panel Transition"), 1);
        Help = new RewardMovement(transition.Child("Help Panel Transition"), 1);
        Left = new RewardMovement(transition.Child("Character Panel Left And EXP Transition"), 3);
        Right = new RewardMovement(transition.Child("Character Panel Right And AP Transition"), 3);
        Items = new RewardClip(transition.Child("Item Panel Transition"), true);
        Overflow = new RewardClip(transition.Child("Item Overflow Dialog Transition"), false);
        Promotions = Enumerable.Range(1, 4).Select(i => new RewardMovement(transition.Child($"Level Up Transition {i}"), 1)).ToArray();
        Abilities = Enumerable.Range(1, 4).Select(i => new RewardClip(transition.Child($"Ability Transition {i}"), false)).ToArray();
    }
}

public sealed class RewardMovement
{
    private readonly UnityScalarCurve curve;
    private readonly Vector2 start;
    private readonly Vector2 end;
    private readonly bool keepY;
    private readonly float[] delays;
    public float Duration { get; }

    internal RewardMovement(HudNode node, int count)
    {
        UnityField movement = node.Component("HonoTweenPosition");
        curve = new UnityScalarCurve(movement["transitionCurve"]);
        Duration = movement["duration"].Single();
        delays = movement["delayList"].Elements().Select(delay => delay.Single()).ToArray();
        keepY = movement["snapYPosition"].Byte() != 0;
        Vector3 from = movement["animatedInStartPosition"].Point3();
        Vector3 to = movement["animatedOutEndPosition"].Point3();
        start = new Vector2(from.X, from.Y);
        end = new Vector2(to.X, to.Y);
        if (movement["animatePositionType"].Int32() != 0 || delays.Length != count || !float.IsFinite(Duration) || Duration <= 0 || delays.Any(delay => !float.IsFinite(delay) || delay < 0))
        {
            throw new NotSupportedException($"Unsupported reward movement on '{node.Name}'.");
        }
    }

    public Vector2 Offset(Vector2 localPosition, float seconds, int index = 0, bool exiting = false)
    {
        float progress = curve.Sample(Math.Clamp((seconds - delays[index]) / Duration, 0, 1));
        Vector2 offset = (exiting ? end : start) - localPosition;
        if (keepY)
        {
            offset.Y = 0;
        }
        return offset * (exiting ? progress : 1 - progress);
    }
}

public sealed class RewardClip
{
    public float Duration { get; }
    public Vector2 Minimum { get; }
    public bool FromTop { get; }

    internal RewardClip(HudNode node, bool top)
    {
        UnityField clip = node.Component("HonoTweenClipping");
        Duration = clip["AnimationTime"].Single();
        Minimum = clip["TweenSpriteTo"].Point2();
        FromTop = top;
        if (clip["ClipPosition"].Int32() != (top ? 1 : 4) || (clip["ClipX"].Byte() == 0) != top || clip["ClipY"].Byte() == 0 || !float.IsFinite(Duration) || Duration <= 0)
        {
            throw new NotSupportedException($"Unsupported reward clip on '{node.Name}'.");
        }
    }
}
