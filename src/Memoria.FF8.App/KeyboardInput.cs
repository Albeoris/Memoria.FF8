using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

/// <summary>Shared host input sampler for gameplay, menus and shortcuts on both devices.</summary>
internal sealed class KeyboardInput
{
    // Guide is reported by the host even though it cannot be bound to a game action.
    private static readonly Buttons[] PhysicalButtons = [.. ControlsProfile.BindableButtons, Buttons.BigButton];
    private HashSet<ControlAction> previous = [];
    private readonly HashSet<InputChord> activeModifiedChords = [];
    private readonly HashSet<Keys> consumedKeys = [];
    private readonly HashSet<Buttons> consumedButtons = [];
    private readonly HashSet<Keys> disarmedKeys = [];
    private readonly HashSet<Buttons> disarmedButtons = [];
    private bool leftStickDisarmed;
    private bool rightStickDisarmed;
    private bool uiLeftStickDisarmed;
    private bool uiRightStickDisarmed;
    private int previousGeneration;
    private int menuHorizontal;
    private int menuVertical;
    private readonly MenuAxisRepeat horizontalRepeat = new();
    private readonly MenuAxisRepeat verticalRepeat = new();
    private ControllerPresentation connectedPresentation = ControllerPresentation.Generic;
    private KeyboardState previousKeyboard;
    private GamePadState previousPad;
    private MouseState previousMouse;
    internal bool PointerMoved { get; private set; }
    private bool previousConnected;
    private bool previousActive = true;

    private ControlsProfile profile = ControlsProfile.CreateDefault();
    private (ControlsProfile Profile, ControlDevice Device, ControllerPresentation Presentation)? bindingHintSource;
    private readonly Dictionary<(ControlAction Action, bool Prompt), string> bindingHints = [];
    private bool bindingsChanged;
    private bool leftStickDeadZoneChanged;
    private bool rightStickDeadZoneChanged;
    private bool hasSampledInput;
    private bool journeyControlClaimed;
    private SceneEventState? sustainedField;
    private ushort sustainedButtons;

    public ControlsProfile Profile
    {
        get => profile;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            bindingsChanged |= hasSampledInput && !profile.SharesBindingsWith(value);
            leftStickDeadZoneChanged |= hasSampledInput && profile.LeftStickDeadZone != value.LeftStickDeadZone;
            rightStickDeadZoneChanged |= hasSampledInput && profile.RightStickDeadZone != value.RightStickDeadZone;
            profile = value;
        }
    }
    public int ControllerGeneration { get; set; }
    public ControllerPresentation ControllerPresentation
    {
        get => Profile.Controller.Presentation == ControllerPresentation.Automatic ? connectedPresentation : Profile.Controller.Presentation;
        set => connectedPresentation = value == ControllerPresentation.Automatic ? ControllerPresentation.Generic : value;
    }
    private bool nativeButtonsOwnInput;
    public bool NativeButtonsOwnInput
    {
        get => nativeButtonsOwnInput;
        set
        {
            if (nativeButtonsOwnInput && !value)
            {
                SuppressHeldUiInput();
            }
            nativeButtonsOwnInput = value;
        }
    }
    public bool RecoveryNavigationEnabled { get; set; }
    public bool NamingNavigationEnabled { get; set; }
    public bool TextEntryEnabled { get; set; }
    public bool GuardianEditorEnabled { get; set; }
    public bool ModsManagerEnabled { get; set; }
    public bool SpeedToggleRequested { get; private set; }
    public bool DebugRoomRequested { get; private set; }
    public bool GameMenuRequested { get; private set; }
    public bool PauseRequested { get; private set; }
    public bool UiTabRequested { get; private set; }
    public bool UiModSearchRequested { get; private set; }
    public bool UiReverseTabRequested { get; private set; }
    public bool UiSwitchColumnRequested { get; private set; }
    public int UiPaneFocus { get; private set; }
    public int UiCharacterPage { get; private set; }
    internal int MenuHorizontalPressed { get; private set; }
    internal int MenuHorizontalHeld { get; private set; }
    internal int MenuHorizontalAction { get; private set; }
    internal int MenuVerticalPressed { get; private set; }
    internal int MenuVerticalHeld { get; private set; }
    internal TimeSpan SampleTime { get; private set; }
    internal MenuNavigationOwner? RetainedMenuOwner { get; set; }
    public bool UiDetailRequested { get; private set; }
    public bool UiConfirmRequested { get; private set; }
    public (UiEditCommand Command, bool Extend)? UiTextEditRequested { get; private set; }
    private Keys? repeatingTextKey;
    private TimeSpan nextTextKey;
    public bool UiCancelRequested { get; private set; }
    public bool CancelHeld { get; private set; }
    public string CancelBindingHint { get; private set; } = "";
    public bool BattleDebugRequested { get; private set; }
    public bool BattleInstantVictoryRequested { get; private set; }
    public bool BattleInstantDefeatRequested { get; private set; }
    public bool BattleAdvanceTurnRequested { get; private set; }
    public bool GunbladeTriggerRequested { get; private set; }
    public bool GuardianBoostRequested { get; private set; }
    public bool GuardianFormSkipRequested { get; private set; }
    public ushort HeldFieldButtons { get; private set; }
    internal ushort HeldBattleCommandButtons
    {
        get
        {
            int horizontal = MenuHorizontalHeld > 0 ? 0x2000 : MenuHorizontalHeld < 0 ? 0x8000 : 0;
            int vertical = MenuVerticalHeld > 0 ? 0x4000 : MenuVerticalHeld < 0 ? 0x1000 : 0;
            return (ushort)((HeldFieldButtons & 0x0FFF) | horizontal | vertical);
        }
    }
    public ushort HeldControlButtons { get; private set; }
    internal ushort HeldDuelButtons { get; private set; }
    internal bool JourneyControlHeld { get; private set; }
    internal bool JourneyControlCancelled { get; private set; }

    public string NativeButtonBindingHint(ushort buttons)
    {
        return string.Join("+", NativeButtons.Where(binding => (buttons & binding.Mask) != 0).Select(binding => BindingHint(binding.Action)));
    }

    public string NativeButtonBindingPrompt(ushort buttons)
    {
        return string.Join("+", NativeButtons.Where(binding => (buttons & binding.Mask) != 0).Select(binding => BindingPrompt(binding.Action)));
    }

    internal string DuelButtonBindingPrompt(ushort buttons) => DuelBindingText(buttons, prompt: true);

    internal string DuelButtonBindingHint(ushort buttons) => DuelBindingText(buttons, prompt: false);

    private string DuelBindingText(ushort buttons, bool prompt)
    {
        return string.Join("+", NativeButtons.Where(binding => (buttons & binding.Mask & 0xF0FF) != 0).Select(binding =>
        {
            (ControlAction source, ControlDevice device) = Profile.DuelPromptSource(binding.Action, LastInputDevice);
            return BindingHint(source, prompt, device);
        }));
    }

    internal Func<ushort, string> CaptureNativeButtonBindingPrompt()
    {
        var bindings = NativeButtons.Select(binding => (binding.Mask, Text: BindingPrompt(binding.Action))).ToArray();
        return new CapturedNativeButtonPrompts(bindings).Format;
    }

    private sealed class CapturedNativeButtonPrompts
    {
        private readonly (ushort Mask, string Text)[] bindings;

        public CapturedNativeButtonPrompts((ushort Mask, string Text)[] bindings)
        {
            this.bindings = bindings;
        }

        public string Format(ushort buttons)
        {
            return string.Join("+", bindings.Where(binding => (buttons & binding.Mask) != 0).Select(binding => binding.Text));
        }
    }

    internal static ControlAction NativeButtonAction(ushort button)
    {
        return NativeButtons.Single(binding => binding.Mask == button).Action;
    }
    public ControlDevice LastInputDevice { get; private set; }
    internal string BindingPrompt(ControlAction action) => BindingHint(action, true);

    public string BindingHint(ControlAction action) => BindingHint(action, false);

    private string BindingHint(ControlAction action, bool prompt, ControlDevice? device = null)
    {
        var source = (Profile, Device: device ?? LastInputDevice, Presentation: ControllerPresentation);
        if (bindingHintSource != source)
        {
            bindingHints.Clear();
            bindingHintSource = source;
        }
        var key = (action, prompt);
        if (bindingHints.TryGetValue(key, out string? cached))
        {
            return cached;
        }
        IReadOnlyList<InputChord> bindings = source.Profile.GetBindings(action, source.Device);
        if (bindings.Count == 0)
        {
            bindings = ControlsProfile.GetPermanentBindings(action, source.Device);
        }
        if (bindings.Count == 0 && source.Device == ControlDevice.Controller)
        {
            bindings = Profile.GetBindings(action, ControlDevice.Keyboard);
            if (bindings.Count == 0)
            {
                bindings = ControlsProfile.GetPermanentBindings(action, ControlDevice.Keyboard);
            }
        }
        string hint = bindings.Count == 0 ? "Unbound" : string.Join(" / ", bindings.Select(chord => prompt ? chord.FormatPrompt(source.Presentation) : chord.FormatDisplayName(source.Presentation)));
        bindingHints.Add(key, hint);
        return hint;
    }

    internal InputFrame Read(KeyboardState current, bool active) => Read(current, default, active);

    internal void SuppressHeldNameInput()
    {
        disarmedKeys.UnionWith(previousKeyboard.GetPressedKeys());
    }

    internal bool HasHeldUiButtons => (HeldControlButtons & 0xF0) != 0;

    internal void SuppressHeldUiInput(bool suppressSticks = true)
    {
        disarmedKeys.UnionWith(previousKeyboard.GetPressedKeys());
        disarmedButtons.UnionWith(PhysicalButtons.Where(previousPad.IsButtonDown));
        JourneyControlHeld = false;
        uiLeftStickDisarmed = suppressSticks;
        uiRightStickDisarmed = suppressSticks;
        MenuHorizontalPressed = 0;
        MenuHorizontalAction = 0;
        MenuHorizontalHeld = 0;
        MenuVerticalPressed = 0;
        MenuVerticalHeld = 0;
        horizontalRepeat.Reset();
        verticalRepeat.Reset();
    }

    internal void SuppressHeldMenuNavigation()
    {
        horizontalRepeat.Disarm();
        verticalRepeat.Disarm();
        MenuHorizontalPressed = 0;
        MenuHorizontalAction = 0;
        MenuVerticalPressed = 0;
        MenuVerticalHeld = 0;
        MenuHorizontalHeld = 0;
    }

    internal InputFrame SuppressInheritedMenuNavigation(InputFrame input)
    {
        bool freshHorizontal = MenuHorizontalPressed != 0;
        bool freshVertical = MenuVerticalPressed != 0;
        if (!freshHorizontal)
        {
            horizontalRepeat.Disarm();
            MenuHorizontalAction = 0;
            MenuHorizontalHeld = 0;
        }
        if (!freshVertical)
        {
            verticalRepeat.Disarm();
        }
        return input with { MenuHorizontal = freshHorizontal ? input.MenuHorizontal : 0, MenuVertical = freshVertical ? input.MenuVertical : 0 };
    }

    internal bool AllowsNameText(Keys key) => !disarmedKeys.Contains(key) && !IsArrowKey(key);

    internal InputFrame Read(KeyboardState current, GamePadState pad, bool active, SceneEventState? scriptedField = null, bool journeyControls = false, MouseState mouse = default, bool worldCamera = false)
        => Read(current, pad, active, System.Diagnostics.Stopwatch.GetElapsedTime(0), scriptedField, journeyControls, mouse, worldCamera);

    internal InputFrame Read(KeyboardState current, GamePadState pad, bool active, TimeSpan sampleTime, SceneEventState? scriptedField = null, bool journeyControls = false, MouseState mouse = default, bool worldCamera = false)
    {
        SampleTime = sampleTime;
        if (!pad.IsConnected)
        {
            pad = default;
        }
        consumedKeys.RemoveWhere(current.IsKeyUp);
        consumedButtons.RemoveWhere(pad.IsButtonUp);
        disarmedKeys.RemoveWhere(current.IsKeyUp);
        disarmedButtons.RemoveWhere(pad.IsButtonUp);
        bool deviceChanged = ControllerGeneration != previousGeneration;
        if (!active || !previousActive || bindingsChanged)
        {
            disarmedKeys.UnionWith(current.GetPressedKeys());
        }
        if (!active || !previousActive || bindingsChanged || deviceChanged || pad.IsConnected && !previousConnected)
        {
            disarmedButtons.UnionWith(PhysicalButtons.Where(pad.IsButtonDown));
        }
        worldCamera &= active && Profile.WorldCamera.Modern;
        (Vector2 movement, Vector2 camera) = SampleDevices(current, pad, mouse, active, deviceChanged, worldCamera);
        // A release can make a modified chord match, but only a new press can activate it.
        bool CanActivate(InputChord chord) => !chord.HasExactKeyboardModifiers || activeModifiedChords.Contains(chord) || chord.Keys.Any(previousKeyboard.IsKeyUp);
        IReadOnlyList<(ControlAction Action, ControlDevice Device, InputChord Chord)> matches = Profile.Match(current, pad, GuardianEditorEnabled && !TextEntryEnabled, scriptedField is not null, CanActivate, worldCamera);
        if (TextEntryEnabled)
        {
            matches = matches.Where(match => match.Device == ControlDevice.Controller).ToArray();
        }
        else if (NamingNavigationEnabled)
        {
            matches = matches.Where(match => match.Device == ControlDevice.Controller || IsNamingNavigationAction(match.Action) && !match.Chord.Keys.Any(IsArrowKey)).ToArray();
        }
        activeModifiedChords.Clear();
        foreach (var match in matches.Where(match => match.Chord.Count > 1))
        {
            InputChord chord = match.Chord;
            if (chord.HasExactKeyboardModifiers)
            {
                activeModifiedChords.Add(chord);
            }
            consumedKeys.UnionWith(chord.IsModifierOnly ? chord.Keys : chord.Keys.Where(key => !InputChord.IsModifier(key)));
            consumedButtons.UnionWith(chord.Buttons);
        }
        var effectiveMatches = matches.Where(match => !match.Chord.Keys.Any(disarmedKeys.Contains) && !match.Chord.Buttons.Any(disarmedButtons.Contains) && (match.Chord.Count > 1 || ControlsProfile.IsPermanentBinding(match.Action, match.Device, match.Chord) || !match.Chord.Keys.Any(consumedKeys.Contains) && !match.Chord.Buttons.Any(consumedButtons.Contains))).ToArray();
        HashSet<ControlAction> effective = effectiveMatches.Select(match => match.Action).ToHashSet();
        bool Down(ControlAction action) => active && effective.Contains(action);
        bool controlHeld = journeyControls && active && (current.IsKeyDown(Keys.LeftControl) || current.IsKeyDown(Keys.RightControl));
        journeyControlClaimed = controlHeld && (journeyControlClaimed || effectiveMatches.Any(match => match.Chord.Keys.Any(IsControlKey)));
        // A Ctrl chord can claim a modifier after its standalone press. Do not turn that claim into an Action release.
        JourneyControlCancelled = JourneyControlHeld && journeyControlClaimed && (HeldControlButtons & 0x40) == 0 && !Down(ControlAction.Confirm);
        JourneyControlHeld = controlHeld && !journeyControlClaimed
            && (current.IsKeyDown(Keys.LeftControl) && !disarmedKeys.Contains(Keys.LeftControl) || current.IsKeyDown(Keys.RightControl) && !disarmedKeys.Contains(Keys.RightControl))
            && Profile.GetBindings(ControlAction.Confirm, ControlDevice.Keyboard).Any(chord => chord.Keys.Length == 1 && chord.Keys[0] == Keys.X);
        bool Pressed(ControlAction action) => !NativeButtonsOwnInput && Down(action) && !previous.Contains(action) && (previousConnected || !pad.IsConnected || effectiveMatches.Any(match => match.Action == action && match.Device == ControlDevice.Keyboard));
        bool RecoveryDown(Keys key) => !NativeButtonsOwnInput && active && (RecoveryNavigationEnabled || NamingNavigationEnabled || TextEntryEnabled || ModsManagerEnabled) && !disarmedKeys.Contains(key) && !consumedKeys.Contains(key) && current.IsKeyDown(key);
        bool RecoveryPressed(Keys key) => RecoveryDown(key) && previousKeyboard.IsKeyUp(key);
        float horizontal = Down(ControlAction.MoveRight) || Down(ControlAction.MoveLeft) ? (Down(ControlAction.MoveRight) ? 1 : 0) - (Down(ControlAction.MoveLeft) ? 1 : 0) : active ? movement.X : 0;
        float vertical = Down(ControlAction.MoveDown) || Down(ControlAction.MoveUp) ? (Down(ControlAction.MoveDown) ? 1 : 0) - (Down(ControlAction.MoveUp) ? 1 : 0) : active ? -movement.Y : 0;
        (int stickHorizontal, int stickVertical) = ReadStickNavigation(movement, active);
        bool rightHeld = Down(ControlAction.MoveRight) || RecoveryDown(Keys.Right);
        bool leftHeld = Down(ControlAction.MoveLeft) || RecoveryDown(Keys.Left);
        bool downHeld = Down(ControlAction.MoveDown) || RecoveryDown(Keys.Down);
        bool upHeld = Down(ControlAction.MoveUp) || RecoveryDown(Keys.Up);
        int horizontalHeld = (rightHeld || stickHorizontal > 0 ? 1 : 0) - (leftHeld || stickHorizontal < 0 ? 1 : 0);
        int verticalHeld = (downHeld || stickVertical > 0 ? 1 : 0) - (upHeld || stickVertical < 0 ? 1 : 0);
        MenuHorizontalHeld = NativeButtonsOwnInput ? 0 : horizontalHeld;
        MenuVerticalHeld = NativeButtonsOwnInput ? 0 : verticalHeld;
        int horizontalNavigation = horizontalRepeat.Update(MenuHorizontalHeld, sampleTime);
        int verticalNavigation = verticalRepeat.Update(NativeButtonsOwnInput ? 0 : verticalHeld, sampleTime);
        MenuHorizontalPressed = horizontalRepeat.Pressed;
        MenuHorizontalAction = horizontalNavigation != 0 && (horizontalRepeat.Pressed != 0 || stickHorizontal == horizontalNavigation) ? horizontalNavigation : 0;
        MenuVerticalPressed = verticalRepeat.Pressed;
        if (NamingNavigationEnabled)
        {
            // Naming keeps its physical digital edges; text editing owns its own repeat.
            if (rightHeld || leftHeld)
            {
                horizontalNavigation = (Pressed(ControlAction.MoveRight) || RecoveryPressed(Keys.Right) ? 1 : 0) - (Pressed(ControlAction.MoveLeft) || RecoveryPressed(Keys.Left) ? 1 : 0);
            }
            if (downHeld || upHeld)
            {
                verticalNavigation = (Pressed(ControlAction.MoveDown) || RecoveryPressed(Keys.Down) ? 1 : 0) - (Pressed(ControlAction.MoveUp) || RecoveryPressed(Keys.Up) ? 1 : 0);
            }
        }
        SpeedToggleRequested = Pressed(ControlAction.SpeedToggle);
        DebugRoomRequested = Pressed(ControlAction.DebugRoom);
        BattleDebugRequested = Pressed(ControlAction.BattleDebug);
        BattleInstantVictoryRequested = Pressed(ControlAction.BattleInstantVictory);
        BattleInstantDefeatRequested = Pressed(ControlAction.BattleInstantDefeat);
        BattleAdvanceTurnRequested = Pressed(ControlAction.BattleAdvanceTurn);
        GunbladeTriggerRequested = Pressed(ControlAction.RotateRight);
        GuardianBoostRequested = Pressed(ControlAction.Card);
        GuardianFormSkipRequested = Pressed(ControlAction.CameraLeft);
        GameMenuRequested = Pressed(ControlAction.Menu);
        PauseRequested = Pressed(ControlAction.Pause);
        UiSwitchColumnRequested = GuardianEditorEnabled && !TextEntryEnabled && Pressed(ControlAction.GuardianSwitchColumn);
        bool switchColumnHeld = GuardianEditorEnabled && !TextEntryEnabled && Down(ControlAction.GuardianSwitchColumn);
        bool tabRequested = !switchColumnHeld && (Pressed(ControlAction.UiTab) || RecoveryPressed(Keys.Tab));
        UiReverseTabRequested = (GuardianEditorEnabled || ModsManagerEnabled) && tabRequested && (current.IsKeyDown(Keys.LeftShift) || current.IsKeyDown(Keys.RightShift));
        UiTabRequested = tabRequested && !UiReverseTabRequested;
        UiPaneFocus = Pressed(ControlAction.CameraLeft) ? -1 : Pressed(ControlAction.CameraRight) ? 1 : 0;
        UiCharacterPage = (Pressed(ControlAction.RotateRight) ? 1 : 0) - (Pressed(ControlAction.RotateLeft) ? 1 : 0);
        UiDetailRequested = Pressed(ControlAction.Card);
        UiConfirmRequested = Pressed(ControlAction.Confirm);
        UiCancelRequested = Pressed(ControlAction.Cancel);
        UiModSearchRequested = ModsManagerEnabled && !TextEntryEnabled && RecoveryPressed(Keys.F) && (current.IsKeyDown(Keys.LeftControl) || current.IsKeyDown(Keys.RightControl));
        UiTextEditRequested = null;
        if (TextEntryEnabled && active)
        {
            bool control = current.IsKeyDown(Keys.LeftControl) || current.IsKeyDown(Keys.RightControl);
            bool extend = current.IsKeyDown(Keys.LeftShift) || current.IsKeyDown(Keys.RightShift);
            Keys heldEdit = TextEditKeys.FirstOrDefault(key => current.IsKeyDown(key) && !disarmedKeys.Contains(key));
            if (heldEdit != Keys.None && (RecoveryPressed(heldEdit) || repeatingTextKey == heldEdit && sampleTime >= nextTextKey))
            {
                UiTextEditRequested = (heldEdit switch
                {
                    Keys.Back => UiEditCommand.Backspace,
                    Keys.Delete => UiEditCommand.Delete,
                    Keys.Left => UiEditCommand.Left,
                    Keys.Right => UiEditCommand.Right,
                    Keys.Home => UiEditCommand.Home,
                    _ => UiEditCommand.End
                }, extend);
                nextTextKey = sampleTime + TimeSpan.FromMilliseconds(repeatingTextKey == heldEdit ? 50 : 360);
            }
            repeatingTextKey = heldEdit == Keys.None ? null : heldEdit;
            if (control)
            {
                UiTextEditRequested = RecoveryPressed(Keys.A) ? (UiEditCommand.SelectAll, false) :
                    RecoveryPressed(Keys.V) ? (UiEditCommand.Paste, false) :
                    RecoveryPressed(Keys.C) ? (UiEditCommand.Copy, false) :
                    RecoveryPressed(Keys.X) ? (UiEditCommand.Cut, false) :
                    RecoveryPressed(Keys.Z) ? (extend ? UiEditCommand.Redo : UiEditCommand.Undo, false) : UiTextEditRequested;
            }
        }
        else
        {
            repeatingTextKey = null;
        }
        CancelHeld = !NativeButtonsOwnInput && Down(ControlAction.Cancel);
        if (CancelHeld)
        {
            CancelBindingHint = effectiveMatches.First(match => match.Action == ControlAction.Cancel).Chord.FormatDisplayName(ControllerPresentation);
        }
        HeldFieldButtons = 0;
        foreach ((ControlAction action, ushort mask) in NativeButtons)
        {
            if (Down(action))
            {
                HeldFieldButtons |= mask;
            }
        }
        HeldControlButtons = HeldFieldButtons;
        HeldDuelButtons = (ushort)(HeldControlButtons & 0xF0FF);
        if (active && Profile.HasDuelOverrides)
        {
            HeldDuelButtons = 0;
            foreach (var match in effectiveMatches)
            {
                ControlAction button = Profile.DuelButton(match.Action, match.Device);
                foreach ((ControlAction action, ushort mask) in NativeButtons)
                {
                    if (button == action)
                    {
                        HeldDuelButtons |= (ushort)(mask & 0xF0FF);
                        break;
                    }
                }
            }
        }
        if (!ReferenceEquals(sustainedField, scriptedField) || deviceChanged || previousConnected != pad.IsConnected)
        {
            sustainedButtons = 0;
        }
        sustainedField = scriptedField;
        // Sustain only the four native face buttons. Movement, Start and UI edges stay physical.
        sustainedButtons = Down(ControlAction.HoldFieldButtons) ? (ushort)(sustainedButtons | (HeldControlButtons & 0xF0)) : (ushort)0;
        HeldFieldButtons |= sustainedButtons;
        bool digitalMovement = Down(ControlAction.MoveUp) || Down(ControlAction.MoveDown) || Down(ControlAction.MoveLeft) || Down(ControlAction.MoveRight);
        if (active && !digitalMovement && movement.LengthSquared() > 0 && movement.Length() < Profile.WalkRunThreshold)
        {
            HeldFieldButtons |= 0x10;
        }
        bool confirm = UiConfirmRequested || RecoveryPressed(Keys.Enter);
        bool cancel = UiCancelRequested || RecoveryPressed(Keys.Escape);
        InputFrame input = new(horizontal, vertical, confirm, cancel, false, Pressed(ControlAction.QuickSave), verticalNavigation, Pressed(ControlAction.QuickLoad), Pressed(ControlAction.SaveMenu), Pressed(ControlAction.LoadMenu), horizontalNavigation, (Pressed(ControlAction.UiPageDown) || RecoveryPressed(Keys.PageDown) ? 1 : 0) - (Pressed(ControlAction.UiPageUp) || RecoveryPressed(Keys.PageUp) ? 1 : 0), CameraHorizontal: active ? camera.X != 0 ? camera.X : (Down(ControlAction.RotateRight) ? 1 : 0) - (Down(ControlAction.RotateLeft) ? 1 : 0) : 0, SecondaryVertical: active ? -camera.Y : 0, SecondaryHorizontal: active ? camera.X : 0);
        if (worldCamera)
        {
            float pitch = Math.Clamp((Down(ControlAction.CameraDown) ? 1 : 0) - (Down(ControlAction.CameraUp) ? 1 : 0) - camera.Y, -1, 1);
            bool zoom = Down(ControlAction.CameraLeft);
            input = input with
            {
                CameraVertical = zoom ? 0 : pitch,
                CameraZoom = zoom ? pitch : 0,
                CameraCenter = Pressed(ControlAction.CameraCenter)
            };
        }
        previous = effective;
        previousGeneration = ControllerGeneration;
        previousKeyboard = current;
        previousPad = pad;
        previousMouse = mouse;
        previousConnected = pad.IsConnected;
        previousActive = active;
        hasSampledInput = true;
        bindingsChanged = false;
        leftStickDeadZoneChanged = false;
        rightStickDeadZoneChanged = false;
        return NativeButtonsOwnInput ? default : input with { MenuVertical = Math.Sign(input.MenuVertical), MenuHorizontal = Math.Sign(input.MenuHorizontal), CardChallenge = UiDetailRequested };
    }

    private (Vector2 Movement, Vector2 Camera) SampleDevices(KeyboardState current, GamePadState pad, MouseState mouse, bool active, bool deviceChanged, bool worldCamera)
    {
        Vector2 movement = ApplyRadialDeadZone(pad.ThumbSticks.Left, Profile.LeftStickDeadZone);
        Vector2 camera = ApplyRadialDeadZone(pad.ThumbSticks.Right, Profile.RightStickDeadZone);
        if (!active || !previousActive || bindingsChanged || deviceChanged || hasSampledInput && pad.IsConnected && !previousConnected)
        {
            leftStickDisarmed |= movement != Vector2.Zero;
            rightStickDisarmed |= camera != Vector2.Zero;
        }
        if (leftStickDeadZoneChanged && menuHorizontal == 0 && menuVertical == 0)
        {
            // A lower dead zone must not turn a stationary stick into a fresh menu press.
            Vector2 previousMovement = ApplyRadialDeadZone(previousPad.ThumbSticks.Left, Profile.LeftStickDeadZone);
            leftStickDisarmed |= Math.Max(Math.Abs(previousMovement.X), Math.Abs(previousMovement.Y)) >= 0.5f;
        }
        if (rightStickDeadZoneChanged)
        {
            rightStickDisarmed |= previousPad.ThumbSticks.Right != Vector2.Zero;
        }
        leftStickDisarmed &= movement != Vector2.Zero;
        rightStickDisarmed &= camera != Vector2.Zero;
        uiLeftStickDisarmed &= movement != Vector2.Zero;
        uiRightStickDisarmed &= camera != Vector2.Zero;
        if (leftStickDisarmed || uiLeftStickDisarmed)
        {
            movement = Vector2.Zero;
        }
        if (rightStickDisarmed || uiRightStickDisarmed)
        {
            camera = Vector2.Zero;
        }

        bool leftStickEngaged = movement != Vector2.Zero && ApplyRadialDeadZone(previousPad.ThumbSticks.Left, Profile.LeftStickDeadZone) == Vector2.Zero;
        bool rightStickEngaged = camera != Vector2.Zero && ApplyRadialDeadZone(previousPad.ThumbSticks.Right, Profile.RightStickDeadZone) == Vector2.Zero;
        bool keyPressed = active && current.GetPressedKeys().Any(key => previousKeyboard.IsKeyUp(key) && !disarmedKeys.Contains(key));
        bool padPressed = active && (leftStickEngaged || rightStickEngaged || PhysicalButtons.Any(button => pad.IsButtonDown(button) && previousPad.IsButtonUp(button) && !disarmedButtons.Contains(button)));

        // Compare host samples across view rebuilds. A fresh navigation press takes priority over incidental motion.
        bool mouseActive = active && previousActive && hasSampledInput;
        PointerMoved = mouseActive && mouse.Position != previousMouse.Position && !keyPressed && !padPressed;
        bool pointerInput = PointerMoved && !worldCamera || mouseActive && (mouse.ScrollWheelValue != previousMouse.ScrollWheelValue || mouse.HorizontalScrollWheelValue != previousMouse.HorizontalScrollWheelValue || MouseButtonPressed(mouse, previousMouse));
        if (pointerInput)
        {
            SuppressHeldMenuNavigation();
        }

        ControlDevice device = LastInputDevice;
        if (!pad.IsConnected || keyPressed || pointerInput)
        {
            device = ControlDevice.Keyboard;
        }
        else if (padPressed)
        {
            device = ControlDevice.Controller;
        }
        // Walking, steering and looking can belong to different devices at the same time.
        if (worldCamera || device == LastInputDevice)
        {
            LastInputDevice = device;
            return (movement, camera);
        }

        // A held control on the outgoing device must neither repeat nor mask the same action on the incoming device.
        LastInputDevice = device;
        previous.Clear();
        horizontalRepeat.Reset();
        verticalRepeat.Reset();
        if (device == ControlDevice.Controller)
        {
            disarmedKeys.UnionWith(current.GetPressedKeys());
            return (movement, camera);
        }
        // Simultaneous fresh presses keep the existing combined directional input.
        if (padPressed)
        {
            return (movement, camera);
        }
        disarmedButtons.UnionWith(PhysicalButtons.Where(pad.IsButtonDown));
        // Closing the menu can resume continuous movement. Focus and connection guards remain independent.
        uiLeftStickDisarmed |= movement != Vector2.Zero;
        uiRightStickDisarmed |= camera != Vector2.Zero;
        return default;
    }

    private static bool MouseButtonPressed(MouseState current, MouseState previous)
    {
        return current.LeftButton > previous.LeftButton || current.RightButton > previous.RightButton ||
            current.MiddleButton > previous.MiddleButton || current.XButton1 > previous.XButton1 || current.XButton2 > previous.XButton2;
    }

    private static readonly Keys[] TextEditKeys = [Keys.Back, Keys.Delete, Keys.Left, Keys.Right, Keys.Home, Keys.End];

    private static bool IsArrowKey(Keys key) => key is Keys.Up or Keys.Down or Keys.Left or Keys.Right;

    private static bool IsControlKey(Keys key) => key is Keys.LeftControl or Keys.RightControl;

    private static bool IsNamingNavigationAction(ControlAction action) => action is ControlAction.MoveUp or ControlAction.MoveDown or ControlAction.MoveLeft or ControlAction.MoveRight or ControlAction.Confirm or ControlAction.Cancel or ControlAction.RotateLeft or ControlAction.RotateRight or ControlAction.UiTab or ControlAction.UiPageUp or ControlAction.UiPageDown;

    private (int Horizontal, int Vertical) ReadStickNavigation(Vector2 movement, bool active)
    {
        int horizontal = 0;
        int vertical = 0;
        if (active)
        {
            float threshold = menuHorizontal != 0 || menuVertical != 0 ? 0.35f : 0.5f;
            bool keepHorizontal = menuHorizontal != 0 && Math.Abs(movement.X) >= threshold && Math.Abs(movement.X) + 0.15f >= Math.Abs(movement.Y);
            bool keepVertical = menuVertical != 0 && Math.Abs(movement.Y) >= threshold && Math.Abs(movement.Y) + 0.15f >= Math.Abs(movement.X);
            if (keepHorizontal || !keepVertical && Math.Abs(movement.X) > Math.Abs(movement.Y))
            {
                horizontal = Math.Abs(movement.X) >= threshold ? Math.Sign(movement.X) : 0;
            }
            else
            {
                vertical = Math.Abs(movement.Y) >= threshold ? -Math.Sign(movement.Y) : 0;
            }
        }
        menuHorizontal = horizontal;
        menuVertical = vertical;
        return (horizontal, vertical);
    }

    private sealed class MenuAxisRepeat
    {
        private int direction;
        private TimeSpan nextRepeat;
        private int disarmedDirection;

        public int Pressed { get; private set; }

        public int Update(int heldDirection, TimeSpan sampleTime)
        {
            Pressed = 0;
            if (heldDirection != disarmedDirection)
            {
                disarmedDirection = 0;
            }
            if (disarmedDirection != 0)
            {
                return 0;
            }
            if (heldDirection == 0)
            {
                Reset();
                return 0;
            }
            if (heldDirection != direction)
            {
                direction = heldDirection;
                Pressed = direction;
                nextRepeat = sampleTime + TimeSpan.FromMilliseconds(350);
                return direction;
            }
            if (sampleTime >= nextRepeat)
            {
                nextRepeat = sampleTime + TimeSpan.FromMilliseconds(100);
                return direction;
            }
            return 0;
        }

        public void Disarm()
        {
            if (direction != 0)
            {
                disarmedDirection = direction;
            }
            direction = 0;
            nextRepeat = TimeSpan.Zero;
            Pressed = 0;
        }

        public void Reset()
        {
            disarmedDirection = 0;
            direction = 0;
            nextRepeat = TimeSpan.Zero;
            Pressed = 0;
        }
    }

    internal static Vector2 ApplyRadialDeadZone(Vector2 value, float deadZone = 0.2f)
    {
        if (!float.IsFinite(deadZone) || deadZone < 0 || deadZone > 0.5f)
        {
            throw new ArgumentOutOfRangeException(nameof(deadZone));
        }
        float length = value.Length();
        if (!float.IsFinite(length) || length <= deadZone)
        {
            return Vector2.Zero;
        }
        return value / length * Math.Clamp((length - deadZone) / (1 - deadZone), 0, 1);
    }

    private static readonly (ControlAction Action, ushort Mask)[] NativeButtons =
    [
        (ControlAction.MoveUp, 0x1000),
        (ControlAction.MoveRight, 0x2000),
        (ControlAction.MoveDown, 0x4000),
        (ControlAction.MoveLeft, 0x8000),
        (ControlAction.Confirm, 0x40),
        (ControlAction.Cancel, 0x10),
        (ControlAction.Menu, 0x20),
        (ControlAction.Card, 0x80),
        (ControlAction.CameraLeft, 0x01),
        (ControlAction.CameraRight, 0x02),
        (ControlAction.RotateLeft, 0x04),
        (ControlAction.RotateRight, 0x08),
        (ControlAction.Select, 0x100),
        (ControlAction.Pause, 0x800)
    ];
}
