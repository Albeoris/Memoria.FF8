using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Point2 = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private void DrawShop(ShopMenu menu, GameProgress progress, KeyboardInput keyboard, Rectangle bounds, string confirm, string cancel)
    {
        HudViewport view = new(bounds);
        PartyWidget root = resources.PartyHud("Shop Container");
        ShopHud hud = resources.ShopHud;
        ShopOffer[] offers = menu.Offers(resources.Party, progress);
        bool synthesis = menu.Synthesis(resources.Party);
        bool choosing = menu.Quantity > 0;
        int cursor = menu.ChoosingMode ? -1 : menu.Cursor;
        IReadOnlyDictionary<string, string> labels = resources.InterfaceText;
        string title = labels[synthesis ? "SynthesisShop" : resources.Party.Shops[menu.Shop].All(id => (resources.Party.Items[id].Type & 0xF0) != 0) ? "WeaponShop" : "ItemShop"];
        string prompt = choosing
            ? synthesis ? "MixQtyHelp" : menu.Selling ? "SellQtyHelp" : "BuyQtyHelp"
            : synthesis ? "SynthHelp" : menu.Selling ? "SellHelp" : "BuyHelp";
        DrawShopPanel(view, hud.Title);
        DrawHudLabel(view, hud.Mode, default, title, Accent);
        DrawShopPanel(view, hud.Help);
        DrawHudLabel(view, hud.Prompt, default, labels[prompt], Color.White);

        if (menu.Selling)
        {
            DrawPartyCells(view, root["Sell Shop Container"]["Sell Item List"], offers.Length, cursor, !choosing, (cell, index, offset) =>
            {
                PartyWidget content = cell["Content"];
                int id = offers[index].Item;
                int count = progress.ItemCount(id);
                Color color = count == 0 ? Color.Gray : Color.White;
                DrawItemIcon(id, view.Area(content["Icon"].Sprite.Bounds, offset));
                DrawPartyLabel(view, content["Name"], ItemName(id), color, offset);
                DrawPartyLabel(view, content["Amount"], count.ToString(), color, offset);
            });
        }
        else if (menu.DisplaysEquipment(resources.Party))
        {
            DrawEquipmentShop(view, root["Weapon/Systhesis Shop Container"], offers, cursor, progress, choosing);
        }
        else
        {
            DrawShopList(view, hud.List, cursor, offers, progress);
            DrawShopPanel(view, hud.Info);
            DrawShopValue(view, hud.Funds, $"{progress.Gil} G");
            if ((uint)cursor < offers.Length)
            {
                DrawShopDetails(view, hud, offers[cursor], progress);
            }
        }
        DrawShopPanel(view, hud.Controls);
        PartyWidget controls = root["Control Panel"][synthesis ? "Synthesis Control Panel" : "Non Synthesis Control Panel"];
        if (choosing)
        {
            DrawShopDialog(view, hud.Dialog, offers[cursor], menu.Quantity, confirm, cancel);
            if (menu.Selling)
            {
                PartyWidget info = root["Confirm Dialog Panel"]["Info Dialog"];
                DrawPartyFrame(view, info["Frame Background"]);
                DrawShopInventory(view, info, progress, offers[cursor]);
            }
            DrawHudLabel(view, hud.Mode with { Bounds = hud.Controls.Body.Bounds }, default, $"{labels["Quantity"]}    ← −1    → +1      ↓ −10    ↑ +10", Accent);
            return;
        }

        if (!synthesis)
        {
            foreach (string name in new[] { "Buy Button", "Sell Button" })
            {
                PartyWidget button = controls[name];
                DrawPartyBorder(view, button["Thin Background"]["Border"]);
                if (menu.Selling == (name == "Sell Button"))
                {
                    DrawPartyHighlight(view, button, menu.ChoosingMode);
                }
                DrawPartyLabel(view, button["Label"]);
            }
        }
        HudLabel help = controls["Help Descption"].Label;
        DrawPartyMessage(view, progress, keyboard, controls["Back Button"]["Highlight"].Sprite.Bounds, help.FontSize, $"[CENT][DBTN=CROSS]  {labels["Cancel"]}");
        DrawPartyMessage(view, progress, keyboard, help.Bounds, help.FontSize, help.Caption!);
        if (menu.HelpVisible)
        {
            string message = (uint)cursor < offers.Length ? resources.ItemHelp[offers[cursor].Item] : labels[menu.Selling ? "SellShopHelp" : "BuyShopHelp"];
            DrawPartyHelp(view, progress, keyboard, message, Point2.Zero, 1050);
        }
    }

    private void DrawEquipmentShop(HudViewport view, PartyWidget shop, ShopOffer[] offers, int cursor, GameProgress progress, bool choosing)
    {
        DrawPartyCells(view, shop["Shop Item List"], offers.Length, cursor, !choosing, (cell, index, offset) =>
        {
            ShopOffer offer = offers[index];
            Color color = offer.Limit(progress) == 0 ? Color.Gray : Color.White;
            DrawItemIcon(offer.Item, view.Area(cell["Icon"].Sprite.Bounds, offset));
            DrawPartyLabel(view, cell["Name"], ItemName(offer.Item), color, offset);
            DrawPartyLabel(view, cell["Price"], offer.Price.ToString(), color, offset);
        });
        PartyWidget info = shop["Info Panel"];
        PartyWidget stats = shop["Stat Change Panel"];
        DrawPartyFrame(view, info["Caption Background"]);
        DrawPartyFrame(view, stats["Caption Background"], false);
        if ((uint)cursor >= offers.Length)
        {
            DrawShopNumber(view, info["Gil Panel"], $"{progress.Gil} G");
            return;
        }
        ShopOffer selected = offers[cursor];
        DrawShopInventory(view, info, progress, selected);
        if (selected.Ingredients.Length != 0)
        {
            PartyWidget synthesis = info["Synthesis Info Panel"];
            DrawPartyBorder(view, synthesis["Spliter"]);
            PartyWidget required = synthesis["Required Item Panel"];
            DrawPartyLabel(view, required["Label"]);
            int index = 0;
            foreach (PartyWidget row in required.Children)
            {
                if (row.Name != "Item Panel" || index >= selected.Ingredients.Length)
                {
                    continue;
                }
                int ingredient = selected.Ingredients[index];
                DrawItemIcon(ingredient, view.Area(row["Icon"].Sprite.Bounds));
                DrawPartyLabel(view, row["Name"], ItemName(ingredient), selected.IngredientCapacity(progress, index) > 0 ? Color.White : Color.Gray);
                index++;
            }
            if (index != selected.Ingredients.Length)
            {
                throw new InvalidDataException("The synthesis panel has too few ingredient rows.");
            }
        }
        int slot = selected.EquipmentSlot(resources.Party);
        if (slot < 0)
        {
            return;
        }
        DrawPartyLabel(view, stats["Caption Background"]["Panel"]["Caption"], resources.InterfaceText[slot == 0 ? "AttackCaption" : "DefenseCaption"]);
        foreach ((PartyMember member, PartyWidget cell) in progress.Party.Members.Where(member => member.Available).Zip(stats["Content"].Children))
        {
            var change = selected.Compare(resources.Party, member);
            DrawPartyAvatar(member, view.Area(cell["Avatar"].Sprite.Bounds), change.HasValue ? 1f : 0.4f);
            if (change is not { } values)
            {
                continue;
            }
            if (values.Before != values.After)
            {
                general.Draw(batch, values.After > values.Before ? "shop_icon_parameter_up" : "shop_icon_parameter_down", view.Area(cell["Changed Icon"].Sprite.Bounds));
            }
            IconSheet().Draw(batch, $"shop_icon_part_{slot}", view.Area(cell["Stat Type"].Sprite.Bounds));
            DrawPartyLabel(view, cell["Stat"], slot == 4 ? "???" : values.After.ToString());
        }
    }

    private void DrawShopInventory(HudViewport view, PartyWidget info, GameProgress progress, ShopOffer offer)
    {
        DrawShopNumber(view, info["Gil Panel"], $"{progress.Gil} G");
        DrawShopNumber(view, info["Item in Stock Panel"], progress.ItemCount(offer.Item).ToString());
        if (offer.EquipmentSlot(resources.Party) >= 0)
        {
            DrawShopNumber(view, info["Equipped Panel"], offer.EquippedCount(progress.Party).ToString());
        }
    }

    private void DrawShopNumber(HudViewport view, PartyWidget row, string value)
    {
        DrawPartyLabel(view, row["Label"]);
        DrawPartyLabel(view, row["Value"], value, Color.White);
    }

    private void DrawShopPanel(HudViewport view, ShopPanel panel)
    {
        windows.DrawTiled(batch, panel.Body.Sprite, view.Area(panel.Body.Bounds), view.Scale);
        windows.DrawSliced(batch, panel.Border.Sprite, view.Area(panel.Border.Bounds), view.Scale);
        if (panel.Header is { } header)
        {
            general.DrawSliced(batch, header.Sprite, view.Area(header.Bounds), view.Scale);
        }
        foreach (HudLabel caption in panel.Captions)
        {
            DrawHudLabel(view, caption, default, caption.Caption!);
        }
    }

    private void DrawShopList(HudViewport view, ShopList list, int cursor, ShopOffer[] offers, GameProgress progress)
    {
        DrawShopPanel(view, list.Panel);
        HudBox body = list.Panel.Body.Bounds;
        int rows = (int)(body.Size.Y / list.RowHeight);
        int first = Math.Clamp(cursor - rows / 2, 0, Math.Max(0, offers.Length - rows));
        for (int i = first; i < Math.Min(offers.Length, first + rows); i++)
        {
            ShopOffer offer = offers[i];
            Point2 origin = body.Center + new Point2(0, body.Size.Y / 2 - (i - first + 0.5f) * list.RowHeight);
            Rectangle row = view.Area(list.Highlight.Bounds, origin);
            Rectangle icon = view.Area(list.Icon.Bounds, origin);
            if (i == cursor)
            {
                windows.Draw(batch, list.Highlight.Sprite, row);
                DrawBattleHand(new Rectangle((row.Left + icon.Left) / 2, icon.Y, 0, icon.Height));
            }
            windows.DrawSliced(batch, list.Border.Sprite, view.Area(list.Border.Bounds, origin), view.Scale);
            DrawItemIcon(offer.Item, icon);
            Color color = offer.Limit(progress) == 0 ? Color.Gray : i == cursor ? Accent : Color.White;
            DrawHudLabel(view, list.Name, origin, ItemName(offer.Item), color);
            DrawHudLabel(view, list.Price, origin, offer.Price.ToString(), color);
        }
        if (first > 0)
        {
            general.Draw(batch, list.Up.Sprite, view.Area(list.Up.Bounds));
        }
        if (first + rows < offers.Length)
        {
            general.Draw(batch, list.Down.Sprite, view.Area(list.Down.Bounds));
        }
    }

    private void DrawShopValue(HudViewport view, ShopValue row, string value)
    {
        DrawHudLabel(view, row.Label, default, row.Label.Caption!);
        DrawHudLabel(view, row.Value, default, value, Color.White);
    }

    private void DrawShopDetails(HudViewport view, ShopHud hud, ShopOffer offer, GameProgress progress)
    {
        DrawShopValue(view, hud.Stock, progress.ItemCount(offer.Item).ToString());
        if (resources.Party.Items[offer.Item].EquipMask != 0)
        {
            DrawShopValue(view, hud.Equipped, offer.EquippedCount(progress.Party).ToString());
        }

        string details = FieldMessages.PlainText(resources.ItemHelp[offer.Item]);
        Rectangle body = view.Area(hud.Info.Body.Bounds);
        Rectangle label = view.Area(hud.Equipped.Label.Bounds);
        int padding = label.Left - body.Left;
        int top = label.Bottom + padding;
        Rectangle area = new(label.Left, top, body.Width - 2 * padding, body.Bottom - padding - top);
        if (details.Length == 0 || area.Width < 1 || area.Height < 1)
        {
            return;
        }
        float size = hud.Prompt.FontSize * view.Scale;
        float height = text.MeasureWrapped(details, size, area.Width).Y;
        if (height > area.Height)
        {
            size *= area.Height / height;
        }
        text.DrawWrappedClipped(batch, details, size, new Vector2(area.Left, area.Top), area.Width, Color.White, area);
    }

    private void DrawShopDialog(HudViewport view, ShopDialog dialog, ShopOffer offer, int quantity, string confirm, string cancel)
    {
        DrawShopPanel(view, dialog.Panel);
        DrawItemIcon(offer.Item, view.Area(dialog.Icon.Bounds));
        DrawHudLabel(view, dialog.Name, default, ItemName(offer.Item), Color.White);
        DrawHudLabel(view, dialog.Count, default, quantity.ToString(), Accent);
        windows.DrawSliced(batch, dialog.Divider.Sprite, view.Area(dialog.Divider.Bounds), view.Scale);
        DrawHudLabel(view, dialog.Quantity, default, dialog.Quantity.Caption!);
        DrawHudLabel(view, dialog.Decrease, default, "←", Accent);
        DrawHudLabel(view, dialog.Increase, default, "→", Accent);
        DrawShopValue(view, dialog.Price, $"{quantity * offer.Price} G");
        DrawHudLabel(view, dialog.Confirm, default, $"{confirm}  {dialog.Confirm.Caption}", Accent);
        DrawHudLabel(view, dialog.Cancel, default, $"{cancel}  {dialog.Cancel.Caption}", Accent);
    }

    private string ItemName(int id) => FieldMessages.PlainText(resources.ItemNames[id]);

    private void DrawItemIcon(int item, Rectangle area)
    {
        if (item != 255)
        {
            var data = resources.Party.Items[item];
            IconSheet().Draw(batch, $"item{data.Shape:D2}_{data.Color:D2}", area);
        }
    }
}
