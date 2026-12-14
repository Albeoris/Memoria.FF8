using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal const string WorldCameraScreen = "config-controls-camera";

    private IReadOnlyList<MenuEntry> WorldCameraEntries()
    {
        MenuEntry Option(string id, string label, string help) => new(id, SystemText("settings.camera." + id, label), SystemText("settings.camera." + id + ".help", help), Action: new("controls-camera", id), Enabled: CanWriteControls);

        return
        [
            Option("modern", "Modern camera", "Use the mouse or right stick to orbit on the world map. Turn off for classic controls."),
            Option("free", "Free camera", "Keep the chosen angle while moving. Turn off for automatic centering."),
            Option("mouse", "Mouse sensitivity", "Adjust how fast the view turns when you move the mouse."),
            Option("stick", "Right stick sensitivity", "Adjust how fast the view turns when you tilt the right stick."),
            Option("invert-x", "Invert horizontal axis", "Reverse horizontal camera movement."),
            Option("invert-y", "Invert vertical axis", "Reverse vertical camera movement."),
            Option("return-delay", "Return delay", "Set how long to wait before automatic centering while moving."),
            Option("return-speed", "Return speed", "Adjust how fast the camera centers behind you.")
        ];
    }

    private UiElement BuildWorldCameraSettingsRow(MenuEntry entry, int index)
    {
        WorldCameraSettings camera = CurrentControls.WorldCamera;
        UiToggleSettingRow Toggle(bool value) => new()
        {
            Text = entry.Label,
            Value = value,
            OnText = SystemText("ui.controllersettingsentries.value.on", "On"),
            OffText = SystemText("ui.controllersettingsentries.value.off", "Off"),
            ReadOnly = !entry.Enabled,
            FontSize = 21 * TextScale,
            ValueChanged = _ => Execute(entry.Action!)
        };
        UiNumericSlider Slider(int value, bool delay = false) => new()
        {
            Text = entry.Label,
            Max = delay ? 5000 : 300,
            Min = delay ? 0 : 10,
            Step = delay ? 100 : 5,
            Value = value,
            ValueFormat = delay ? "0' ms'" : "0'%'",
            ContentMeasured = true,
            FontSize = 21 * TextScale,
            TrackHeight = 18 * TextScale,
            ReadOnly = !entry.Enabled,
            ValueChanged = amount => WriteControls(() => ChangeWorldCameraSetting(entry.Id, (int)MathF.Round(amount)))
        };
        UiElement row = entry.Id switch
        {
            "modern" => Toggle(camera.Modern),
            "free" => Toggle(camera.Free),
            "mouse" => Slider(camera.MouseSensitivityPercent),
            "stick" => Slider(camera.StickSensitivityPercent),
            "invert-x" => Toggle(camera.InvertX),
            "invert-y" => Toggle(camera.InvertY),
            "return-delay" => Slider(camera.ReturnDelayMilliseconds, delay: true),
            "return-speed" => Slider(camera.ReturnSpeedPercent),
            _ => throw new ArgumentOutOfRangeException(nameof(entry))
        };
        row.Id = entry.Id;
        row.FocusChanged = focused => SelectConfigRow(focused, index);
        return row;
    }

    private ControlsProfile ChangeWorldCameraSetting(string setting, int? value = null)
    {
        ControlsProfile profile = CurrentControls;
        WorldCameraSettings camera = profile.WorldCamera;
        return profile.WithWorldCameraSettings(setting switch
        {
            "modern" => camera with { Modern = !camera.Modern },
            "free" => camera with { Free = !camera.Free },
            "invert-x" => camera with { InvertX = !camera.InvertX },
            "invert-y" => camera with { InvertY = !camera.InvertY },
            "mouse" when value.HasValue => camera with { MouseSensitivityPercent = value.Value },
            "stick" when value.HasValue => camera with { StickSensitivityPercent = value.Value },
            "return-delay" when value.HasValue => camera with { ReturnDelayMilliseconds = value.Value },
            "return-speed" when value.HasValue => camera with { ReturnSpeedPercent = value.Value },
            _ => camera
        });
    }
}
