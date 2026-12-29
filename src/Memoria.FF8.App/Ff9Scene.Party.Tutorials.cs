using System.Collections.ObjectModel;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private readonly Dictionary<int, DialogPage> controlTutorials = [];
    private float combatTutorialScale;

    private void UpdateCombatTutorial(PartyMenu? menu, TimeSpan elapsed)
    {
        if (menu is not { Page: PartyPage.Config, Setting: PartySetting.CombatTutorial })
        {
            combatTutorialScale = 0;
            return;
        }
        if (menu != displayedMenu || elapsed == TimeSpan.Zero)
        {
            combatTutorialScale = menu.TutorialOpen ? 1 : 0;
            return;
        }
        const float duration = 0.16f;
        float step = (float)elapsed.TotalSeconds / duration;
        combatTutorialScale = Math.Clamp(combatTutorialScale + (menu.TutorialOpen ? step : -step), 0, 1);
    }

    private void DrawConfigTutorial(HudViewport view, PartyMenu menu, GameProgress progress, KeyboardInput keyboard)
    {
        if (menu.Setting == PartySetting.ControlTutorial)
        {
            DrawControlTutorial(view, menu.TutorialPage, progress, keyboard);
        }
        else
        {
            DrawCombatTutorial(view, progress, keyboard);
        }
    }

    private void DrawControlTutorial(HudViewport view, int index, GameProgress progress, KeyboardInput keyboard)
    {
        if (!controlTutorials.TryGetValue(index, out DialogPage? page))
        {
            string source = resources.InterfaceText[$"PCBasicControlTutorial{index}"].Replace("\\n", "\n", StringComparison.Ordinal);
            page = DialogPage.Parse(source).Single();
            controlTutorials.Add(index, page);
        }

        IReadOnlyList<MessagePart> parts = progress.MessageParts(resources, null, page.Source, ReadOnlyDictionary<int, int>.Empty, assignedButton: (code, joystick) => TutorialButton(resources, keyboard, code, joystick));
        int margin = Math.Max(1, (int)MathF.Round(28 * view.Scale));
        int width = Math.Max(1, view.Bounds.Width - 2 * margin);
        int height = Math.Max(1, view.Bounds.Height - 2 * margin);
        float size = Math.Max(1, 8 * view.Scale * 1080 / 224);
        Ff9MessageLayout layout = MeasureMessage(parts, null, width, size, page);
        if (layout.Height > height)
        {
            size *= height / layout.Height;
            layout = MeasureMessage(parts, null, width, size, page);
        }
        width = Math.Min(width, (int)MathF.Ceiling(layout.Width));
        height = Math.Min(height, (int)MathF.Ceiling(layout.Height));
        Rectangle content = new(view.Bounds.Center.X - width / 2, view.Bounds.Center.Y - height / 2, width, height);
        Rectangle frame = content;
        frame.Inflate(margin, margin);
        DrawDialogFrame(frame, true);
        PaintMessage(layout, content, size);
    }

    internal static MessagePart TutorialButton(Ff9Resources resources, KeyboardInput keyboard, string code, bool joystick)
    {
        // The pad page names physical face buttons. Keyboard tags use the logical action names in every locale.
        if (joystick && resources.Language != "JP")
        {
            code = code switch
            {
                "CROSS" => "CIRCLE",
                "CIRCLE" => "CROSS",
                _ => code
            };
        }
        ControlAction action = ButtonAction(code) ?? throw new InvalidDataException($"Unknown tutorial button '{code}'.");
        ControlDevice device = joystick ? ControlDevice.Controller : ControlDevice.Keyboard;
        IReadOnlyList<InputChord> bindings = keyboard.Profile.GetBindings(action, device);
        if (bindings.Count == 0)
        {
            bindings = ControlsProfile.GetPermanentBindings(action, device);
        }
        if (bindings.Count == 0)
        {
            return new MessagePart(MessagePartKind.Button, "Unbound");
        }
        InputChord primary = bindings[0];
        if (primary.Buttons is [var button] && JoystickKey(button) is { } key)
        {
            return new MessagePart(MessagePartKind.ButtonSprite, resources.Catalog.JoystickIcons[key]);
        }
        return new MessagePart(MessagePartKind.Button, primary.FormatDisplayName(keyboard.ControllerPresentation));
    }

    private static string? JoystickKey(Buttons button) => button switch
    {
        Buttons.A => "JoystickButton0",
        Buttons.B => "JoystickButton1",
        Buttons.X => "JoystickButton2",
        Buttons.Y => "JoystickButton3",
        Buttons.LeftShoulder => "JoystickButton4",
        Buttons.RightShoulder => "JoystickButton5",
        Buttons.Start => "JoystickButton6",
        Buttons.Back => "JoystickButton7",
        Buttons.LeftTrigger => "LeftTrigger",
        Buttons.RightTrigger => "RightTrigger",
        Buttons.DPadUp => "Up",
        Buttons.DPadDown => "Down",
        Buttons.DPadLeft => "Left",
        Buttons.DPadRight => "Right",
        _ => null
    };

    private void DrawCombatTutorial(HudViewport view, GameProgress progress, KeyboardInput keyboard)
    {
        PartyWidget panel = resources.PartyHud("Tutorial Container")["Panel"];
        PartyWidget header = panel["Header"];
        DrawPartyFrame(view, header["Frame Background"]);
        DrawPartyLabel(view, header["Header Label"]);
        PartyWidget content = panel["Content Panel"];
        if (combatTutorialScale < 1)
        {
            // Only the content scales about its local origin. The header stays stationary.
            Vector2 pivot = view.Area(content.Bounds).Center.ToVector2();
            Vector2 center = Vector2.Lerp(pivot, view.Bounds.Center.ToVector2(), combatTutorialScale);
            int width = Math.Max(1, (int)MathF.Round(view.Bounds.Width * combatTutorialScale));
            int height = Math.Max(1, (int)MathF.Round(view.Bounds.Height * combatTutorialScale));
            view = new HudViewport(new Rectangle((int)MathF.Round(center.X) - width / 2, (int)MathF.Round(center.Y) - height / 2, width, height));
        }
        DrawPartyFrame(view, content["Frame Background"]);
        string suffix = resources.Language == "JP" ? "_jp" : "";
        DrawExample(content["Image1"], "tutorial_pc_01" + suffix, "TutorialLeftParagraphPC", "ATB", null);
        DrawExample(content["Image2"], "tutorial_pc_02" + suffix, "TutorialRightParagraphPC", "TapOnCharacter", resources.InterfaceText["TutorialTapOnCharacterIconPC"]);
        PartyWidget ok = content["OK Button"];
        DrawPartyFrame(view, ok["Thin Background"]);
        DrawPartyHighlight(view, ok, true);
        DrawPartyLabel(view, ok["Label"]);

        void DrawExample(PartyWidget image, string artwork, string key, string caption, string? captionSprite)
        {
            PartyWidget dialog = image["Dialog"];
            DrawSprite(image, artwork);
            DrawSprite(dialog);
            DrawSprite(dialog[caption], captionSprite);
            DrawSprite(image["Pointer"]);
            HudLabel label = image["Label"].Label;
            DrawPartyMessage(view, progress, keyboard, label.Bounds, label.FontSize, $"[CENT]{resources.InterfaceText[key]}");
        }

        void DrawSprite(PartyWidget widget, string? name = null)
        {
            tutorialIcons ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("TutorialUI Atlas"));
            HudSprite sprite = widget.Sprite;
            tutorialIcons.DrawPadded(batch, name ?? sprite.Sprite, view.Area(sprite.Bounds));
        }
    }
}
