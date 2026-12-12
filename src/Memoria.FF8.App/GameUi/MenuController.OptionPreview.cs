using System.Diagnostics;
using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal Func<int, int>? ReadEffectiveMsaaSamples { get; set; }
    internal Action<int>? PlaySettingsReferenceSound { get; set; }
    internal Func<bool>? IsSettingsBattleTextureAvailable { get; set; }
    internal Action<IUiCanvas, UiRect, bool>? DrawSettingsBattleTexture { get; set; }

    private UiElement? BuildOptionPreview(string id, List<SettingsAction> actions)
    {
        if (id == "Turn order" && ConfigValue(id) != nameof(BattleTurnOrderMode.Off) && !Ff7Settings)
        {
            var action = new SettingsAction(TurnOrderText("configure", "Configure turn order…"), OpenTurnOrderEditor);
            actions.Add(action);
            return SettingsCommand("turn-order-configure", action.Label, action.Invoke);
        }
        if (id == "Texture filtering")
        {
            return BuildBattleTextureComparison(id);
        }
        if (TryGetSettingsModel(id, out SettingsModelKind model))
        {
            var preview = SettingsStack("settings-preview-model");
            preview.Children.Add(PreviewCard(SettingsModelValue(id), BuildSettingsModel(id, model, closeUp: false)));
            if (SettingsModelAvailable(model) && SelectedEntry?.Enabled == true)
            {
                var action = new SettingsAction(SystemText("settings.preview.expand-model", "Full-screen preview"), () => OpenSettingsModel(id));
                actions.Add(action);
                preview.Children.Add(SettingsCommand("settings-preview-expand", action.Label, action.Invoke));
            }
            return preview;
        }
        if (id is "Text scale" or "UI font" or "UI font size" or "UI presentation")
        {
            UiPreferences preferences = FontPreferences;
            string font = preferences.GetUiFontFamily(Presentation);
            string[] items = [SystemText("settings.preview.item.potion", "Potion"), SystemText("settings.preview.item.hi-potion", "Hi-Potion"), SystemText("settings.preview.item.phoenix-down", "Phoenix Down")];
            InventorySettingsSample CurrentSample() => new(items, font, preferences.UiFontSize * preferences.TextScale / 100f) { Id = "ui-font-preview" };
            if (id == "Text scale" && preferences.TextScale != 100)
            {
                return PreviewComparison(SystemText("settings.preview.default-menu-scale", "100% menu text"), new InventorySettingsSample(items, font, preferences.UiFontSize),
                    FormatSystemText("settings.preview.menu-scale", "{0}% menu text", preferences.TextScale), CurrentSample());
            }
            return PreviewCard(SystemText("settings.preview.inventory", "Inventory sample"), CurrentSample());
        }
        if (id is "Dialogue font" or "Dialogue font size" or "Field message")
        {
            UiPreferences preferences = FontPreferences;
            string line = SystemText("settings.preview.dialogue-line", "The next train leaves in five minutes.");
            var sample = new DialogueSettingsSample(line, preferences.DialogueFontFamily, preferences.DialogueFontSize * 2, ConfigPreviewInt("Field message", 3)) { Id = "dialogue-font-preview", Height = 96 * Math.Min(1.5f, TextScale) };
            UiStack dialogue = SettingsStack("settings-preview-dialogue");
            dialogue.Children.Add(PreviewCard(SystemText("settings.preview.dialogue", "Dialogue"), sample));
            if (id == "Field message" && SelectedEntry?.Enabled == true)
            {
                var action = new SettingsAction(SystemText("settings.preview.replay", "Replay"), sample.Replay);
                actions.Add(action);
                dialogue.Children.Add(SettingsCommand("settings-preview-replay", action.Label, action.Invoke));
            }
            return dialogue;
        }
        if (id is "left-deadzone" or "right-deadzone" or "run-threshold")
        {
            ControllerSettings controller = CurrentControls.Controller;
            float radius = id == "left-deadzone" ? controller.LeftStickDeadZone : id == "right-deadzone" ? controller.RightStickDeadZone : controller.WalkRunThreshold;
            return PreviewCard(SystemText("settings.preview.stick-range", "Stick travel"), new SettingDiagram(SettingDiagramKind.Stick) { Ratio = radius });
        }
        if (id == "presentation")
        {
            string bindings = string.Join("   ", new[] { ControlAction.Confirm, ControlAction.Cancel, ControlAction.Card }.Select(action => ControlsBindingText(action, ControlDevice.Controller)));
            return PreviewCard(SystemText("settings.preview.controller-labels", "Current controller labels"), Label(bindings, 24, UiTextFlow.Wrap));
        }
        if (id is "Music volume" or "Effect volume" or "Voice volume" && SelectedEntry?.Enabled == true && PlaySettingsReferenceSound is { } play)
        {
            string value = ConfigValue(id);
            int volume = int.TryParse(value.TrimEnd('%'), CultureInfo.InvariantCulture, out int percent) ? Math.Clamp(percent, 0, 100) : 0;
            var action = new SettingsAction(SystemText("settings.preview.audio", "Play reference sound"), () =>
            {
                try
                {
                    play(volume);
                }
                catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException)
                {
                    Console.Error.WriteLine(exception);
                    SetSystemMessage(() => SystemText("settings.preview.audio-unavailable", "The reference sound could not be played."));
                    _view = null;
                }
            });
            actions.Add(action);
            return SettingsCommand("settings-preview-audio", action.Label, action.Invoke);
        }
        if (id.StartsWith("Triple Triad ", StringComparison.Ordinal))
        {
            TripleTriadSettings board = new TripleTriadSettings
            {
                Width = ConfigPreviewInt("Triple Triad width", 3),
                Height = ConfigPreviewInt("Triple Triad height", 3),
                BlockedCellCount = ConfigPreviewInt("Triple Triad blocked cells", 0),
                HandSize = ConfigPreviewInt("Triple Triad hand size", 5)
            }.NormalizeForDifficulty(Enum.Parse<BattleDifficulty>(ConfigValue("Difficulty")));
            return PreviewCard(FormatSystemText("settings.preview.triad", "{0} × {1} board · {2} blocked · {3} cards", board.Width, board.Height, board.BlockedCellCount, board.HandSize),
                new SettingDiagram(SettingDiagramKind.Board) { Number = board.BlockedCellCount, Columns = board.Width, Rows = board.Height, Hand = board.HandSize });
        }
        return null;
    }

    private UiElement BuildBattleTextureComparison(string id)
    {
        if (DrawSettingsBattleTexture is not { } draw || IsSettingsBattleTextureAvailable?.Invoke() == false)
        {
            return Label(SystemText("settings.preview.battle-texture-unavailable", "Battle texture preview unavailable"), 16, UiTextFlow.Wrap);
        }

        UiStack preview = SettingsStack("settings-preview-texture-filtering");
        preview.Children.Add(Label(SystemText("settings.preview.gunblade-trigger", "Gunblade trigger"), 16, UiTextFlow.Wrap));
        var comparison = new UiGrid { Gap = 4 };
        comparison.RowDefinitions.Add(UiGridLength.Auto);
        comparison.ColumnDefinitions.Add(UiGridLength.Star());
        comparison.ColumnDefinitions.Add(UiGridLength.Star());
        Place(comparison, MakeSample(false, "Off"), 0);
        Place(comparison, MakeSample(true, "On"), 0, 1);
        preview.Children.Add(comparison);
        return preview;

        UiElement MakeSample(bool enabled, string value)
        {
            var sample = new BattleTexturePreviewSurface((canvas, bounds) => draw(canvas, bounds, enabled))
            {
                Id = enabled ? "settings-texture-filtering-on" : "settings-texture-filtering-off",
                Height = 122 * MathF.Min(1.25f, TextScale)
            };
            return PreviewCard(LocalizeSettingValue(id, value), sample);
        }
    }

    private sealed class BattleTexturePreviewSurface(Action<IUiCanvas, UiRect> draw) : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            draw(canvas, Bounds);
        }
    }

    private int ConfigPreviewInt(string id, int fallback) => int.TryParse(ConfigValue(id), CultureInfo.InvariantCulture, out int value) ? value : fallback;

    private UiElement PreviewComparison(string firstLabel, UiElement first, string secondLabel, UiElement second)
    {
        UiStack comparison = SettingsStack("settings-comparison");
        comparison.Children.Add(PreviewCard(firstLabel, first));
        comparison.Children.Add(PreviewCard(secondLabel, second));
        return comparison;
    }

    private UiElement PreviewCard(string caption, UiElement content)
    {
        UiStack card = SettingsStack("settings-preview-card");
        card.Children.Add(Label(caption, 16, UiTextFlow.Wrap));
        if (content is SettingsModelSurface)
        {
            content.Height = 172 * MathF.Min(1.25f, TextScale);
        }
        else if (content is SettingDiagram)
        {
            content.Height = 90 * MathF.Min(1.5f, TextScale);
        }
        else if (content is InventorySettingsSample inventory)
        {
            content.Height = Math.Max(75, inventory.TextSize * 4.5f);
        }
        card.Children.Add(content);
        return Panel(null, card);
    }

    private enum SettingDiagramKind { Stick, Board }

    private sealed class InventorySettingsSample(string[] items, string font, float textSize) : UiElement
    {
        public float TextSize => textSize;

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            theme.Panel(canvas, Bounds);
            float height = Bounds.Height / items.Length;
            for (int index = 0; index < items.Length; index++)
            {
                var row = new UiRect(Bounds.X + 8, Bounds.Y + index * height, Math.Max(0, Bounds.Width - 16), height);
                float digits = textSize * 1.65f;
                var label = new UiRect(row.X, row.Y, Math.Max(0, row.Width - digits - 4), row.Height);
                var count = new UiRect(row.Right - digits, row.Y, digits, row.Height);
                if (index == 0)
                {
                    theme.Selection(canvas, row);
                }
                canvas.Text(items[index], textSize, label, theme.Foreground, font, UiAlignment.Center, UiTextFlow.Wrap);
                canvas.Text((6 - index * 2).ToString(CultureInfo.InvariantCulture), textSize, count, theme.Foreground, font, UiAlignment.Center, UiTextFlow.SingleLine);
            }
        }
    }

    private sealed class DialogueSettingsSample(string text, string font, float textSize, int speed) : UiElement
    {
        private readonly Stopwatch reveal = new();
        private readonly int[] boundaries = StringInfo.ParseCombiningCharacters(text);

        public void Replay() => reveal.Restart();

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            int shown = reveal.IsRunning ? (int)(reveal.Elapsed.TotalSeconds * DialoguePager.CharactersPerSecond(speed)) : boundaries.Length;
            int length = shown < boundaries.Length ? boundaries[shown] : text.Length;
            canvas.Text(text[..length], textSize, Bounds.Inset(5), theme.Foreground, font, UiAlignment.Start, UiTextFlow.Wrap);
        }
    }

    private sealed class SettingDiagram(SettingDiagramKind kind) : UiElement
    {
        public int Number { get; init; }
        public float Ratio { get; init; }
        public int Columns { get; init; }
        public int Rows { get; init; }
        public int Hand { get; init; }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Fill(Bounds, theme.BorderDark);
            switch (kind)
            {
                case SettingDiagramKind.Stick:
                    DrawStick(canvas, theme);
                    break;
                case SettingDiagramKind.Board:
                    DrawBoard(canvas, theme);
                    break;
            }
        }

        private void DrawStick(IUiCanvas canvas, UiTheme theme)
        {
            float radius = Math.Min(Bounds.Width, Bounds.Height) * 0.43f;
            float x = Bounds.X + Bounds.Width / 2;
            float y = Bounds.Y + Bounds.Height / 2;
            DrawDisc(canvas, x, y, radius, radius, theme.BorderLight);
            DrawDisc(canvas, x, y, radius * 0.95f, radius * 0.95f, theme.BorderDark);
            DrawDisc(canvas, x, y, radius * Ratio, radius * Ratio, theme.Highlight);
            float marker = Math.Max(2, 0.08f * radius);
            DrawDisc(canvas, x + radius * 0.48f, y - radius * 0.4f, marker, marker, theme.SliderMarker);
        }

        private static void DrawDisc(IUiCanvas canvas, float x, float y, float radiusX, float radiusY, UiColor color)
        {
            const int strips = 30;
            float height = 2 * radiusY / strips;
            for (int index = 0; index < strips; index++)
            {
                float fraction = (index + 0.5f) * 2 / strips - 1;
                float halfWidth = radiusX * MathF.Sqrt(Math.Max(0, 1 - fraction * fraction));
                canvas.Fill(new UiRect(x - halfWidth, y - radiusY + index * height, 2 * halfWidth, height), color);
            }
        }

        private void DrawBoard(IUiCanvas canvas, UiTheme theme)
        {
            int columns = Math.Clamp(Columns, 2, 5);
            int rows = Math.Clamp(Rows, 2, 5);
            float boardHeight = Bounds.Height * 0.73f;
            float cell = Math.Min(Bounds.Width / columns, boardHeight / rows) - 2;
            if (cell <= 0)
            {
                return;
            }
            float left = Bounds.X + (Bounds.Width - columns * (cell + 2)) / 2;
            float top = Bounds.Y + (boardHeight - rows * (cell + 2)) / 2;
            for (int index = 0; index < rows * columns; index++)
            {
                float x = left + index % columns * (cell + 2);
                float y = top + index / columns * (cell + 2);
                var tile = new UiRect(x, y, cell, cell);
                canvas.Fill(tile, index < Number ? theme.BorderDark : theme.Highlight);
                if (index < Number)
                {
                    canvas.Line(x, y, x + cell, y + cell, theme.Muted, 1);
                    canvas.Line(x + cell, y, x, y + cell, theme.Muted, 1);
                }
            }
            int cards = Math.Clamp(Hand, 0, 5);
            float cardHeight = Bounds.Height * 0.19f;
            float cardWidth = Math.Min(cardHeight * 0.7f, Bounds.Width / 7);
            float handLeft = Bounds.X + (Bounds.Width - cards * (cardWidth + 3)) / 2;
            for (int index = 0; index < cards; index++)
            {
                var card = new UiRect(handLeft + index * (cardWidth + 3), Bounds.Y + boardHeight + 3, cardWidth, cardHeight);
                canvas.Fill(card, theme.BorderLight);
                canvas.Fill(card.Inset(1), theme.Highlight);
                canvas.Line(card.X + 2, card.Y + 3, card.Right - 2, card.Bottom - 3, theme.Foreground, 1);
            }
        }
    }
}
