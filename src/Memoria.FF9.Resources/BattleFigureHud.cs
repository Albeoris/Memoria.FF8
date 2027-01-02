using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private BattleFigureHud? battleFigures;

    public BattleFigureHud BattleFigures => battleFigures ??= ReadBattleFigures();

    private BattleFigureHud ReadBattleFigures()
    {
        HudNode panel = ReadHud("HUD Message Panel");
        HudNode template = panel.Prototype.Children.Single();
        return new BattleFigureHud(panel.Component("HUDMessage"), template, HudLabelAt(template));
    }
}

public sealed class BattleFigureHud
{
    public readonly record struct Style(Vector4 Color, UnityScalarCurve Movement, float Distance);
    private readonly record struct Tween(float Delay, float Duration)
    {
        public float Progress(float seconds) => Math.Clamp((seconds - Delay) / Duration, 0, 1);
    }

    private readonly Tween position;
    private readonly Tween alpha;
    private readonly UnityScalarCurve opacity;
    private readonly float from;
    private readonly float to;
    public HudLabel Label { get; }
    public Style Damage { get; }
    public Style Restore { get; }
    public Style Critical { get; }
    public float Duration => alpha.Delay + alpha.Duration;

    internal BattleFigureHud(UnityField panel, HudNode template, HudLabel label)
    {
        float speed = panel["speed"].Single();
        if (!float.IsFinite(speed) || speed <= 0)
        {
            throw new InvalidDataException("Invalid HUD message speed.");
        }
        Label = label;
        Damage = ReadStyle("damage", 25);
        Restore = ReadStyle("restore", 15);
        Critical = ReadStyle("critical", 25);
        position = ReadTween(template.Component("TweenPosition"));
        UnityField fade = template.Component("TweenAlpha");
        alpha = ReadTween(fade);
        opacity = new UnityScalarCurve(panel["alphaTweenCurve"]);
        from = fade["from"].Single();
        to = fade["to"].Single();
        if (!float.IsFinite(from) || !float.IsFinite(to))
        {
            throw new InvalidDataException("Invalid HUD message alpha range.");
        }

        Style ReadStyle(string name, float height)
        {
            return new Style(HudNode.Color(panel[name + "Color"]), new UnityScalarCurve(panel[name + "TweenCurve"]), height * (1080f / 224));
        }

        Tween ReadTween(UnityField field)
        {
            float delay = field["delay"].Single();
            float duration = field["duration"].Single() / speed;
            if (field["method"].Int32() != 0 || field["style"].Int32() != 0 || !float.IsFinite(delay) || delay < 0 || !float.IsFinite(duration) || duration <= 0)
            {
                throw new NotSupportedException("Unsupported HUD message tween.");
            }
            return new Tween(delay, duration);
        }
    }

    public float Rise(Style style, float seconds) => style.Distance * style.Movement.Sample(position.Progress(seconds));

    public float Opacity(float seconds)
    {
        if (seconds < 0 || seconds >= Duration)
        {
            return 0;
        }
        return Math.Clamp(from + (to - from) * opacity.Sample(alpha.Progress(seconds)), 0, 1);
    }
}
