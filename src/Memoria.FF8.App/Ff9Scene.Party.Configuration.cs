using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Point2 = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private void DrawPartyConfiguration(HudViewport view, PartyMenu menu, Ff9Session session, KeyboardInput keyboard)
    {
        PartyWidget root = resources.PartyHud("Config Container");
        DrawPartyTitle(view, root);
        PartyWidget list = root["Config List"];
        PartyWidget frame = list["Caption Background"];
        DrawPartyFrame(view, frame);
        IReadOnlyList<PartyWidget> templates = list["SubPanel"]["Table"].Children;
        ReadOnlySpan<PartySetting> settings = PartyMenu.ConfigurationRows;
        PartySettings values = session.Configuration.Settings;
        HudBox area = frame["Body"].Sprite.Bounds;
        float height = templates[0]["Config Label"]["Thin Background"]["Border"].Sprite.Bounds.Size.Y;
        int rows = (int)MathF.Round(area.Size.Y / height);
        int first = Math.Clamp(menu.Cursor - rows / 2, 0, Math.Max(0, settings.Length - rows));
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        for (int i = first; i < Math.Min(settings.Length, first + rows); i++)
        {
            PartySetting setting = settings[i];
            PartyWidget row = setting switch
            {
                PartySetting.Sound => templates[0],
                PartySetting.SoundEffect => templates[1],
                PartySetting.Controller => templates[2],
                PartySetting.Cursor => templates[3],
                PartySetting.Movement => templates[7],
                PartySetting.FieldMessage => templates[8],
                PartySetting.BattleSpeed => templates[9],
                PartySetting.Vibration => templates[12],
                _ => throw new ArgumentOutOfRangeException(nameof(setting))
            };
            Point2 offset = new(0, templates[0].Origin.Y - row.Origin.Y - (i - first) * height);
            PartyWidget label = row["Config Label"];
            DrawPartyBorder(view, label["Thin Background"]["Border"], offset);
            if (i == menu.Cursor)
            {
                DrawPartyHighlight(view, label, true, offset);
            }
            DrawPartyLabel(view, label["Config Text"], labels[setting.ToString()], offset: offset);
            if (setting is PartySetting.BattleSpeed or PartySetting.FieldMessage)
            {
                float fraction = setting == PartySetting.BattleSpeed ? values.BattleSpeedPosition : values.FieldMessageSpeed / (float)DialogPage.MaximumMessageSpeed;
                DrawSpeedSlider(view, row["Config Path"], fraction, offset);
                continue;
            }
            bool second = setting switch
            {
                PartySetting.Sound => !values.Music,
                PartySetting.SoundEffect => !values.Effects,
                PartySetting.Controller => menu.Subcommand == 1,
                PartySetting.Cursor => values.CursorMemory,
                PartySetting.Movement => values.Run,
                PartySetting.Vibration => !values.Vibration,
                _ => throw new ArgumentOutOfRangeException(nameof(setting))
            };
            for (int j = 0; j < 2; j++)
            {
                PartyWidget choice = row[j == 0 ? "Choice 1" : "Choice 2"];
                DrawPartyBorder(view, choice["Thin Background"]["Border"], offset);
                bool selected = (j == 1) == second;
                if (selected)
                {
                    DrawPartyHighlight(view, choice, false, offset);
                }
                string? value = setting == PartySetting.Controller ? labels[j == 0 ? "Keyboard" : "Joystick"] : null;
                DrawPartyLabel(view, choice["Name"], value, selected ? Color.White : Color.Gray, offset);
            }
        }
        if (first > 0)
        {
            DrawBarLayer(view, list["Scroll Button"]["Up"]);
        }
        if (first + rows < settings.Length)
        {
            DrawBarLayer(view, list["Scroll Button"]["Down"]);
        }

        PartyWidget help = root["Booster List"]["Caption Background"];
        DrawPartyFrame(view, help, false);
        HudBox description = help["Body"].Sprite.Bounds;
        PartySetting active = settings[menu.Cursor];
        string instruction = active switch
        {
            PartySetting.Controller => $"[DBTN=LEFT] [DBTN=RIGHT]   {labels["Keyboard"]} / {labels["Joystick"]}      [DBTN=CIRCLE]   {labels["Custom"]}",
            // Some PC languages use the opposite physical face button for the logical cancel action.
            PartySetting.Movement => labels["MovementHelpPC"].Replace("[CBTN=CIRCLE]", "[CBTN=CROSS]", StringComparison.Ordinal),
            _ => labels[$"{active}HelpPC"]
        };
        DrawPartyMessage(view, session.Progress, keyboard, description with { Size = description.Size - new Point2(64, 32) }, 34, $"[CENT]{instruction}", reflow: true);
        DrawPartyControls(view, root, keyboard, session.Progress);
    }

    private void DrawSpeedSlider(HudViewport view, PartyWidget path, float fraction, Point2 offset)
    {
        DrawPartyBorder(view, path["Thin Background"]["Border"], offset);
        DrawPartyLabel(view, path["Min Text"], offset: offset);
        DrawPartyLabel(view, path["Max Text"], offset: offset);
        PartyWidget bar = path["Config Bar"];
        HudSprite fill = bar["Foreground"].Sprite;
        HudSprite thumb = bar["Thumb"].Sprite;
        general.Draw(batch, bar.Sprite.Sprite, view.Area(bar.Sprite.Bounds, offset));
        general.Draw(batch, fill.Sprite, view.Area(fill.Bounds, offset), fraction);
        float travel = thumb.Bounds.Center.X - fill.Bounds.Center.X;
        general.Draw(batch, thumb.Sprite, view.Area(thumb.Bounds, offset + new Point2((fraction - 1) * 2 * travel, 0)));
    }
}
