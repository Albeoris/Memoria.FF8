using System.Globalization;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private const int ChocoboJourneyPaletteDebugRow = 2;
    private const int ChocoboPaletteFirstRoleRow = 2;
    private const string ChocoboPaletteTextPrefix = "chocobo.journey.palette.";
    private static readonly (ChocoboPixelRole Role, string Id, string Label)[] ChocoboPaletteRoles =
    [
        (ChocoboPixelRole.Background, "background", "Background"),
        (ChocoboPixelRole.Sky, "sky", "Sky"),
        (ChocoboPixelRole.Ground, "ground", "Ground"),
        (ChocoboPixelRole.Chocobo, "chocobo", "Chocobo"),
        (ChocoboPixelRole.Interface, "interface", "Interface"),
        (ChocoboPixelRole.Enemy, "enemy", "Enemy"),
        (ChocoboPixelRole.Moomba, "moomba", "Moomba"),
        (ChocoboPixelRole.Cactuar, "cactuar", "Cactuar"),
        (ChocoboPixelRole.Sun, "sun", "Sun")
    ];
    private static readonly (ChocoboPalettePreset Preset, string Id, string Label)[] ChocoboPalettePresets =
    [
        (ChocoboPalettePreset.Realistic, "realistic", "Realistic"),
        (ChocoboPalettePreset.Meadow, "meadow", "Meadow"),
        (ChocoboPalettePreset.Seaside, "seaside", "Seaside")
    ];
    private static readonly (string Id, string Label)[] ChocoboPaletteChannels = [("red", "Red"), ("green", "Green"), ("blue", "Blue")];

    private int chocoboPaletteRoleIndex;
    private ChocoboPaletteSettings? chocoboPaletteColorDraft;
    private ChocoboPaletteSettings ChocoboJourneyPalette => chocoboJourneyOverlay == ChocoboJourneyOverlay.PaletteColor && chocoboPaletteColorDraft is { } draft ? draft : uiPreferences.ChocoboPalette;
    private ChocoboPixelRole ChocoboPaletteEditedRole => ChocoboPaletteRoles[chocoboPaletteRoleIndex].Role;
    private int ChocoboPaletteEditorRows => ChocoboPaletteFirstRoleRow + ChocoboPaletteRoles.Length + 1;
    private bool IsChocoboJourneyPaletteOverlay => chocoboJourneyOverlay is ChocoboJourneyOverlay.PaletteMode or ChocoboJourneyOverlay.PaletteEditor or ChocoboJourneyOverlay.PalettePresets or ChocoboJourneyOverlay.PaletteColor;

    private int ChocoboPaletteRowCount => chocoboJourneyOverlay switch
    {
        ChocoboJourneyOverlay.PaletteEditor => ChocoboPaletteEditorRows,
        ChocoboJourneyOverlay.PalettePresets => ChocoboPalettePresets.Length + 1,
        ChocoboJourneyOverlay.PaletteColor => ChocoboPaletteChannels.Length + 2,
        _ => 3
    };

    private void OpenChocoboJourneyPaletteMode()
    {
        SetChocoboJourneyOverlay(ChocoboJourneyOverlay.PaletteMode);
        chocoboJourneySelection = ChocoboJourneyPalette.Custom ? 1 : 0;
    }

    private void ReturnFromChocoboJourneyPalette()
    {
        switch (chocoboJourneyOverlay)
        {
            case ChocoboJourneyOverlay.PaletteMode:
                SetChocoboJourneyOverlay(ChocoboJourneyOverlay.Debug);
                chocoboJourneySelection = ChocoboJourneyPaletteDebugRow;
                break;
            case ChocoboJourneyOverlay.PaletteEditor:
                OpenChocoboJourneyPaletteMode();
                break;
            case ChocoboJourneyOverlay.PalettePresets:
                SetChocoboJourneyOverlay(ChocoboJourneyOverlay.PaletteEditor);
                chocoboJourneySelection = 1;
                break;
            case ChocoboJourneyOverlay.PaletteColor:
                chocoboPaletteColorDraft = null;
                SetChocoboJourneyOverlay(ChocoboJourneyOverlay.PaletteEditor);
                chocoboJourneySelection = ChocoboPaletteFirstRoleRow + chocoboPaletteRoleIndex;
                break;
        }
    }

    private void ApplyChocoboJourneyPalette(ChocoboPaletteSettings palette)
    {
        if (palette == uiPreferences.ChocoboPalette)
        {
            return;
        }
        UiPreferences preferences = uiPreferences with { ChocoboPalette = palette };
        preferences.Save(UiPreferencesPath);
        uiPreferences = preferences;
    }

    private ChocoboJourneyPaletteLayout MeasureChocoboJourneyPalette(Rectangle bounds)
    {
        return ChocoboJourneyPaletteLayout.Measure(bounds, ChocoboPaletteRowCount, footer: chocoboJourneyOverlay == ChocoboJourneyOverlay.PaletteColor);
    }

    private Rectangle GetChocoboJourneyDisplayBounds(Rectangle bounds)
    {
        return IsChocoboJourneyPaletteOverlay ? MeasureChocoboJourneyPalette(bounds).Preview : bounds;
    }

    private void UpdateChocoboJourneyPalette(InputFrame input, Point pointer, bool click)
    {
        if (input.Cancel || keyboard.GameMenuRequested || keyboard.PauseRequested)
        {
            ReturnFromChocoboJourneyPalette();
            return;
        }

        int direction = input.MenuVertical;
        if (direction == 0 && (keyboard.UiTabRequested || keyboard.UiReverseTabRequested))
        {
            direction = keyboard.UiReverseTabRequested ? -1 : 1;
        }
        int rowCount = ChocoboPaletteRowCount;
        if (direction != 0)
        {
            chocoboJourneySelection = (chocoboJourneySelection + Math.Sign(direction) + rowCount) % rowCount;
        }

        ChocoboJourneyPaletteLayout layout = MeasureChocoboJourneyPalette(GraphicsDevice.Viewport.Bounds);
        bool confirm = input.Confirm;
        if (click)
        {
            for (int row = 0; row < rowCount; row++)
            {
                if (layout.Row(row).Contains(pointer))
                {
                    chocoboJourneySelection = row;
                    confirm = true;
                    break;
                }
            }
        }

        if (chocoboJourneyOverlay == ChocoboJourneyOverlay.PaletteColor && chocoboJourneySelection < ChocoboPaletteChannels.Length)
        {
            UpdateChocoboJourneyRgb(input, pointer, click, layout);
            return;
        }
        if (chocoboJourneyOverlay == ChocoboJourneyOverlay.PaletteEditor && chocoboJourneySelection == 0 && keyboard.MenuHorizontalPressed != 0)
        {
            confirm = true;
        }
        if (!confirm)
        {
            return;
        }
        if (chocoboJourneySelection == rowCount - 1)
        {
            ReturnFromChocoboJourneyPalette();
            return;
        }

        switch (chocoboJourneyOverlay)
        {
            case ChocoboJourneyOverlay.PaletteMode:
                ApplyChocoboJourneyPalette(ChocoboJourneyPalette with { Custom = chocoboJourneySelection == 1 });
                if (chocoboJourneySelection == 1)
                {
                    SetChocoboJourneyOverlay(ChocoboJourneyOverlay.PaletteEditor);
                }
                break;
            case ChocoboJourneyOverlay.PaletteEditor:
                OpenChocoboJourneyPaletteEditorRow();
                break;
            case ChocoboJourneyOverlay.PalettePresets:
                ApplyChocoboJourneyPalette(ChocoboJourneyPalette.WithPreset(ChocoboPalettePresets[chocoboJourneySelection].Preset));
                ReturnFromChocoboJourneyPalette();
                break;
            case ChocoboJourneyOverlay.PaletteColor:
                ApplyChocoboJourneyPalette(ChocoboJourneyPalette);
                ReturnFromChocoboJourneyPalette();
                break;
        }
    }

    private void OpenChocoboJourneyPaletteEditorRow()
    {
        switch (chocoboJourneySelection)
        {
            case 0:
                ApplyChocoboJourneyPalette(ChocoboJourneyPalette with { DayNight = !ChocoboJourneyPalette.DayNight });
                break;
            case 1:
                SetChocoboJourneyOverlay(ChocoboJourneyOverlay.PalettePresets);
                chocoboJourneySelection = Array.FindIndex(ChocoboPalettePresets, preset => preset.Preset == ChocoboJourneyPalette.Preset);
                break;
            default:
                chocoboPaletteRoleIndex = chocoboJourneySelection - ChocoboPaletteFirstRoleRow;
                chocoboPaletteColorDraft = ChocoboJourneyPalette;
                SetChocoboJourneyOverlay(ChocoboJourneyOverlay.PaletteColor);
                break;
        }
    }

    private void UpdateChocoboJourneyRgb(InputFrame input, Point pointer, bool click, ChocoboJourneyPaletteLayout layout)
    {
        int channel = chocoboJourneySelection;
        uint color = ChocoboJourneyPalette.GetColor(ChocoboPaletteEditedRole);
        int component = ChocoboRgbComponent(color, channel);
        int coarseDirection = keyboard.LastInputDevice == ControlDevice.Controller ? keyboard.UiCharacterPage : Math.Sign(input.MenuPage);
        int next = component + Math.Sign(input.MenuHorizontal) + coarseDirection * 16;
        if (click)
        {
            var (decrease, track, increase, _) = layout.RgbControls(channel);
            if (decrease.Contains(pointer))
            {
                next = component - 1;
            }
            else if (increase.Contains(pointer))
            {
                next = component + 1;
            }
            else if (track.Contains(pointer))
            {
                next = (int)MathF.Round((pointer.X - track.Left) * 255f / Math.Max(1, track.Width - 1));
            }
        }
        next = Math.Clamp(next, 0, 255);
        if (next != component)
        {
            int shift = (2 - channel) * 8;
            uint edited = (color & ~(0xFFu << shift)) | ((uint)next << shift);
            chocoboPaletteColorDraft = ChocoboJourneyPalette.WithColor(ChocoboPaletteEditedRole, edited);
        }
    }

    private static int ChocoboRgbComponent(uint color, int channel) => (int)((color >> ((2 - channel) * 8)) & 0xFF);

    private string ChocoboPaletteText(string id, string label) => LocalizeAuthored(ChocoboPaletteTextPrefix + id, label);

    private string ChocoboPalettePresetLabel(ChocoboPalettePreset preset)
    {
        var (_, id, label) = ChocoboPalettePresets.First(entry => entry.Preset == preset);
        return ChocoboPaletteText(id, label);
    }

    private string ChocoboPaletteRoleLabel(int index)
    {
        var (_, id, label) = ChocoboPaletteRoles[index];
        return ChocoboPaletteText(id, label);
    }

    private void DrawChocoboJourneyPalette(Rectangle bounds)
    {
        if (uiCanvas is not { } canvas)
        {
            return;
        }
        ChocoboJourneyPaletteLayout layout = MeasureChocoboJourneyPalette(bounds);
        if (layout.RowHeight == 0)
        {
            return;
        }
        canvas.UseNativeFonts = NativeGameFonts;
        UiTheme theme = gameMenus?.CreateTheme() ?? uiTheme;
        float fontSize = Math.Min(theme.FontSize, layout.RowHeight * 0.77f);
        ChocoboPaletteSettings palette = ChocoboJourneyPalette;
        string title = chocoboJourneyOverlay switch
        {
            ChocoboJourneyOverlay.PaletteEditor => ChocoboPaletteText("custom", "Custom"),
            ChocoboJourneyOverlay.PalettePresets => ChocoboPaletteText("presets", "Presets"),
            ChocoboJourneyOverlay.PaletteColor => ChocoboPaletteRoleLabel(chocoboPaletteRoleIndex),
            _ => ChocoboPaletteText("title", "Palette")
        };
        theme.Panel(canvas, ChocoboPaletteRect(layout.Panel));
        DrawChocoboPaletteText(canvas, theme, title, fontSize, layout.Title);
        if (chocoboJourneyOverlay == ChocoboJourneyOverlay.PaletteColor)
        {
            DrawChocoboPaletteSwatch(canvas, theme, layout.Title, palette.GetColor(ChocoboPaletteEditedRole));
        }
        int rowCount = ChocoboPaletteRowCount;
        for (int index = 0; index < rowCount; index++)
        {
            Rectangle row = layout.Row(index);
            if (chocoboJourneySelection == index)
            {
                theme.Selection(canvas, ChocoboPaletteRect(row));
            }
            if (chocoboJourneyOverlay == ChocoboJourneyOverlay.PaletteColor && index < ChocoboPaletteChannels.Length)
            {
                DrawChocoboJourneyRgb(canvas, theme, layout, fontSize, index, palette.GetColor(ChocoboPaletteEditedRole));
                continue;
            }
            string label = ChocoboPaletteRowLabel(index, rowCount, palette);
            int padding = Math.Max(3, row.Height / 4);
            int reserved = padding;
            if (chocoboJourneyOverlay == ChocoboJourneyOverlay.PaletteEditor && index >= ChocoboPaletteFirstRoleRow && index < rowCount - 1)
            {
                uint color = palette.GetColor(ChocoboPaletteRoles[index - ChocoboPaletteFirstRoleRow].Role);
                DrawChocoboPaletteSwatch(canvas, theme, row, color);
                reserved += row.Height * 2;
            }
            Rectangle labelBounds = new(row.Left + padding, row.Top, Math.Max(0, row.Width - padding - reserved), row.Height);
            DrawChocoboPaletteText(canvas, theme, label, fontSize, labelBounds);
        }
        if (chocoboJourneyOverlay == ChocoboJourneyOverlay.PaletteColor)
        {
            bool controllerInput = keyboard.LastInputDevice == ControlDevice.Controller;
            string hint = FormatAuthored(ChocoboPaletteTextPrefix + "rgb.hint", "{0} / {1} ±1   ·   {2} / {3} ±16", keyboard.BindingPrompt(ControlAction.MoveLeft), keyboard.BindingPrompt(ControlAction.MoveRight), keyboard.BindingPrompt(controllerInput ? ControlAction.RotateLeft : ControlAction.UiPageUp), keyboard.BindingPrompt(controllerInput ? ControlAction.RotateRight : ControlAction.UiPageDown));
            DrawChocoboPaletteText(canvas, theme, hint, fontSize * .85f, layout.Row(rowCount));
        }
    }

    private string ChocoboPaletteRowLabel(int row, int rowCount, ChocoboPaletteSettings palette)
    {
        if (row == rowCount - 1)
        {
            return chocoboJourneyOverlay == ChocoboJourneyOverlay.PaletteColor ? LocalizeAuthored("common.cancel", "Cancel") : LocalizeAuthored("common.back", "Back");
        }
        switch (chocoboJourneyOverlay)
        {
            case ChocoboJourneyOverlay.PaletteMode:
                string mode = row == 0 ? ChocoboPaletteText("monochrome", "Black & White") : ChocoboPaletteText("custom", "Custom");
                return (palette.Custom ? row == 1 : row == 0) ? $"• {mode}" : mode;
            case ChocoboJourneyOverlay.PaletteEditor:
                return row switch
                {
                    0 => FormatAuthored(ChocoboPaletteTextPrefix + "cycle.value", "Day/night cycle · {0}", ChocoboJourneyOnOff(palette.DayNight)),
                    1 => FormatAuthored(ChocoboPaletteTextPrefix + "preset.value", "Preset · {0}", ChocoboPalettePresetLabel(palette.Preset)) + (palette.HasColorOverrides ? " *" : string.Empty),
                    _ => ChocoboPaletteRoleLabel(row - ChocoboPaletteFirstRoleRow)
                };
            case ChocoboJourneyOverlay.PalettePresets:
                var (preset, id, label) = ChocoboPalettePresets[row];
                string name = ChocoboPaletteText(id, label);
                return palette.Preset == preset && !palette.HasColorOverrides ? $"• {name}" : name;
            default:
                return LocalizeAuthored("common.apply", "Apply");
        }
    }

    private void DrawChocoboJourneyRgb(IUiCanvas canvas, UiTheme theme, ChocoboJourneyPaletteLayout layout, float fontSize, int channel, uint color)
    {
        var (decrease, track, increase, value) = layout.RgbControls(channel);
        Rectangle row = layout.Row(channel);
        var (id, label) = ChocoboPaletteChannels[channel];
        DrawChocoboPaletteText(canvas, theme, ChocoboPaletteText(id, label), fontSize, new(row.Left + 3, row.Top, decrease.Left - row.Left - 5, row.Height));
        DrawChocoboPaletteText(canvas, theme, "-", fontSize, decrease);
        DrawChocoboPaletteText(canvas, theme, "+", fontSize, increase);
        int component = ChocoboRgbComponent(color, channel);
        int trackHeight = Math.Max(3, row.Height / 3);
        UiRect slider = new(track.X, track.Y + (track.Height - trackHeight) / 2, track.Width, trackHeight);
        theme.NumericSlider(canvas, slider, component / 255f, true);
        DrawChocoboPaletteText(canvas, theme, component.ToString(CultureInfo.InvariantCulture), fontSize, value);
    }

    private static void DrawChocoboPaletteSwatch(IUiCanvas canvas, UiTheme theme, Rectangle row, uint rgb)
    {
        int height = row.Height * 3 / 5;
        int width = Math.Min(row.Width / 4, height * 2);
        UiRect sample = new(row.Right - width - row.Height / 4, row.Y + (row.Height - height) / 2, width, height);
        canvas.Fill(sample, theme.Foreground);
        canvas.Fill(sample.Inset(1), new UiColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }

    private static void DrawChocoboPaletteText(IUiCanvas canvas, UiTheme theme, string label, float fontSize, Rectangle bounds)
    {
        if (bounds.Width <= 0 || fontSize <= 0)
        {
            return;
        }
        float width = canvas.MeasureText(label, fontSize, float.MaxValue, theme.FontFamily).Width;
        if (width > bounds.Width)
        {
            fontSize *= bounds.Width / width;
        }
        canvas.Text(label, fontSize, ChocoboPaletteRect(bounds), theme.Foreground, theme.FontFamily, UiAlignment.Center, UiTextFlow.SingleLine);
    }

    private static UiRect ChocoboPaletteRect(Rectangle rectangle) => new(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);
}
