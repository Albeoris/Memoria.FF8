using System.Text.Json.Nodes;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class WorldCameraSettingsTests
{
    [Fact]
    public void CameraSettingsAndModeNoticesUseTheSelectedLanguage()
    {
        MenuController menu = new();
        menu.ConnectLocalizationText((_, original) => original, () => "ru");
        Assert.Equal("Камера", menu.SystemText("screen.config-controls-camera.title", "Camera"));
        Assert.Equal("Современная камера", menu.SystemText("settings.camera.modern", "Modern camera"));
        Assert.Equal("Камера — свободная", SystemTextCatalog.Translate(null, "world.camera.free", "Camera — Free", "ru"));
        Assert.Equal("Камера — автоматическая", SystemTextCatalog.Translate(null, "world.camera.auto", "Camera — Automatic", "ru"));
    }

    [Fact]
    public void Missing_profile_defaults_to_modern_and_older_profiles_keep_classic_controls_and_custom_keys()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            ControlsProfile profile = ControlsProfile.Load(path);
            Assert.Equal(new WorldCameraSettings(), profile.WorldCamera);
            Assert.True(profile.WorldCamera.Modern);
            profile.WithoutBinding(ControlAction.CameraUp, ControlDevice.Keyboard)
                .WithoutBinding(ControlAction.CameraCenter, ControlDevice.Keyboard)
                .WithoutBinding(ControlAction.CameraCenter, ControlDevice.Controller)
                .WithBinding(ControlAction.Menu, ControlDevice.Keyboard, new([Keys.K], []), replaceConflicts: true)
                .Save(path);
            JsonObject document = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            document["Version"] = 3;
            document.Remove("WorldCamera");
            File.WriteAllText(path, document.ToJsonString());

            ControlsProfile migrated = ControlsProfile.Load(path);
            Assert.Equal(new WorldCameraSettings(Modern: false), migrated.WorldCamera);
            Assert.Equal(Keys.K, Assert.Single(migrated.GetBindings(ControlAction.Menu, ControlDevice.Keyboard)).Keys.Single());
            Assert.Empty(migrated.GetBindings(ControlAction.CameraDown, ControlDevice.Keyboard));
            Assert.Equal(Keys.I, Assert.Single(migrated.GetBindings(ControlAction.CameraUp, ControlDevice.Keyboard)).Keys.Single());
            Assert.Equal(Keys.Home, Assert.Single(migrated.GetBindings(ControlAction.CameraCenter, ControlDevice.Keyboard)).Keys.Single());
            Assert.Equal(Buttons.RightStick, Assert.Single(migrated.GetBindings(ControlAction.CameraCenter, ControlDevice.Controller)).Buttons.Single());
            migrated.WithoutBinding(ControlAction.CameraUp, ControlDevice.Keyboard).Save(path);
            Assert.Empty(ControlsProfile.Load(path).GetBindings(ControlAction.CameraUp, ControlDevice.Keyboard));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Preferences_survive_binding_and_gamepad_edits_and_relaunch()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            WorldCameraSettings settings = new(false, true, 10, 300, true, true, 5000, 155);
            ControlsProfile profile = ControlsProfile.CreateDefault();
            ControlsProfile changed = profile.WithWorldCameraSettings(settings);
            Assert.True(profile.SharesBindingsWith(changed));
            changed.WithBinding(ControlAction.CameraDown, ControlDevice.Keyboard, new([Keys.L], []))
                .WithoutBinding(ControlAction.CameraCenter, ControlDevice.Controller)
                .WithControllerSettings(0.1f, 0.1f, 0.5f)
                .ResetControllerSettings()
                .ResetBindings(ControlDevice.Controller, developer: false)
                .Reset(ControlDevice.Controller)
                .Save(path);
            ControlsProfile restored = ControlsProfile.Load(path);
            Assert.Equal(settings, restored.WorldCamera);
            Assert.Equal(Keys.L, Assert.Single(restored.GetBindings(ControlAction.CameraDown, ControlDevice.Keyboard)).Keys.Single());
            Assert.Throws<InvalidDataException>(() => profile.WithWorldCameraSettings(settings with { MouseSensitivityPercent = 9 }));
            Assert.Throws<InvalidDataException>(() => profile.WithWorldCameraSettings(settings with { StickSensitivityPercent = 301 }));
            Assert.Throws<InvalidDataException>(() => profile.WithWorldCameraSettings(settings with { ReturnSpeedPercent = 0 }));
            Assert.Throws<InvalidDataException>(() => profile.WithWorldCameraSettings(settings with { ReturnDelayMilliseconds = 5001 }));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Right_stick_click_is_shared_by_the_world_and_guardian_editor_only_in_their_own_contexts()
    {
        InputChord click = new([], [Buttons.RightStick]);
        ControlsProfile profile = ControlsProfile.CreateDefault()
            .WithBinding(ControlAction.CameraCenter, ControlDevice.Controller, click)
            .WithBinding(ControlAction.GuardianSwitchColumn, ControlDevice.Controller, click);
        GamePadState pad = new(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.RightStick);
        Assert.Empty(profile.Match(default, pad, false, false, _ => true));
        Assert.Equal(ControlAction.CameraCenter, Assert.Single(profile.Match(default, pad, false, false, _ => true, worldCamera: true)).Action);
        Assert.Equal(ControlAction.GuardianSwitchColumn, Assert.Single(profile.Match(default, pad, true, false, _ => true)).Action);
        Assert.Equal(ControlAction.CameraDown, Assert.Single(profile.Match(new(Keys.K), default, false, false, _ => true, worldCamera: true)).Action);
    }

    [Fact]
    public void Controls_camera_page_updates_all_eight_preferences_and_keeps_navigation()
    {
        ControlsProfile profile = ControlsProfile.CreateDefault();
        MenuController menus = new();
        menus.ConnectControls(() => profile, next => profile = next);
        menus.Open("config-controls");
        menus.SelectEntry("config-controls", MenuController.WorldCameraScreen);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal(MenuController.WorldCameraScreen, menus.ScreenId);
        Assert.Equal(8, menus.Entries.Count);

        foreach (string id in new[] { "modern", "free", "invert-x", "invert-y" })
        {
            menus.SelectEntry(MenuController.WorldCameraScreen, id);
            Assert.IsType<UiToggleSettingRow>(menus.BuildView().FocusedElement);
            menus.Navigate(MenuInput.Confirm);
        }
        foreach (string id in new[] { "mouse", "stick", "return-delay", "return-speed" })
        {
            menus.SelectEntry(MenuController.WorldCameraScreen, id);
            UiNumericSlider slider = Assert.IsType<UiNumericSlider>(menus.BuildView().FocusedElement);
            Assert.Equal(id == "return-delay" ? 0 : 10, slider.Min);
            Assert.Equal(id == "return-delay" ? 5000 : 300, slider.Max);
            menus.Navigate(MenuInput.Right);
        }
        Assert.Equal(new WorldCameraSettings(false, true, 105, 105, true, true, 2100, 105), profile.WorldCamera);
        menus.Navigate(MenuInput.Cancel);
        Assert.Equal("config-controls", menus.ScreenId);
    }
}
