using System.Globalization;
using Albeoris.Games.FF8.Jsm.Core;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal const string TurnOrderEditorScreen = "turn-order-editor";
    internal bool IsTurnOrderEditor => ScreenId == TurnOrderEditorScreen;
    private BattleTurnOrderPreset turnOrderPreset;
    private double? turnOrderX;
    private double? turnOrderY;
    private TurnOrderPreviewElement? turnOrderPreview;
    private bool turnOrderPointerHeld;
    private bool turnOrderDragging;
    private float turnOrderGrabX;
    private float turnOrderGrabY;
    private int turnOrderHeldX;
    private int turnOrderHeldY;
    private TimeSpan? turnOrderSampleTime;
    private TimeSpan turnOrderHoldStarted;

    private string TurnOrderText(string key, string fallback) => SystemText("settings.turn-order." + key, fallback);

    private void RegisterTurnOrderEditor()
    {
        Register(new MenuScreenDefinition
        {
            Id = TurnOrderEditorScreen,
            Title = "Turn order configuration",
            Help = "Drag the turn order panel, or focus Move and hold a direction. Tab selects controls. Apply saves; Back cancels.",
            Entries = _ => []
        });
    }

    internal void OpenTurnOrderEditor()
    {
        if (Ff7Settings || FontPreferences.BattleTurnOrder == BattleTurnOrderMode.Off)
        {
            return;
        }
        turnOrderPreset = FontPreferences.BattleTurnOrderPreset;
        turnOrderX = FontPreferences.BattleTurnOrderX;
        turnOrderY = FontPreferences.BattleTurnOrderY;
        turnOrderPointerHeld = false;
        turnOrderDragging = false;
        turnOrderSampleTime = null;
        turnOrderHeldX = 0;
        turnOrderHeldY = 0;
        Push(TurnOrderEditorScreen);
    }

    private UiElement BuildTurnOrderEditor()
    {
        turnOrderPreview = new TurnOrderPreviewElement(this) { Id = "turn-order-preview" };
        turnOrderPreview.Children.Add(SettingsCommand("turn-order-move", TurnOrderText("move", "Move panel"), () => { }));
        turnOrderPreview.Children.Add(SettingsCommand("turn-order-preset", TurnOrderText("preset", "Preset") + ": " + TurnOrderText("preset." + turnOrderPreset, turnOrderPreset.ToString()), ToggleTurnOrderPreset));
        turnOrderPreview.Children.Add(SettingsCommand("turn-order-reset", TurnOrderText("reset", "Reset position"), () =>
        {
            turnOrderX = null;
            turnOrderY = null;
        }));
        turnOrderPreview.Children.Add(SettingsCommand("turn-order-apply", TurnOrderText("apply", "Apply"), ApplyTurnOrderEditor));
        turnOrderPreview.Children.Add(SettingsCommand("turn-order-back", TurnOrderText("back", "Back / Cancel"), Back));
        foreach (UiButton button in turnOrderPreview.Children.OfType<UiButton>())
        {
            button.FontSize = Math.Min(18, button.FontSize);
            button.TextInset = 12;
            button.PointerSize = 12;
        }
        return turnOrderPreview;
    }

    private void ToggleTurnOrderPreset()
    {
        turnOrderPreset = turnOrderPreset == BattleTurnOrderPreset.Classic ? BattleTurnOrderPreset.Compact : BattleTurnOrderPreset.Classic;
        if (turnOrderPreview?.Children.OfType<UiButton>().FirstOrDefault(button => button.Id == "turn-order-preset") is { } button)
        {
            button.Text = TurnOrderText("preset", "Preset") + ": " + TurnOrderText("preset." + turnOrderPreset, turnOrderPreset.ToString());
        }
    }

    private void ApplyTurnOrderEditor()
    {
        string value = string.Join("|", turnOrderPreset.ToString(), turnOrderX?.ToString("R", CultureInfo.InvariantCulture) ?? "", turnOrderY?.ToString("R", CultureInfo.InvariantCulture) ?? "");
        if (WriteAppearanceSetting("Turn order layout", value))
        {
            Back();
        }
    }

    private bool NavigateTurnOrderEditor(MenuInput input)
    {
        if (!IsTurnOrderEditor)
        {
            return false;
        }
        UiView view = BuildView();
        if (input == MenuInput.Cancel)
        {
            Back();
        }
        else if (input == MenuInput.Alternate)
        {
            ToggleTurnOrderPreset();
        }
        else if (input is MenuInput.Tab or MenuInput.ReverseTab)
        {
            UiElement[] controls = FocusableDescendants(view.Root).ToArray();
            int current = Array.IndexOf(controls, view.FocusedElement);
            int direction = input == MenuInput.ReverseTab ? -1 : 1;
            view.Focus(controls[(current + direction + controls.Length) % controls.Length]);
        }
        else if (input == MenuInput.Confirm)
        {
            if (view.FocusedElement?.Id == "turn-order-move")
            {
                view.Focus(FocusableDescendants(view.Root).First(element => element.Id == "turn-order-preset"));
            }
            else
            {
                view.Key(UiKey.Confirm);
            }
        }
        else if (view.FocusedElement?.Id != "turn-order-move")
        {
            UiKey? direction = input switch
            {
                MenuInput.Left => UiKey.Left,
                MenuInput.Right => UiKey.Right,
                MenuInput.Up => UiKey.Up,
                MenuInput.Down => UiKey.Down,
                _ => null
            };
            if (direction is { } key)
            {
                view.Key(key);
            }
        }
        return true;
    }

    internal void UpdateTurnOrderEditorInput(int heldX, int heldY, TimeSpan sampleTime)
    {
        if (!IsTurnOrderEditor)
        {
            turnOrderSampleTime = null;
            return;
        }
        UiView view = BuildView();
        if (view.FocusedElement?.Id != "turn-order-move" || heldX == 0 && heldY == 0)
        {
            turnOrderSampleTime = sampleTime;
            turnOrderHeldX = 0;
            turnOrderHeldY = 0;
            return;
        }
        bool newDirection = !turnOrderSampleTime.HasValue || heldX != turnOrderHeldX || heldY != turnOrderHeldY;
        if (newDirection || sampleTime < turnOrderSampleTime!.Value)
        {
            turnOrderHoldStarted = sampleTime;
            turnOrderSampleTime = sampleTime;
            turnOrderHeldX = heldX;
            turnOrderHeldY = heldY;
            if (newDirection)
            {
                UiRect initialPanel = turnOrderPreview!.PanelBounds;
                MoveTurnOrderPanel(initialPanel.X + heldX * 2, initialPanel.Y + heldY * 2);
            }
            return;
        }
        double elapsed = Math.Clamp((sampleTime - turnOrderSampleTime.Value).TotalSeconds, 0, .1);
        turnOrderSampleTime = sampleTime;
        double speed = 40 + Math.Min(280, (sampleTime - turnOrderHoldStarted).TotalSeconds * 140);
        UiRect panel = turnOrderPreview!.PanelBounds;
        MoveTurnOrderPanel(panel.X + (float)(heldX * elapsed * speed), panel.Y + (float)(heldY * elapsed * speed));
    }

    internal bool TurnOrderEditorPointer(float x, float y, bool pressed)
    {
        if (!IsTurnOrderEditor)
        {
            return false;
        }
        var point = BuildView().ToDesignPoint(x, y);
        bool owned = turnOrderDragging;
        if (pressed && !turnOrderPointerHeld && turnOrderPreview is { } preview && preview.PanelBounds.Contains(point.X, point.Y))
        {
            turnOrderDragging = true;
            owned = true;
            turnOrderGrabX = point.X - preview.PanelBounds.X;
            turnOrderGrabY = point.Y - preview.PanelBounds.Y;
        }
        if (turnOrderDragging && pressed)
        {
            MoveTurnOrderPanel(point.X - turnOrderGrabX, point.Y - turnOrderGrabY);
        }
        if (!pressed)
        {
            turnOrderDragging = false;
        }
        turnOrderPointerHeld = pressed;
        return owned;
    }

    private void MoveTurnOrderPanel(float x, float y)
    {
        if (turnOrderPreview is not { } preview)
        {
            return;
        }
        UiRect area = preview.SampleBounds;
        UiRect panel = preview.PanelBounds;
        turnOrderX = Math.Clamp((x - area.X) / Math.Max(1, area.Width - panel.Width), 0, 1);
        turnOrderY = Math.Clamp((y - area.Y) / Math.Max(1, area.Height - panel.Height), 0, 1);
    }

    internal UiRect TurnOrderEditorPanelBounds => turnOrderPreview?.PanelBounds ?? default;
    internal UiRect TurnOrderEditorSampleBounds => turnOrderPreview?.SampleBounds ?? default;

    private sealed class TurnOrderPreviewElement(MenuController menu) : UiElement
    {
        private static readonly BattleTurnOrderRow[] Rows =
        [
            new("Squall", true, false, new(UiImageKind.CharacterPortrait, (int)CharacterId.Squall), "S"),
            new("Training enemy A", false, false, new(UiImageKind.Card, 2), "A", true),
            new("Rinoa", true, false, new(UiImageKind.CharacterPortrait, (int)CharacterId.Rinoa), "R"),
            new("Ifrit", true, true, new(UiImageKind.GuardianForcePortrait, 2), "I"),
            new("Training enemy B", false, false, new(UiImageKind.Card, 2), "B"),
            new("Zell", true, false, new(UiImageKind.CharacterPortrait, (int)CharacterId.Zell), "Z"),
            new("Training enemy A", false, false, new(UiImageKind.Card, 2), "A"),
            new("Squall", true, false, new(UiImageKind.CharacterPortrait, (int)CharacterId.Squall), "S")
        ];
        private UiTheme theme = new();
        internal UiRect SampleBounds
        {
            get
            {
                float height = Math.Max(1, Bounds.Height - 160);
                float aspect = menu.junctionViewportWidth / menu.junctionViewportHeight;
                float width = Math.Min(Bounds.Width, height * aspect);
                height = width / aspect;
                return new UiRect(Bounds.X + (Bounds.Width - width) / 2, Bounds.Y + 44, width, height);
            }
        }
        internal UiRect PanelBounds
        {
            get
            {
                UiSize size = BattleTurnOrderRenderer.Measure(theme, menu.turnOrderPreset, menu.FontPreferences.BattleTurnOrder, Rows.Length, menu.TextScale);
                float scale = new BattleHudLayout(SampleBounds).Scale;
                size = new UiSize(size.Width * scale, size.Height * scale);
                return BattleTurnOrderLayout.Place(SampleBounds, size, menu.FontPreferences.BattleTurnOrderPosition, menu.turnOrderX, menu.turnOrderY, [], scale) ?? new UiRect(SampleBounds.X, SampleBounds.Y, size.Width, size.Height);
            }
        }

        public override void Arrange(UiRect bounds)
        {
            Bounds = bounds;
            float buttonWidth = Math.Min(200, bounds.Width / Children.Count);
            for (int index = 0; index < Children.Count; index++)
            {
                Children[index].Arrange(new UiRect(bounds.X + index * buttonWidth, bounds.Bottom - 54, buttonWidth, 54));
            }
        }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme selectedTheme)
        {
            theme = selectedTheme;
            canvas.Fill(Bounds, new UiColor(28, 53, 65));
            UiRect sample = SampleBounds;
            var image = MenuArtworkProvider.ReadTurnOrderPreview();
            float scale = Math.Max(sample.Width / image.Width, sample.Height / image.Height);
            canvas.PushClip(sample);
            canvas.Image(new(UiImageKind.TurnOrderPreview, 0), new UiRect(sample.X + (sample.Width - image.Width * scale) / 2, sample.Y + (sample.Height - image.Height * scale) / 2, image.Width * scale, image.Height * scale));
            canvas.PopClip();
            canvas.Text(menu.TurnOrderText("sample", "SAMPLE BATTLE · Turn order configuration"), 22, new UiRect(Bounds.X + 18, Bounds.Y + 12, Bounds.Width - 36, 34), new UiColor(255, 255, 255));
            canvas.Text(menu.TurnOrderText("instructions", "Drag the panel or hold directions on Move. Compact uses portraits; Names applies to Classic."), 14, new UiRect(Bounds.X + 18, Bounds.Bottom - 110, Bounds.Width - 36, 28), new UiColor(255, 255, 255));
            string hints = menu.FormatSystemText("settings.turn-order.input-hints", "{0} Select \u00b7 {1} Next button \u00b7 {2} Preset \u00b7 {3} Back", menu.CurrentBindingText(ControlAction.Confirm), menu.CurrentBindingText(ControlAction.UiTab), menu.CurrentBindingText(ControlAction.Card), menu.CurrentBindingText(ControlAction.Cancel));
            canvas.Text(hints, 14, new UiRect(Bounds.X + 18, Bounds.Bottom - 82, Bounds.Width - 36, 26), new UiColor(255, 255, 255));
            BattleTurnOrderRow[] rows = Rows.Select(row => row.Label.StartsWith("Training enemy", StringComparison.Ordinal) ? row with { Label = menu.TurnOrderText("enemy", "Training enemy") + " " + row.Fallback } : row).ToArray();
            BattleTurnOrderRenderer.Draw(canvas, theme, PanelBounds, rows, menu.turnOrderPreset, menu.FontPreferences.BattleTurnOrder, menu.TextScale, menu.SystemText("battle.hud.turn-order", "ORDER"));
        }
    }
}
