using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private void DrawShop(ShopMenu menu, GameProgress progress, Rectangle bounds, float size, int margin, string confirm, string cancel)
    {
        ShopOffer[] offers = menu.Offers(resources.Party, progress);
        bool synthesis = menu.Synthesis(resources.Party);
        string title = synthesis ? "Synthesis" : menu.Selling ? "←  Sell  →" : "←  Buy  →";
        int row = (int)Math.Ceiling(size * 1.5f);
        Rectangle panel = bounds;
        panel.Inflate(-margin * 2, -margin * 2);
        if (panel.Width < 4 * margin || panel.Height < 5 * row)
        {
            return;
        }

        int height = margin * 2 + row;
        Rectangle header = new(panel.Left, panel.Top, panel.Width, height);
        Rectangle info = new(panel.Left, panel.Bottom - height * 2, panel.Width, height * 2);
        Rectangle list = new(panel.Left, header.Bottom, panel.Width, info.Top - header.Bottom);
        Panel(header, margin);
        Panel(list, margin);
        Panel(info, margin);
        int right = panel.Left + panel.Width * 3 / 4;
        int left = panel.Left + margin * 2;
        text.DrawLineClipped(batch, title, size, new Vector2(left, header.Top + margin), Accent, header);
        text.DrawLineClipped(batch, $"{progress.Gil:N0} Gil", size, new Vector2(right, header.Top + margin), Color.White, header);
        int count = Math.Max(1, (list.Height - margin * 2) / row);
        int first = Math.Clamp(menu.Cursor - count / 2, 0, Math.Max(0, offers.Length - count));
        Rectangle names = new(left, list.Top, right - left - margin, list.Height);
        for (int i = first; i < Math.Min(offers.Length, first + count); i++)
        {
            ShopOffer offer = offers[i];
            int y = list.Top + margin + (i - first) * row;
            Color color = offer.Limit(progress) == 0 ? Color.Gray : i == menu.Cursor ? Accent : Color.White;
            if (i == menu.Cursor)
            {
                general.Draw(batch, "cursor_hand_choice", new Rectangle(left - margin * 2, y, margin * 3, margin * 2));
            }
            text.DrawLineClipped(batch, ItemName(offer.Item), size, new Vector2(left + margin, y), color, names);
            text.DrawLineClipped(batch, $"{offer.Price:N0} Gil", size, new Vector2(right, y), color, list);
        }

        string summary = $"{cancel}  Close";
        if (offers.Length > 0)
        {
            ShopOffer offer = offers[menu.Cursor];
            string help = FieldMessages.PlainText(resources.ItemHelp[offer.Item]);
            string details = synthesis ? string.Join(" + ", offer.Ingredients.Select(id => $"{ItemName(id)} ×{progress.ItemCount(id)}")) : help;
            string owned = $"×{progress.ItemCount(offer.Item)}";
            if (menu.Quantity > 0)
            {
                summary = $"←  {menu.Quantity}  →     {menu.Quantity * offer.Price:N0} Gil     {confirm}  Confirm     {cancel}  Back";
            }
            else
            {
                summary = $"{owned}      {confirm}  Quantity      {cancel}  Close";
            }
            text.DrawLineClipped(batch, details, size * 0.9f, new Vector2(left, info.Top + margin), Color.White, info);
        }
        text.DrawLineClipped(batch, summary, size, new Vector2(left, info.Bottom - margin - row), Accent, info);
    }

    private string ItemName(int id) => FieldMessages.PlainText(resources.ItemNames[id]);
}
