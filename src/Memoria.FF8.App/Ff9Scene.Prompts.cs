using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private UnitySpriteSheet? icons;

    private void DrawPrompts(Ff9Session session, KeyboardInput keyboard, Rectangle bounds, int margin, float size)
    {
        if (session.ActiveTimeEventVisible)
        {
            DrawEventPrompt(session, keyboard, bounds, margin, size);
        }
        if (session.CurrentPrompt() is not { } prompt)
        {
            return;
        }
        var anchor = session.World != null ? world.PromptAnchor : field.PromptAnchor(session, bounds.Width, bounds.Height);
        if (anchor is not { } point || point.X < 0 || point.X >= bounds.Width || point.Y >= bounds.Height)
        {
            return;
        }

        int height = margin * 4;
        int x = bounds.Left + (int)MathF.Round(point.X);
        int y = Math.Max(bounds.Top + margin, bounds.Top + (int)MathF.Round(point.Y) - height - margin);
        switch (prompt)
        {
            case InteractionPrompt.Question:
                Balloon(general, "balloon_question", x);
                break;
            case InteractionPrompt.Here:
                Balloon(general, "cursor_hand_here", x);
                break;
            case InteractionPrompt.Beach:
                Balloon(IconSheet(), "balloon_beach", x);
                break;
            case InteractionPrompt.BeachAction:
            case InteractionPrompt.Cards:
                Balloon(general, "balloon_exclamation", x - height / 2);
                if (prompt == InteractionPrompt.Cards)
                {
                    Balloon(general, "balloon_card", x + height / 2);
                }
                else
                {
                    Balloon(IconSheet(), "balloon_beach", x + height / 2);
                }
                break;
            default:
                Balloon(general, "balloon_exclamation", x);
                break;
        }

        void Balloon(UnitySpriteSheet sheet, string sprite, int center)
        {
            int width = sheet.WidthForHeight(sprite, height);
            sheet.Draw(batch, sprite, new Rectangle(center - width / 2, y, width, height));
        }
    }

    private UnitySpriteSheet IconSheet()
    {
        return icons ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("Icon Atlas"));
    }

    private void DrawEventPrompt(Ff9Session session, KeyboardInput keyboard, Rectangle bounds, int margin, float size)
    {
        bool forced = (session.State.ActiveTimeEventIcon & 3) == 2;
        string language = resources.Language switch
        {
            "ES" => "es",
            "IT" => "it",
            _ => "us_uk_jp_fr_gr"
        };
        string sprite = $"ate_{(forced ? "forced" : "selective")}_text01_{language}";
        int height = Math.Max(1, margin * 2);
        int width = general.WidthForHeight(sprite, height);
        Rectangle banner = new(bounds.Left + margin * 2, bounds.Bottom - margin * 2 - height, width, height);
        general.Draw(batch, sprite, banner);
        if (!forced)
        {
            string key = keyboard.BindingHint(ControlAction.Select);
            Vector2 origin = new(banner.Left, banner.Top - size * 1.4f);
            text.DrawLine(batch, key, size, origin + new Vector2(1), Color.Black);
            text.DrawLine(batch, key, size, origin, Color.White);
        }
    }
}
