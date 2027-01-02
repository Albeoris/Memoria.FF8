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
        if (menu.TutorialOpen || combatTutorialScale > 0)
        {
            DrawConfigTutorial(view, menu, session.Progress, keyboard);
            return;
        }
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
        int first = Math.Clamp(menu.ConfigurationIndex - rows / 2, 0, Math.Max(0, settings.Length - rows));
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        for (int i = first; i < Math.Min(settings.Length, first + rows); i++)
        {
            PartySetting setting = settings[i];
            PartyWidget row = templates[i];
            Point2 offset = new(0, templates[0].Origin.Y - row.Origin.Y - (i - first) * height);
            PartyWidget label = row.Find("Config Label") ?? row;
            DrawPartyBorder(view, label["Thin Background"]["Border"], offset);
            if (setting == menu.Setting && menu.Booster == null)
            {
                DrawPartyHighlight(view, label, !menu.Confirming, offset);
            }
            DrawPartyLabel(view, label["Config Text"], setting == PartySetting.Controller ? labels["Controller"] : null, offset: offset);
            if (label == row)
            {
                continue;
            }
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
                PartySetting.Atb => !values.ActiveTime,
                PartySetting.BattleCamera => values.FixedCamera,
                PartySetting.SkipBattleCamera => !values.SkipBattleCamera,
                PartySetting.HereIcon => values.HideHereIcon,
                PartySetting.WindowColor => values.BlueWindows,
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

        PartyWidget boosters = root["Booster List"];
        DrawPartyFrame(view, boosters["Caption Background"]);
        for (int i = 0; i < 3; i++)
        {
            PartyWidget choice = boosters[$"Choice {i + 1}"];
            DrawPartyBorder(view, choice["Thin Background"]["Border"]);
            if (menu.Booster == (PartyBooster)i)
            {
                DrawPartyHighlight(view, choice, !menu.Confirming);
            }
            DrawPartyLabel(view, choice["Name"], color: i == 0 && session.Progress.MasterAbilities ? Color.LightGreen : Color.White);
        }
        DrawPartyLabel(view, boosters["Description"]);
        string instruction = menu.Booster switch
        {
            PartyBooster.MasterAbilities => labels["BoosterMasterHelp"],
            PartyBooster.MaxLevel => labels["BoosterLvHelp"],
            PartyBooster.MaxGil => labels["BoosterGilHelp"],
            _ => ConfigHelp(menu.Setting, labels)
        };
        PartyWidget controls = root["Control Panel"]["Caption Background"];
        DrawPartyFrame(view, controls);
        HudBox description = controls["Body"].Sprite.Bounds;
        DrawPartyMessage(view, session.Progress, keyboard, description with { Size = description.Size - new Point2(64, 12) }, 32, CenterConfigText(instruction), reflow: true);
        if (menu.Confirming)
        {
            DrawConfigWarning(view, root["Warning Dialog"], menu, session.Progress, keyboard);
        }
    }

    private static string CenterConfigText(string message)
    {
        return "[CENT]" + message.Replace("[CENT]", "", StringComparison.Ordinal).Replace("\\n", "\n", StringComparison.Ordinal).Replace("\n", "\n[CENT]", StringComparison.Ordinal);
    }

    private static string ConfigHelp(PartySetting active, IReadOnlyDictionary<string, string> labels)
    {
        // The PC translations disagree about which physical face button confirms an action.
        string ConfirmHelp(string key) => labels[key].Replace("[CBTN=CROSS]", "[CBTN=CIRCLE]", StringComparison.Ordinal);

        return active switch
        {
            PartySetting.Controller => $"[DBTN=LEFT] [DBTN=RIGHT]   {labels["Keyboard"]} / {labels["Joystick"]}      [DBTN=CIRCLE]   {labels["Custom"]}",
            PartySetting.ControlTutorial => ConfirmHelp("ShowBasicTutorialHelpPC"),
            PartySetting.CombatTutorial => ConfirmHelp("ShowBattleTutorialHelpPC"),
            PartySetting.Title => ConfirmHelp("ToTitleHelpPC"),
            PartySetting.QuitGame => ConfirmHelp("QuitGameHelpPC"),
            PartySetting.Movement => labels["MovementHelpPC"].Replace("[CBTN=CIRCLE]", "[CBTN=CROSS]", StringComparison.Ordinal),
            _ => labels[$"{active}HelpPC"]
        };
    }

    private void DrawConfigWarning(HudViewport view, PartyWidget dialog, PartyMenu menu, GameProgress progress, KeyboardInput keyboard)
    {
        DrawPartyFrame(view, dialog["Frame Background"]);
        PartyWidget panel = dialog["Text Panel"];
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        string question = menu.Booster switch
        {
            PartyBooster.MasterAbilities => labels["BoosterWarningMaster"],
            PartyBooster.MaxLevel => labels["BoosterWarningLvMax"],
            PartyBooster.MaxGil => labels["BoosterWarningGilMax"],
            _ => labels[menu.Setting == PartySetting.Title ? "QuitTheGame" : "QuitMessage"]
        };
        DrawPartyMessage(view, progress, keyboard, panel["Label 1"].Label.Bounds, 36, CenterConfigText(question), reflow: true);
        DrawHudLabel(view, panel["Label 2"].Label with { Alignment = 0 }, default, labels[menu.Booster.HasValue ? "BoosterConfigWarning" : "QuitMessageRed"], Color.Salmon);
        DrawConfigChoice(view, panel["Yes"].Label, menu.AcceptWarning);
        DrawConfigChoice(view, panel["No"].Label, !menu.AcceptWarning);
    }

    private void DrawConfigChoice(HudViewport view, HudLabel label, bool selected)
    {
        string value = label.Caption ?? string.Empty;
        Point2 offset = new(-label.Bounds.Center.X, 0);
        DrawHudLabel(view, label with { Alignment = 0 }, offset, value);
        if (selected)
        {
            Rectangle area = view.Area(label.Bounds, offset);
            float width = SystemTextLayout.MeasureAdvance(value, label.FontSize * view.Scale, text.FontFamily);
            area.X += Math.Max(0, (int)((area.Width - width) / 2 - 24 * view.Scale));
            DrawPartyPointer(view, area);
        }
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
