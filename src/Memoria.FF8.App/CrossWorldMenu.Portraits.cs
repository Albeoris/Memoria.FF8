using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class CrossWorldMenu
{
    private List<(SessionGame Game, int Slot)>? portraitChoices;
    private int portraitCursor;
    private int PortraitColumns => portraitChoices!.Count > 12 ? 5 : 4;
    internal bool PortraitsReady => portraitChoices != null && portraitChoices.All(choice => LoadRoster(choice.Game).Loading.IsCompleted);

    private string VisitorName(CharacterAppearanceMapping mapping)
    {
        if (draft.Mappings.Contains(mapping) && draft.CharacterNameOverride(mapping.StoryGame, mapping.StoryCharacter) is string alias)
        {
            return alias;
        }
        return Names(mapping.AppearanceGame)[mapping.AppearanceCharacter];
    }

    private void ApplyPortraitChoice(MenuInput input)
    {
        int count = portraitChoices!.Count;
        switch (input)
        {
            case MenuInput.Cancel:
                portraitChoices = null;
                break;
            case MenuInput.Confirm:
                (SessionGame origin, int id) = portraitChoices[portraitCursor];
                ChooseRole(cursor - 3, origin, id);
                portraitChoices = null;
                break;
            case MenuInput.Left:
            case MenuInput.Right:
                portraitCursor = Wrap(portraitCursor + (input == MenuInput.Left ? -1 : 1), count);
                break;
            case MenuInput.Up:
            case MenuInput.Down:
                int columns = PortraitColumns;
                int column = portraitCursor % columns;
                int rows = (count - 1 - column) / columns + 1;
                portraitCursor = column + columns * Wrap(portraitCursor / columns + (input == MenuInput.Up ? -1 : 1), rows);
                break;
            case MenuInput.Tab:
            case MenuInput.PageUp:
            case MenuInput.PageDown:
                SessionGame[] origins = portraitChoices.Select(choice => choice.Game).Distinct().ToArray();
                int current = Array.IndexOf(origins, portraitChoices[portraitCursor].Game);
                SessionGame next = origins[Wrap(current + (input == MenuInput.PageUp ? -1 : 1), origins.Length)];
                portraitCursor = portraitChoices.FindIndex(choice => choice.Game == next);
                break;
        }
    }

    private Rectangle PortraitCard(Rectangle panel, int index)
    {
        int columns = PortraitColumns;
        int rows = Math.Max(3, (portraitChoices!.Count + columns - 1) / columns);
        int gap = Math.Max(2, panel.Height / 110);
        int width = (panel.Width - gap * (columns + 1)) / columns;
        int height = (panel.Height * 4 / 5 - gap * (rows + 1)) / rows;
        return new(panel.X + gap + (width + gap) * (index % columns), panel.Top + panel.Height / 10 + gap + (height + gap) * (index / columns), Math.Max(1, width), Math.Max(1, height));
    }

    private void ClickPortrait(Point point, Rectangle panel)
    {
        for (int i = 0; i < portraitChoices!.Count; i++)
        {
            if (PortraitCard(panel, i).Contains(point))
            {
                portraitCursor = i;
                ApplyPortraitChoice(MenuInput.Confirm);
                return;
            }
        }
    }

    private void DrawPortrait(SpriteBatch batch, SessionGame game, int slot, Rectangle area)
    {
        if (area.Width <= 0 || area.Height <= 0 || LoadRoster(game).Portrait(pixel.GraphicsDevice, slot) is not { } face)
        {
            return;
        }
        PixelBounds fit = ViewportLayout.Fit(face.Width, face.Height, area.Width, area.Height);
        batch.Draw(face, new Rectangle(area.X + fit.X, area.Y + fit.Y, fit.Width, fit.Height), Color.White);
    }

    private void DrawPortraitChoices(SpriteBatch batch, Rectangle panel, string family, float font, Color gold)
    {
        int role = cursor - 3;
        float row = RowHeight(panel);
        string title = $"{CrossWorldSession.Name(Host)}   ·   {Names(Host)[role]}";
        text.DrawLineClipped(batch, title, font * 1.25f, new(panel.X + row, panel.Y + row * 0.45f), gold, panel, family);
        for (int i = 0; i < portraitChoices!.Count; i++)
        {
            (SessionGame origin, int slot) = portraitChoices[i];
            Rectangle card = PortraitCard(panel, i);
            Color color = i == portraitCursor ? gold : Color.White;
            if (i == portraitCursor)
            {
                batch.Draw(pixel, card, gold);
                int inset = Math.Max(1, panel.Height / 350);
                card.Inflate(-inset, -inset);
            }
            batch.Draw(pixel, card, i == portraitCursor ? new Color(50, 79, 115) : new Color(31, 49, 74));
            int margin = Math.Max(1, card.Height / 18);
            float size = Math.Min(font, Math.Min(card.Height * 0.145f, card.Width * 0.12f));
            int labelY = card.Bottom - margin - (int)Math.Ceiling(size * 1.45f);
            int faceTop = card.Top + margin + (int)Math.Ceiling(size * 1.2f);
            DrawPortrait(batch, origin, slot, new(card.Left + margin, faceTop, card.Width - margin * 2, labelY - faceTop));
            CharacterAppearanceMapping? assigned = mappings.FirstOrDefault(mapping => mapping.StoryGame == Host && mapping.AppearanceGame == origin && mapping.AppearanceCharacter == slot);
            if (assigned != null)
            {
                int badge = Math.Max(1, card.Height / 4);
                DrawPortrait(batch, Host, assigned.StoryCharacter, new(card.Right - margin - badge, labelY - badge, badge, badge));
            }
            string caption = origin == Host ? Label("original", "Original") : CrossWorldSession.Name(origin);
            string name = assigned?.StoryCharacter == role ? VisitorName(assigned) : Names(origin)[slot];
            text.DrawLineClipped(batch, caption, size * 0.8f, new(card.Left + margin, card.Top + margin), Color.LightBlue, card, family);
            float scale = Math.Min(1, (card.Width - margin * 2) / Math.Max(1, SystemTextLayout.MeasureAdvance(name, size, family)));
            text.DrawLineClipped(batch, name, size * scale, new(card.Left + margin, labelY), color, card, family);
        }
        string help = notice ?? Label("controls", "↑ ↓ Select   ← → Change   Confirm to choose   Cancel to return");
        text.DrawWrappedClipped(batch, help, font * 0.84f, new(panel.Left + row, panel.Bottom - row * 1.55f), panel.Width - row * 2, Color.LightBlue, panel, family);
    }
}
