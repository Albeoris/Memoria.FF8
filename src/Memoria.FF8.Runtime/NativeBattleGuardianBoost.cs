using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>56DCE0/56DD70's widget6 input state. The selected clock derives timer steps from UI publications.</summary>
public sealed record NativeBattleGuardianBoost([property: JsonRequired] byte Phase, [property: JsonRequired] short Remaining, [property: JsonRequired] short WindowRemaining, [property: JsonRequired] sbyte Window, [property: JsonRequired] bool Enabled, [property: JsonRequired] byte InputGrace, [property: JsonRequired] ushort Percent, [property: JsonRequired] ushort DisplayPercent)
{
    public ushort? ActionId { get; init; }
    public bool PendingPress { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? WarningSteps { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FadeWarning { get; init; }

    [JsonIgnore]
    public byte CrossOpacity
    {
        get
        {
            if (Phase != 4 || !Enabled || WarningSteps is not byte warning)
            {
                return 0;
            }
            if (Window == 0)
            {
                return 255;
            }
            if (warning == 0 || WindowRemaining > warning)
            {
                return 0;
            }
            if (!FadeWarning)
            {
                return 255;
            }
            int level = Math.Min(3, 4 * Math.Max(1, warning - WindowRemaining + 1) / (warning + 1));
            return level switch
            {
                0 => 64,
                1 => 128,
                2 => 192,
                _ => 224
            };
        }
    }

    [JsonRequired]
    public long ComponentSubframeTicks { get; init; }
    public static NativeBattleGuardianBoost Register(byte initialWindowFrames, byte durationFrames, bool enabled, NativeGuardianBoostProfile? profile = null)
    {
        int rate = profile?.StepsPerSecond ?? 15;
        return new(0, checked((short)(rate * durationFrames)), checked((short)(rate * initialWindowFrames)), -1, enabled, 0, 0, profile is { ShowBase: true } ? profile.Start : (ushort)0);
    }

    public void Validate(NativeGuardianBoostProfile? profile = null)
    {
        int maximum = profile?.Maximum ?? 250;
        if (Phase > 6 || Window is < -1 or > 1 || InputGrace > 4 || Percent > maximum || DisplayPercent > maximum || Phase == 6 && Enabled || ComponentSubframeTicks is < 0 or >= TimeSpan.TicksPerSecond)
        {
            throw new InvalidDataException("Native GF Boost state differs from56DD70's retained widget fields.");
        }
    }
}

public sealed record NativeBattleGuardianBoostStep(NativeBattleGuardianBoost Widget, NativeBattleUiRandomState? Random, byte? RecomputePercent, bool Unregister);

public static class NativeBattleGuardianBoostRules
{
    public static bool IsTimerStep(NativeBattleUiServices ui, NativeGuardianBoostProfile? profile) => IsTimerStep(ui, NativeBattleFrameCadence.Original, profile);

    internal static bool IsTimerStep(NativeBattleUiServices ui, NativeBattleFrameCadence cadence, NativeGuardianBoostProfile? profile)
    {
        bool frame = ui.Frame33 ?? throw new InvalidDataException("A GF Boost update needs a published UI clock.");
        int divisor = cadence.UiWindowPublicationDivisor;
        if (profile is { StepsPerSecond: 30 })
        {
            if (divisor == 1)
            {
                // In original-rate battles the four UI polls share a publication. Use its midpoint, too.
                return frame || ui.WindowPublicationCount != 0 && unchecked(ui.Counter - ui.LastPublication) == 2;
            }
            divisor /= 2;
        }
        return frame && unchecked(ui.WindowPublicationCount - 1) % divisor == 0;
    }

    /// <summary>One56DD70 callback. InputEnabled is widgetBYTE30 bit0; Pressed is the original input mask80 edge.</summary>
    public static NativeBattleGuardianBoostStep Advance(NativeBattleGuardianBoost widget, bool frame33, bool inputEnabled, bool pressed, NativeBattleUiRandomState? random, NativeGuardianBoostProfile? profile = null)
    {
        widget.Validate(profile);
        byte grace = widget.InputGrace == 0 ? (byte)0 : (byte)(widget.InputGrace - 1);
        widget = widget with { InputGrace = grace };
        byte? recompute = null;
        bool unregister = false;
        switch (widget.Phase)
        {
            case 0:
            case 1:
            case 2:
                widget = widget with { Phase = 2 };
                if (frame33)
                {
                    short window = unchecked((short)(widget.WindowRemaining - 1));
                    widget = widget with { WindowRemaining = window, InputGrace = 4, Phase = window <= 0 ? (byte)3 : (byte)2 };
                }
                break;
            case 3:
                int first = DrawWindow(ref random);
                int second = DrawWindow(ref random);
                widget = StartWindow(first + second, safe: true) with { Phase = 4 };
                break;
            case 4:
                if (frame33)
                {
                    widget = widget with { Remaining = unchecked((short)(widget.Remaining - 1)), WindowRemaining = unchecked((short)(widget.WindowRemaining - 1)), InputGrace = 4 };
                }
                if (widget.Remaining <= 0)
                {
                    widget = widget with { Phase = 5, Window = 0 };
                    goto case 5;
                }
                if (widget.Enabled && widget.InputGrace != 0)
                {
                    if (inputEnabled && pressed)
                    {
                        ushort value = widget.Percent == 0 ? (ushort)(profile?.Start ?? 75) : widget.Percent;
                        value = widget.Window != 0 ? (ushort)Math.Min(profile?.Maximum ?? 250, value + 1) : (ushort)(profile?.Reset ?? 75);
                        widget = widget with { Percent = value, DisplayPercent = widget.Window != 0 ? value : widget.DisplayPercent };
                    }
                    if (widget.WindowRemaining <= 0)
                    {
                        sbyte window = widget.Window == 0 ? (sbyte)1 : (sbyte)0;
                        int duration = DrawWindow(ref random);
                        if (window != 0)
                        {
                            duration += DrawWindow(ref random);
                        }
                        widget = StartWindow(duration, window != 0);
                    }
                }
                break;
            case 5:
                recompute = widget.Percent == 0 ? profile?.Unused ?? (byte)100 : checked((byte)widget.Percent);
                widget = widget with { Phase = 6, Window = 0, Enabled = false };
                break;
            case 6:
                unregister = true;
                break;
        }
        ushort displayedTarget = widget.Percent == 0 && profile is { ShowBase: true } ? profile.Start : widget.Percent;
        if (profile is { ShowBase: true } && widget.DisplayPercent < displayedTarget)
        {
            widget = widget with { DisplayPercent = displayedTarget };
        }
        else if (widget.DisplayPercent > displayedTarget)
        {
            widget = widget with { DisplayPercent = (ushort)Math.Max(displayedTarget, widget.DisplayPercent - 3) };
        }
        return new(widget, random, recompute, unregister);

        NativeBattleGuardianBoost StartWindow(int seconds, bool safe)
        {
            short stock = checked((short)((profile?.StepsPerSecond ?? 15) * seconds));
            // A press that crosses a tier affects the next roll only, including its warning.
            (short length, byte? warning) = profile?.Window(stock, safe, widget.Percent) ?? (stock, null);
            return widget with
            {
                Window = safe ? (sbyte)1 : (sbyte)0,
                WindowRemaining = length,
                WarningSteps = safe ? warning : widget.WarningSteps,
                FadeWarning = profile is { FadeWarning: true }
            };
        }
    }

    private static int DrawWindow(ref NativeBattleUiRandomState? random)
    {
        NativeBattleUiRandomState source = random ?? throw new NotSupportedException("Native GF Boost requires the actual4A7080 battle UI random owner.");
        random = source.Draw(out ushort value);
        return Math.Clamp(value / 10922 % 3 + 1, 1, 3);
    }
}
