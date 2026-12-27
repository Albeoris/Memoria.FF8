using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class CrossWorldMenu
{
    private sealed record InventoryPage(string Title, GuestInventory.Entry[] Entries, int Cursor);

    private const int InventoryPageSize = 11;
    private readonly Stack<InventoryPage> inventoryParents = [];
    private CharacterAppearanceMapping[]? inventoryRoster;
    private GuestInventory? inventory;
    private InventoryPage? inventoryPage;
    private GuestInventory.Entry? confirmation;
    private string? inventoryMessage;
    private int selectedGuest;

    private bool InventoryOpen => inventoryRoster is not null;
    private bool CanOpenInventory => mappings.Any(mapping => mapping.StoryGame == Host);
    private bool HasInventoryChanges { get; set; }
    private int InventoryCount => inventoryPage?.Entries.Length ?? inventoryRoster?.Length ?? 0;
    private int InventoryCursor => inventoryPage?.Cursor ?? selectedGuest;

    private string InventoryMissing => Label("inventory.missing", "Choose a guest first.");

    private void OpenInventory()
    {
        if (!CanOpenInventory)
        {
            notice = InventoryMissing;
            return;
        }
        CloseInventory();
        inventoryRoster = mappings.Where(mapping => mapping.StoryGame == Host).OrderBy(mapping => mapping.StoryCharacter).ToArray();
        selectedGuest = 0;
    }

    private void ResetInventory()
    {
        CloseInventory();
        HasInventoryChanges = false;
    }

    private void CloseInventory()
    {
        CloseGuestInventory();
        inventoryRoster = null;
        inventoryMessage = null;
    }

    private void CloseGuestInventory()
    {
        confirmation = null;
        inventoryPage = null;
        inventoryParents.Clear();
        inventory?.Dispose();
        inventory = null;
    }

    private void InspectGuest()
    {
        CloseGuestInventory();
        CharacterAppearanceMapping member = inventoryRoster![selectedGuest];
        if (!draft.HasWorld(member.AppearanceGame))
        {
            inventoryMessage = InventoryMissing;
            return;
        }
        inventory = GuestInventory.Open(options, draft, member, mappings, Label);
        inventory.DisplayName = (game, id) => Names(game)[id];
        ShowInventorySections(0);
    }

    private void ShowInventorySections(int cursor)
    {
        inventoryParents.Clear();
        confirmation = null;
        GuestInventory.Entry[] entries = inventory!.Sections();
        inventoryPage = new(inventory.Name, entries, Math.Clamp(cursor, 0, Math.Max(0, entries.Length - 1)));
    }

    private void MoveInventoryCursor(int index)
    {
        if (InventoryCount == 0)
        {
            return;
        }
        int next = Wrap(index, InventoryCount);
        if (inventoryPage is { } page)
        {
            inventoryPage = page with { Cursor = next };
        }
        else
        {
            selectedGuest = next;
        }
    }

    private void ApplyInventory(MenuInput input)
    {
        inventoryMessage = null;
        try
        {
            if (confirmation is { } operation)
            {
                if (input == MenuInput.Confirm)
                {
                    int section = inventoryParents.Count > 0 ? inventoryParents.Last().Cursor : InventoryCursor;
                    CombinedSessionSave previousDraft = draft;
                    draft = operation.Commit(draft);
                    HasInventoryChanges = true;
                    KeepRosterNames(inventory!.Origin, previousDraft);
                    if (operation.Recipient is { } recipient)
                    {
                        KeepRosterNames(recipient.Origin, previousDraft);
                    }
                    inventory.Refresh(draft);
                    ShowInventorySections(section);
                    inventoryMessage = Label("inventory.saved", "Updated in this draft. Choose Apply to keep the changes.");
                }
                else if (input == MenuInput.Cancel)
                {
                    confirmation = null;
                }
                return;
            }
            if (input is MenuInput.Cancel or MenuInput.Left)
            {
                if (inventoryParents.TryPop(out InventoryPage? parent))
                {
                    inventoryPage = parent;
                }
                else if (inventory is not null)
                {
                    CloseGuestInventory();
                }
                else
                {
                    CloseInventory();
                }
                return;
            }
            if (input is MenuInput.Up or MenuInput.Down or MenuInput.PageUp or MenuInput.PageDown)
            {
                int step = input is MenuInput.PageUp or MenuInput.PageDown ? InventoryPageSize : 1;
                MoveInventoryCursor(InventoryCursor + (input is MenuInput.Up or MenuInput.PageUp ? -step : step));
                return;
            }
            if (input is not (MenuInput.Confirm or MenuInput.Right) || InventoryCount == 0)
            {
                return;
            }
            if (inventoryPage is not { } page)
            {
                InspectGuest();
                return;
            }
            GuestInventory.Entry entry = page.Entries[page.Cursor];
            if (entry.Unavailable is { } reason)
            {
                inventoryMessage = reason;
            }
            else if (entry.CanOpen)
            {
                GuestInventory.Entry[] entries = entry.Open();
                inventoryParents.Push(page);
                inventoryPage = new(entry.Title, entries, 0);
            }
            else
            {
                confirmation = entry;
            }
        }
        catch (Exception error) when (GameInstallationCheck.IsInstallationError(error) || error is InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        {
            CloseGuestInventory();
            inventoryMessage = error.Message;
        }
    }

    private void ClickInventory(MouseState mouse, Rectangle bounds)
    {
        Rectangle panel = Panel(bounds);
        if (!panel.Contains(mouse.Position))
        {
            return;
        }
        int row = (int)Math.Floor((mouse.Y - panel.Top) / RowHeight(panel));
        if (row < 2)
        {
            ApplyInventory(MenuInput.Cancel);
        }
        else if (confirmation is not null)
        {
            if (row is 15 or 16)
            {
                ApplyInventory(mouse.X >= panel.Center.X ? MenuInput.Confirm : MenuInput.Cancel);
            }
        }
        else if (row >= 4 && row < 4 + InventoryPageSize)
        {
            int index = InventoryCursor / InventoryPageSize * InventoryPageSize + row - 4;
            if (index < InventoryCount)
            {
                MoveInventoryCursor(index);
                ApplyInventory(MenuInput.Confirm);
            }
        }
    }

    private void DrawInventory(SpriteBatch batch, Rectangle bounds, string family)
    {
        Rectangle panel = Panel(bounds);
        float row = RowHeight(panel);
        float font = Math.Min(row * 0.58f, panel.Width * 0.026f);
        Color gold = new(255, 219, 140);
        text.BeginFrame();
        batch.Begin(samplerState: SamplerState.LinearClamp);
        batch.Draw(pixel, bounds, Color.Black * 0.82f);
        batch.Draw(pixel, panel, new Color(17, 29, 49));
        void Line(string value, float y, Color color, bool right = false, float size = 1)
        {
            int x = right ? panel.Center.X : panel.Left + (int)row;
            int edge = !right && y is >= 4 and < 17 ? panel.Center.X - 8 : panel.Right - (int)row;
            text.DrawLineClipped(batch, value, font * size, new(x, panel.Y + y * row), color, new(x, panel.Y, Math.Max(1, edge - x), panel.Height), family);
        }
        Line("‹  " + Label("inventory", "Guest inventory"), 0.35f, gold, size: 1.18f);
        Line(inventory is null ? CrossWorldSession.Name(Host) : $"{CrossWorldSession.Name(inventory.Origin)}   ·   {inventory.Name}   ·   {inventory.Summary}", 1.65f, Color.LightBlue);
        GuestInventory? target = inventoryPage?.Entries.FirstOrDefault() is { GroupRecovery: false } first ? first.Recipient : null;
        Line(target is null ? inventoryPage?.Title ?? Label("inventory.choose", "Choose a guest") : $"→  {target.Name}   ·   {target.Summary}", 2.8f, Color.White);
        int start = InventoryCursor / InventoryPageSize * InventoryPageSize;
        if (InventoryCount > 0)
        {
            Line($"{InventoryCursor + 1} / {InventoryCount}", target is null ? 2.8f : 0.35f, Color.LightBlue, right: true);
        }
        else
        {
            Line(Label("inventory.empty", "No available choices."), 4, Color.LightBlue);
        }
        for (int i = start; i < Math.Min(InventoryCount, start + InventoryPageSize); i++)
        {
            int y = 4 + i - start;
            if (i == InventoryCursor)
            {
                batch.Draw(pixel, new Rectangle(panel.X + 8, panel.Y + (int)(row * y), panel.Width - 16, (int)row), new Color(43, 74, 109));
            }
            Color color = i == InventoryCursor ? gold : Color.White;
            if (inventoryPage is { } page)
            {
                GuestInventory.Entry entry = page.Entries[i];
                if (entry.Unavailable is not null)
                {
                    color = Color.LightSlateGray;
                }
                Line(entry.Title, y + 0.07f, color);
                Line(entry.Detail + (entry.CanOpen ? "   ›" : ""), y + 0.07f, color, right: true);
            }
            else
            {
                CharacterAppearanceMapping member = inventoryRoster![i];
                Line(Names(Host)[member.StoryCharacter], y + 0.07f, color);
                Line($"{CrossWorldSession.Name(member.AppearanceGame)}   ·   {Names(member.AppearanceGame)[member.AppearanceCharacter]}   ›", y + 0.07f, color, right: true);
            }
        }
        if (confirmation is not null)
        {
            Line(Label("inventory.cancel", "Cancel"), 15.5f, Color.White);
            Line(Label("inventory.confirm", "Confirm change"), 15.5f, gold, right: true);
        }
        string help = inventoryMessage ?? (confirmation is null ? Label("inventory.help", "Choose an entry. Cancel to go back. Changes are kept when you apply the party.") : $"{inventoryPage!.Title}  ·  {confirmation.Title}  ·  {confirmation.Detail}");
        text.DrawWrappedClipped(batch, help, font * 0.84f, new(panel.X + row, panel.Y + row * 17.1f), panel.Width - row * 2, inventoryMessage is null ? Color.LightBlue : gold, panel, family);
        batch.End();
    }
}
