using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private const int ChocoboJourneyAudioDebugRow = 3;
    private static readonly (ChocoboAudioCue Cue, string Key, string Label)[] ChocoboAudioRows =
    [
        (ChocoboAudioCue.Travel, "travel", "Travel"),
        (ChocoboAudioCue.Battle, "battle", "Battle"),
        (ChocoboAudioCue.Victory, "victory", "Victory"),
        (ChocoboAudioCue.SceneJingle, "scene", "Encounter jingle (118)"),
        (ChocoboAudioCue.MogArrival, "arrival", "First Mog cue (119)"),
        (ChocoboAudioCue.MogScene, "mog", "Second Mog cue (120)")
    ];

    private (int Id, string Label)[] chocoboAudioTracks = [];
    private bool chocoboAudioMenuChanged;
    private ChocoboAudioSettings ChocoboAudioPreferences => uiPreferences.ChocoboAudio ?? new();
    private bool ChocoboClassicAudioAvailable => ChocoboInstrumentBank(chocoboJourneyResources) is not null;
    private int ChocoboAudioRowCount => ChocoboAudioPreferences.Preset == ChocoboAudioPreset.Custom ? ChocoboAudioRows.Length + 2 : 2;

    private string ChocoboAudioText(string key, string fallback) => LocalizeAuthored("chocobo.journey.audio." + key, fallback);

    private void OpenChocoboJourneyAudioMenu()
    {
        chocoboAudioTracks = chocoboJourneyInstalledAudio?.Tracks() ?? [];
        SetChocoboJourneyOverlay(ChocoboJourneyOverlay.Audio);
    }

    private ChocoboJourneyPaletteLayout MeasureChocoboJourneyAudioMenu(Rectangle bounds)
    {
        int inset = 10;
        int slots = ChocoboAudioRowCount + 1;
        int height = Math.Clamp((bounds.Height - 4 * inset) / slots, 0, 36);
        int width = Math.Clamp(bounds.Width - 2 * inset, 0, 650);
        int panelHeight = height * slots + 2 * inset;
        Rectangle panel = new(bounds.Center.X - width / 2, bounds.Center.Y - panelHeight / 2, width, panelHeight);
        return new(panel, Rectangle.Empty, height, inset);
    }

    private void UpdateChocoboJourneyAudioMenu(InputFrame input, Point pointer, bool click)
    {
        int count = ChocoboAudioRowCount;
        int direction = input.MenuVertical;
        if (direction == 0 && (keyboard.UiTabRequested || keyboard.UiReverseTabRequested))
        {
            direction = keyboard.UiReverseTabRequested ? -1 : 1;
        }
        if (direction != 0)
        {
            chocoboJourneySelection = (chocoboJourneySelection + Math.Sign(direction) + count) % count;
        }
        bool confirm = input.Confirm;
        if (click)
        {
            ChocoboJourneyPaletteLayout layout = MeasureChocoboJourneyAudioMenu(GraphicsDevice.Viewport.Bounds);
            for (int row = 0; row < count; row++)
            {
                if (layout.Row(row).Contains(pointer))
                {
                    chocoboJourneySelection = row;
                    confirm = true;
                    break;
                }
            }
        }
        if (input.Cancel || keyboard.GameMenuRequested || keyboard.PauseRequested || confirm && chocoboJourneySelection == count - 1)
        {
            SetChocoboJourneyOverlay(ChocoboJourneyOverlay.Debug);
            chocoboJourneySelection = ChocoboJourneyAudioDebugRow;
            return;
        }
        if (chocoboJourneySelection == count - 1)
        {
            return;
        }
        int change = input.MenuHorizontal != 0 ? Math.Sign(input.MenuHorizontal) : input.MenuPage != 0 ? Math.Sign(input.MenuPage) * 10 : confirm ? 1 : 0;
        if (change == 0)
        {
            return;
        }

        ChocoboAudioSettings settings = ChocoboAudioPreferences;
        if (chocoboJourneySelection == 0)
        {
            ChocoboAudioPreset shown = Enum.IsDefined(settings.Preset) ? settings.Preset : ChocoboAudioPreset.Automatic;
            int nextPreset = ((int)shown + Math.Sign(change) + 4) % 4;
            settings = settings with { Preset = (ChocoboAudioPreset)nextPreset };
        }
        else
        {
            ChocoboAudioCue cue = ChocoboAudioRows[chocoboJourneySelection - 1].Cue;
            int current = Array.FindIndex(chocoboAudioTracks, entry => entry.Id == settings.Track(cue)) + 1;
            int choices = chocoboAudioTracks.Length + 1;
            int next = ((current + change) % choices + choices) % choices;
            settings = settings.WithTrack(cue, next == 0 ? null : chocoboAudioTracks[next - 1].Id);
        }

        UiPreferences preferences = uiPreferences with { ChocoboAudio = settings };
        preferences.Save(UiPreferencesPath);
        uiPreferences = preferences;
        chocoboAudioMenuChanged = true;
    }

    private string ChocoboAudioRowLabel(int row)
    {
        ChocoboAudioSettings settings = ChocoboAudioPreferences;
        if (row == 0)
        {
            ChocoboAudioPreset effective = settings.EffectivePreset(ChocoboClassicAudioAvailable);
            string preset = effective switch
            {
                ChocoboAudioPreset.Classic => "Classic",
                ChocoboAudioPreset.Custom => ChocoboAudioText("custom", "Custom"),
                _ when settings.Preset == ChocoboAudioPreset.Classic => ChocoboAudioText("fallback", "Classic · Memoria fallback"),
                _ => "Memoria"
            };
            return FormatAuthored("chocobo.journey.audio.preset", "Preset · {0}", preset);
        }
        if (row == ChocoboAudioRowCount - 1)
        {
            return LocalizeAuthored("common.back", "Back");
        }
        var (cue, key, label) = ChocoboAudioRows[row - 1];
        string? track = Array.Find(chocoboAudioTracks, entry => entry.Id == settings.Track(cue)).Label;
        string source = track ?? ChocoboAudioText("default", "Default");
        return ChocoboAudioText(key, label) + " · " + source;
    }

    private void DrawChocoboJourneyAudioMenu(Rectangle bounds)
    {
        if (uiCanvas is not { } canvas)
        {
            return;
        }
        ChocoboJourneyPaletteLayout layout = MeasureChocoboJourneyAudioMenu(bounds);
        if (layout.RowHeight == 0)
        {
            return;
        }
        batch.Draw(pixel, bounds, Color.Black * 0.68f);
        canvas.UseNativeFonts = NativeGameFonts;
        UiTheme theme = gameMenus?.CreateTheme() ?? uiTheme;
        float fontSize = Math.Min(theme.FontSize, layout.RowHeight * 0.77f);
        theme.Panel(canvas, ChocoboPaletteRect(layout.Panel));
        DrawChocoboPaletteText(canvas, theme, ChocoboAudioText("title", "Audio"), fontSize, layout.Title);
        for (int row = 0; row < ChocoboAudioRowCount; row++)
        {
            Rectangle area = layout.Row(row);
            if (chocoboJourneySelection == row)
            {
                theme.Selection(canvas, ChocoboPaletteRect(area));
            }
            int inset = area.Height / 4;
            Rectangle label = new(area.Left + inset, area.Top, Math.Max(0, area.Width - 2 * inset), area.Height);
            DrawChocoboPaletteText(canvas, theme, ChocoboAudioRowLabel(row), fontSize, label);
        }
    }

    private void ApplyChocoboJourneyAudioMenu()
    {
        if (!chocoboAudioMenuChanged)
        {
            return;
        }
        chocoboAudioMenuChanged = false;
        if (chocoboJourneyAudio is { } previous)
        {
            chocoboJourneyAudio = CreateChocoboJourneyAudio(chocoboJourneyResources);
            previous.CopyPlaybackStateTo(chocoboJourneyAudio);
            previous.Dispose();
        }
    }
}
