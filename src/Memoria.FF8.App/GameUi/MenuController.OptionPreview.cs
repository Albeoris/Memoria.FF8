using System.Diagnostics;
using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal Func<int, int>? ReadEffectiveMsaaSamples { get; set; }
    internal Action<int>? PlaySettingsReferenceSound { get; set; }

    private UiElement? BuildOptionPreview(string id)
    {
        if (id == "Anti-aliasing")
        {
            int requested = ConfigValue(id) switch { "MSAA 2x" => 2, "MSAA 4x" => 4, "MSAA 8x" => 8, _ => 0 };
            int samples = ReadEffectiveMsaaSamples?.Invoke(requested) ?? GraphicsDeviceSettings.LimitSceneMsaaSamples(requested);
            int example = requested == 0 ? ReadEffectiveMsaaSamples?.Invoke(4) ?? 4 : samples;
            UiStack results = SettingsStack("settings-preview-msaa");
            if (requested > samples)
            {
                results.Children.Add(Label(FormatSystemText("settings.preview.requested-samples", "Requested {0}× MSAA", requested), 16, UiTextFlow.Wrap));
            }
            results.Children.Add(PreviewCard(SystemText("settings.preview.scene", "Illustration · Railing and selected edge"), new SettingDiagram(SettingDiagramKind.RailScene)));
            string off = PreviewState(SystemText("settings.preview.edge-off", "Off · Enlarged edge"), samples <= 1);
            results.Children.Add(PreviewCard(off, new SettingDiagram(SettingDiagramKind.Edge) { Number = 1 }));
            if (example > 1)
            {
                string mode = ReadEffectiveMsaaSamples is null || requested == 0
                    ? FormatSystemText("settings.preview.samples", "{0}× MSAA illustration", example)
                    : FormatSystemText("settings.preview.effective-samples", "{0}× effective MSAA", samples);
                results.Children.Add(PreviewCard(PreviewState(mode, samples > 1), new SettingDiagram(SettingDiagramKind.Edge) { Number = example }));
            }
            return results;
        }
        if (id == "Native field shadows")
        {
            bool enabled = ConfigValue(id) == "On";
            return PreviewComparison(
                PreviewState(SystemText("setting.value.off", "Off"), !enabled), new SettingDiagram(SettingDiagramKind.FieldActor),
                PreviewState(SystemText("setting.value.on", "On"), enabled), new SettingDiagram(SettingDiagramKind.FieldActor) { Number = 1 });
        }
        if (id is "Text scale" or "UI font" or "UI font size" or "UI presentation")
        {
            UiPreferences preferences = FontPreferences;
            string font = preferences.GetUiFontFamily(Presentation);
            string[] items = [SystemText("settings.preview.item.potion", "Potion"), SystemText("settings.preview.item.hi-potion", "Hi-Potion"), SystemText("settings.preview.item.phoenix-down", "Phoenix Down")];
            InventorySettingsSample CurrentSample() => new(items, font, preferences.UiFontSize * preferences.TextScale / 100f, Presentation) { Id = "ui-font-preview" };
            if (id == "Text scale" && preferences.TextScale != 100)
            {
                return PreviewComparison(SystemText("settings.preview.default-menu-scale", "100% menu text"), new InventorySettingsSample(items, font, preferences.UiFontSize, Presentation),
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
            if (id == "Field message")
            {
                dialogue.Children.Add(SettingsCommand("settings-preview-replay", SystemText("settings.preview.replay", "Replay"), sample.Replay));
            }
            return dialogue;
        }
        if (id is "Field FPS" or "World FPS" or "Battle FPS" or "Menu FPS" or "Show FPS" or "V-Sync")
        {
            string value = LocalizeSettingValue(id, ConfigValue(id));
            if (id == "Show FPS")
            {
                string counter = ConfigValue(id) == "On" ? FormatSystemText("settings.preview.fps", "{0} FPS", 60) : "";
                return PreviewCard(SystemText("settings.preview.fps-counter", "Example frame-rate overlay"), new SettingDiagram(SettingDiagramKind.FieldActor) { Overlay = counter });
            }
            return Label(FormatSystemText("settings.preview.frame-limit", "Selected value: {0}. Vertical sync and the display refresh rate can limit presentation further.", value), 16, UiTextFlow.Wrap);
        }
        if (id is "Enemy spell names" or "Scan hints" or "Achievement progress" or "Cursor")
        {
            return BuildBattleSettingPreview(id);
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
        if (id is "Music volume" or "Effect volume" or "Voice volume" && PlaySettingsReferenceSound is { } play)
        {
            string value = ConfigValue(id);
            int volume = int.TryParse(value.TrimEnd('%'), CultureInfo.InvariantCulture, out int percent) ? Math.Clamp(percent, 0, 100) : 0;
            return SettingsCommand("settings-preview-audio", SystemText("settings.preview.audio", "Play reference sound"), () =>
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

    private UiElement BuildBattleSettingPreview(string id)
    {
        string example = id switch
        {
            "Enemy spell names" => SystemText("settings.preview.enemy-action", "Enemy casts Thunder"),
            "Scan hints" => SystemText("settings.preview.scan", "Weak against fire"),
            "Achievement progress" => SystemText("settings.preview.achievement", "Achievement progress  3 / 10"),
            _ => SystemText("settings.preview.cursor", "Previous target")
        };
        bool enabled = ConfigValue(id) is not ("Off" or "Initial");
        return PreviewComparison(
            PreviewState(SystemText("setting.value.off", "Off"), !enabled), new SettingDiagram(SettingDiagramKind.FieldActor),
            PreviewState(SystemText("setting.value.on", "On"), enabled), new SettingDiagram(SettingDiagramKind.FieldActor) { Overlay = example });
    }

    private int ConfigPreviewInt(string id, int fallback) => int.TryParse(ConfigValue(id), CultureInfo.InvariantCulture, out int value) ? value : fallback;
    private string PreviewState(string label, bool active) => active ? FormatSystemText("settings.preview.selected", "{0} ✓", label) : label;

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
        if (content is SettingDiagram)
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

    private enum SettingDiagramKind { RailScene, Edge, FieldActor, Stick, Board }

    private sealed class InventorySettingsSample(string[] items, string font, float textSize, MenuPresentation style) : UiElement
    {
        public float TextSize => textSize;

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            UiTheme sampleTheme = style == MenuPresentation.Vector ? new VectorUiTheme() : new UiTheme();
            sampleTheme.Panel(canvas, Bounds);
            float height = Bounds.Height / items.Length;
            for (int index = 0; index < items.Length; index++)
            {
                var row = new UiRect(Bounds.X + 8, Bounds.Y + index * height, Math.Max(0, Bounds.Width - 16), height);
                float digits = textSize * 1.65f;
                var label = new UiRect(row.X, row.Y, Math.Max(0, row.Width - digits - 4), row.Height);
                var count = new UiRect(row.Right - digits, row.Y, digits, row.Height);
                if (index == 0)
                {
                    sampleTheme.Selection(canvas, row);
                }
                canvas.Text(items[index], textSize, label, sampleTheme.Foreground, font, UiAlignment.Center, UiTextFlow.Wrap);
                canvas.Text((6 - index * 2).ToString(CultureInfo.InvariantCulture), textSize, count, sampleTheme.Foreground, font, UiAlignment.Center, UiTextFlow.SingleLine);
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
        public string Overlay { get; init; } = "";
        public float Ratio { get; init; }
        public int Columns { get; init; }
        public int Rows { get; init; }
        public int Hand { get; init; }

        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.Fill(Bounds, theme.BorderDark);
            switch (kind)
            {
                case SettingDiagramKind.RailScene:
                    DrawRailScene(canvas, theme);
                    break;
                case SettingDiagramKind.Edge:
                    DrawEdge(canvas);
                    break;
                case SettingDiagramKind.FieldActor:
                    DrawActor(canvas, theme);
                    break;
                case SettingDiagramKind.Stick:
                    DrawStick(canvas, theme);
                    break;
                case SettingDiagramKind.Board:
                    DrawBoard(canvas, theme);
                    break;
            }
        }

        private void DrawEdge(IUiCanvas canvas)
        {
            const int columns = 22;
            const int rows = 12;
            const float edgeSlope = 0.53f;
            float pixelWidth = Bounds.Width / columns;
            float pixelHeight = Bounds.Height / rows;
            int samples = Math.Clamp(Number, 1, 8);
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    int bright = 0;
                    int shadow = 0;
                    for (int sample = 0; sample < samples; sample++)
                    {
                        float x = column + (sample + 0.5f) / samples;
                        float y = row + ((sample * 3 % samples) + 0.5f) / samples;
                        float edge = y - x * edgeSlope;
                        if (edge is > 0.25f and < 2.8f)
                        {
                            bright++;
                        }
                        else if (edge is >= 2.8f and < 4.2f)
                        {
                            shadow++;
                        }
                    }
                    canvas.Fill(new UiRect(Bounds.X + pixelWidth * column, Bounds.Y + pixelHeight * row, pixelWidth, pixelHeight),
                        new UiColor((byte)(33 + (177 * bright + 75 * shadow) / samples), (byte)(60 + (115 * bright + 24 * shadow) / samples), (byte)(69 + (47 * bright + 6 * shadow) / samples)));
                }
            }
        }

        private void DrawRailScene(IUiCanvas canvas, UiTheme theme)
        {
            float width = Bounds.Width;
            float height = Bounds.Height;
            canvas.Fill(Bounds, new UiColor(42, 75, 96));
            for (int band = 0; band < 5; band++)
            {
                float fraction = band / 5f;
                float x = Bounds.X + fraction * width;
                float y = Bounds.Y + height * (band % 2 == 0 ? 0.22f : 0.33f);
                canvas.Fill(new UiRect(x, y, width / 5 + 1, Bounds.Bottom - y), new UiColor((byte)(34 + 5 * band), 61, 70));
            }
            canvas.Fill(new UiRect(Bounds.X, Bounds.Y + height * 0.75f, width, height * 0.25f), new UiColor(75, 78, 71));
            for (int post = 0; post < 5; post++)
            {
                float x = Bounds.X + width * (0.07f + post * 0.21f);
                float y = Bounds.Y + height * (0.23f + post * 0.11f);
                canvas.Line(x, y, x, y + height * 0.26f, new UiColor(196, 163, 109), Math.Max(2, 0.02f * width));
            }
            float fromX = Bounds.X + width * 0.05f;
            float toX = Bounds.Right - width * 0.04f;
            canvas.Line(fromX, Bounds.Y + height * 0.25f, toX, Bounds.Y + height * 0.72f, new UiColor(108, 84, 75), height * 0.13f);
            canvas.Line(fromX, Bounds.Y + height * 0.22f, toX, Bounds.Y + height * 0.69f, new UiColor(210, 175, 116), height * 0.08f);
            UiRect crop = new(Bounds.X + width * 0.42f, Bounds.Y + height * 0.36f, width * 0.21f, height * 0.23f);
            canvas.Line(crop.X, crop.Y, crop.Right, crop.Y, theme.Foreground, 1);
            canvas.Line(crop.Right, crop.Y, crop.Right, crop.Bottom, theme.Foreground, 1);
            canvas.Line(crop.Right, crop.Bottom, crop.X, crop.Bottom, theme.Foreground, 1);
            canvas.Line(crop.X, crop.Bottom, crop.X, crop.Y, theme.Foreground, 1);
        }

        private void DrawActor(IUiCanvas canvas, UiTheme theme)
        {
            float middle = Bounds.X + Bounds.Width * 0.5f;
            float unit = MathF.Min(Bounds.Width / 7, Bounds.Height / 6);
            float ground = Bounds.Y + Bounds.Height * 0.8f;
            canvas.Fill(new UiRect(Bounds.X, ground - unit, Bounds.Width, Bounds.Bottom - ground + unit), new UiColor(84, 99, 79));
            if (Number > 0)
            {
                DrawDisc(canvas, middle + 0.6f * unit, ground - 0.12f * unit, unit * 0.64f, unit * 0.24f, new UiColor(32, 38, 35));
            }
            canvas.Fill(new UiRect(middle - unit * 0.46f, ground - unit * 3, unit * 0.92f, unit * 1.8f), new UiColor(125, 139, 171));
            DrawDisc(canvas, middle, ground - unit * 3.4f, unit * 0.47f, unit * 0.47f, new UiColor(236, 191, 157));
            canvas.Line(middle - unit * 0.22f, ground - unit * 1.35f, middle - unit * 0.42f, ground, new UiColor(65, 75, 96), unit * 0.35f);
            canvas.Line(middle + unit * 0.22f, ground - unit * 1.35f, middle + unit * 0.43f, ground, new UiColor(65, 75, 96), unit * 0.35f);

            if (Overlay.Length > 0)
            {
                UiRect banner = new(Bounds.X + 4, Bounds.Y + 4, Math.Max(0, Bounds.Width - 8), Bounds.Height * 0.39f);
                theme.Panel(canvas, banner);
                canvas.Text(Overlay, Math.Min(theme.FontSize, banner.Height * 0.54f), banner.Inset(3), theme.Foreground, UiAlignment.Center, UiTextFlow.Wrap);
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
