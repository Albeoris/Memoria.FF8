using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class CrossWorldMenu : IDisposable
{
    private static readonly string[] Ff9Names = ["Zidane", "Vivi", "Garnet", "Steiner", "Freya", "Quina", "Eiko", "Amarant", "Beatrix"];
    private readonly LaunchOptions options;
    private readonly Func<string, string, string> localize;
    private readonly HashSet<SessionGame> edited = [];
    private CharacterAppearanceMapping[]? beforeFile;
    private SessionGame[]? editedBeforeFile;
    private CrossoverMappingMenu? details;
    private MonoGameUiCanvas? canvas;
    private SpriteBatch? detailBatch;
    private SeventhHeavenMount? mount;
    private bool CanShowRoster => Host != SessionGame.Ff8 && worlds.Contains(SessionGame.Ff8);
    private bool CanInspect => Host == SessionGame.Ff7 && CanShowRoster && draft.HasWorld(SessionGame.Ff8);
    private readonly SessionGame[] worlds;
    private readonly CombinedSessionSave original;
    private readonly bool starting;
    private readonly bool fullCombat;
    private readonly GameplayPreferences? preferences;
    private readonly SystemTextRenderer text;
    private readonly Texture2D pixel;
    private readonly Action<CombinedSessionSave> accept;
    private readonly Action cancel;
    private CombinedSessionSave draft;
    private CharacterAppearanceMapping[] mappings;
    private int destination;
    private int cursor;
    private string? notice;
    private string? file;
    private Task<string?>? picker;
    private Task<CombinedSessionSave>? pending;
    private Task<Roster>? pendingRoster;
    private WorldPreview? preview;
    private CombinedSessionSave Campaign => preview?.ApplyChanges(draft) ?? draft;
    private enum PendingAction { Import, Roster, Inventory, Apply }
    private PendingAction pendingAction;
    private string? bank;
    private int bankSlot;
    private MouseState previous;
    private SessionGame Host => worlds[destination];
    private int InventoryRow => 3 + WorldRoster.Count(Host);
    private int ApplyRow => InventoryRow + 1;
    internal bool Busy => pending != null || picker != null || pendingRoster != null;
    internal string? Notice => notice;

    // An inventory operation replaces only the payer's payload and any recipient's payload.
    // A prepared world that the player only inspected stays outside the campaign.
    private sealed record WorldPreview(CombinedSessionSave Before, CombinedSessionSave Prepared)
    {
        internal CombinedSessionSave ApplyChanges(CombinedSessionSave current)
        {
            if (ReferenceEquals(current, Prepared))
            {
                return Before;
            }
            bool changedEight = !ReferenceEquals(current.Ff8Payload, Prepared.Ff8Payload);
            return Before with
            {
                Ff7 = ReferenceEquals(current.Ff7, Prepared.Ff7) ? Before.Ff7 : current.Ff7,
                Ff8Payload = changedEight ? current.Ff8Payload : Before.Ff8Payload,
                Ff8PayloadFormat = changedEight ? current.Ff8PayloadFormat : Before.Ff8PayloadFormat,
                Ff9Payload = ReferenceEquals(current.Ff9Payload, Prepared.Ff9Payload) ? Before.Ff9Payload : current.Ff9Payload
            };
        }
    }

    internal CrossWorldMenu(GraphicsDevice device, LaunchOptions options, CombinedSessionSave current, MouseState mouse, Action<CombinedSessionSave> accept, Action cancel, bool starting = false, bool fullCombat = true, Func<string, string, string>? localize = null, GameplayPreferences? preferences = null)
    {
        this.options = options;
        this.localize = localize ?? ((id, fallback) => SystemTextCatalog.Translate(null, id, fallback, options.ResourceLanguage ?? options.Ff7ResourceLanguage ?? options.Ff9Language));
        this.accept = accept;
        this.cancel = cancel;
        this.starting = starting;
        this.fullCombat = fullCombat;
        this.preferences = preferences;
        initialFf9 = new(() => ReadRoster(new(), SessionGame.Ff9, options, story: false, portraits: true));
        original = draft = current;
        previous = mouse;
        mappings = current.Mappings;
        worlds = CrossWorldSession.Worlds.Where(game => current.ActiveGame == game || CrossWorldSession.Installed(options, game)).ToArray();
        destination = Array.IndexOf(worlds, current.ActiveGame);
        if (!starting && worlds.Length > 1)
        {
            destination = Array.FindIndex(worlds, game => game != current.ActiveGame);
        }
        text = new SystemTextRenderer(device);
        pixel = new Texture2D(device, 1, 1);
        pixel.SetData([Color.White]);
    }

    private static string[] FallbackNames(SessionGame game) => game switch
    {
        SessionGame.Ff7 => CrossoverCharacterCatalog.StoryNames,
        SessionGame.Ff8 => CrossoverCharacterCatalog.AppearanceNames,
        SessionGame.Ff9 => Ff9Names,
        _ => throw new ArgumentOutOfRangeException(nameof(game))
    };

    private static int Wrap(int value, int count) => (value % count + count) % count;

    private string Label(string id, string fallback) => localize("crossworld." + id, fallback);

    private void OpenDetails()
    {
        GameplaySaveCharacters characters = CrossoverSaveAdapter.ReadFf8(draft).Characters;
        GraphicsDevice device = pixel.GraphicsDevice;
        detailBatch ??= new SpriteBatch(device);
        canvas ??= new MonoGameUiCanvas(device, detailBatch, pixel, text, options.GameDirectory);
        mount ??= new SeventhHeavenMount();
        CharacterAppearanceMapping[] selected = mappings.Where(m => m.StoryGame == SessionGame.Ff7 && m.AppearanceGame == SessionGame.Ff8).ToArray();
        details = new CrossoverMappingMenu(device, mount.Open(options), options.GameDirectory, selected, default, previous, text, canvas, () => new UiTheme(), SessionGame.Ff7, characters.Records, characters.ExtendedRosterEnabled, localize: localize, embedded: true);
        details.Confirmed += choices =>
        {
            mappings = CharacterMappingAssociations.Normalize(mappings.Where(m => m.StoryGame != SessionGame.Ff7 || m.AppearanceGame != SessionGame.Ff8 && !choices.Any(choice => choice.StoryCharacter == m.StoryCharacter)).Concat(choices));
            edited.Add(Host);
            CloseDetails();
        };
        details.Cancelled += CloseDetails;
    }

    private void CloseDetails()
    {
        details?.Dispose();
        details = null;
    }

    private List<(SessionGame Game, int Slot)> RoleChoices(int role)
    {
        List<(SessionGame Game, int Slot)> choices = [(Host, role)];
        foreach (SessionGame game in worlds)
        {
            if (game == Host)
            {
                continue;
            }
            for (int slot = 0; slot < WorldRoster.Count(game); slot++)
            {
                if (game == SessionGame.Ff8 && NativeCharacterVitals.IsExtendedRosterCharacter(slot) && !ExtendedRoster)
                {
                    continue;
                }
                choices.Add((game, slot));
            }
        }
        return choices;
    }

    private void ChooseRole(int role, SessionGame origin, int id)
    {
        edited.Add(Host);
        mappings = origin == Host ? mappings.Where(m => m.StoryGame != Host || m.StoryCharacter != role).ToArray()
            : CharacterMappingAssociations.Assign(mappings, Host, role, origin, id);
    }

    private bool? extended;
    private bool ExtendedRoster => extended ??= CrossoverSaveAdapter.TryReadFf8(draft)?.Characters.ExtendedRosterEnabled == true;
    private CharacterAppearanceMapping? Mapping(int role) => mappings.SingleOrDefault(m => m.StoryGame == Host && m.StoryCharacter == role);

    internal void Apply(MenuInput input)
    {
        if (Busy)
        {
            return;
        }
        if (InventoryOpen)
        {
            ApplyInventory(input);
            return;
        }
        if (details != null)
        {
            details.Apply(input);
            return;
        }
        notice = null;
        if (portraitChoices != null)
        {
            ApplyPortraitChoice(input);
            return;
        }
        if (bank != null)
        {
            if (input == MenuInput.Cancel)
            {
                bank = null;
            }
            else if (input == MenuInput.Confirm)
            {
                string path = bank;
                bank = null;
                ReadFile(path, bankSlot);
            }
            else
            {
                bankSlot = Wrap(bankSlot + (input is MenuInput.Left or MenuInput.Up ? -1 : 1), Ff7NativeSaveBank.SlotCount);
            }
            return;
        }
        if (input == MenuInput.Cancel)
        {
            cancel();
            return;
        }
        if (input == MenuInput.Tab && CanShowRoster)
        {
            pendingAction = PendingAction.Roster;
            if (draft.HasWorld(SessionGame.Ff8))
            {
                ShowRoster();
            }
            else
            {
                pending = Task.Run(() => CrossWorldSession.PrepareWorlds(draft, [SessionGame.Ff8], options, fullCombat, preferences));
            }
            return;
        }
        if (input is MenuInput.Up or MenuInput.Down or MenuInput.Tab)
        {
            cursor = Wrap(cursor + (input == MenuInput.Up ? -1 : 1), ApplyRow + 1);
            return;
        }
        if (input is MenuInput.PageDown or MenuInput.PageUp)
        {
            cursor = input == MenuInput.PageDown ? ApplyRow : 0;
            return;
        }
        if (input is not (MenuInput.Left or MenuInput.Right or MenuInput.Confirm))
        {
            return;
        }
        int direction = input == MenuInput.Left ? -1 : 1;
        if (cursor == 0)
        {
            destination = Wrap(destination + direction, worlds.Length);
        }
        else if (cursor == 1 && input == MenuInput.Confirm)
        {
            if (file != null)
            {
                file = null;
                draft = original;
                mappings = beforeFile ?? original.Mappings;
                beforeFile = null;
                edited.Clear();
                edited.UnionWith(editedBeforeFile ?? []);
                editedBeforeFile = null;
                extended = null;
                preview = null;
                ResetInventory();
            }
            else if (CrossWorldSession.CanImport(Campaign))
            {
                picker = ModelBrowserDialogs.PathAsync(ModelBrowserDialogs.Desktop.OpenFileAsync(new(Label("file", "Choose one save"), PlayerSaveStore.DefaultDirectory, [new("Game saves", ["ffsave", "json", "sav", "ff7", "ff8"]), new("All files", ["*"])])));
            }
            else
            {
                notice = Label("locked", "Load a different save from the title to start a separate journey.");
            }
        }
        else if (cursor == 2 && input == MenuInput.Confirm)
        {
            edited.Add(Host);
            mappings = mappings.Where(m => m.StoryGame != Host).ToArray();
        }
        else if (cursor >= 3 && cursor < InventoryRow)
        {
            int role = cursor - 3;
            List<(SessionGame Game, int Slot)> choices = RoleChoices(role);
            CharacterAppearanceMapping? current = Mapping(role);
            int index = current == null ? 0 : Math.Max(0, choices.IndexOf((current.AppearanceGame, current.AppearanceCharacter)));
            if (input == MenuInput.Confirm)
            {
                portraitChoices = choices;
                portraitCursor = index;
            }
            else
            {
                (SessionGame origin, int id) = choices[Wrap(index + direction, choices.Count)];
                ChooseRole(role, origin, id);
            }
        }
        else if (cursor == InventoryRow && input == MenuInput.Confirm)
        {
            SessionGame[] missing = mappings.Where(mapping => mapping.StoryGame == Host && !draft.HasWorld(mapping.AppearanceGame)).Select(mapping => mapping.AppearanceGame).Distinct().ToArray();
            if (missing.Length == 0)
            {
                OpenInventory();
            }
            else
            {
                pendingAction = PendingAction.Inventory;
                pending = Task.Run(() => CrossWorldSession.PrepareWorlds(draft, missing, options, fullCombat, preferences, StartFf9));
            }
        }
        else if (cursor == ApplyRow && input == MenuInput.Confirm)
        {
            pendingAction = PendingAction.Apply;
            pending = Task.Run(() => CrossWorldSession.Prepare(Campaign, Host, mappings, options, fullCombat, preferences, StartFf9, starting: starting));
        }
    }

    private void ReadFile(string path, int? slot)
    {
        pendingAction = PendingAction.Import;
        pending = Task.Run(() =>
        {
            CombinedSessionSave source = CrossWorldSession.ReadSource(path, options, slot);
            if (starting && source.HasWorld(original.ActiveGame))
            {
                return CrossoverSaveAdapter.SelectWorld(source, original.ActiveGame);
            }
            return CrossWorldSession.AttachSource(original, source);
        });
        file = Path.GetFileName(path);
    }

    private void Poll()
    {
        if (pendingRoster is { IsCompleted: true } lookup)
        {
            pendingRoster = null;
            notice = string.Join(" · ", lookup.GetAwaiter().GetResult().Names.Where((_, slot) => ExtendedRoster || !NativeCharacterVitals.IsExtendedRosterCharacter(slot)));
            return;
        }
        if (picker is { IsCompleted: true } dialog)
        {
            picker = null;
            if (dialog.GetAwaiter().GetResult() is string path)
            {
                if (Path.GetExtension(path).Equals(".ff7", StringComparison.OrdinalIgnoreCase))
                {
                    bank = path;
                    bankSlot = 0;
                }
                else
                {
                    ReadFile(path, null);
                }
            }
        }
        if (pending is { IsCompleted: true } operation)
        {
            pending = null;
            CombinedSessionSave result = operation.GetAwaiter().GetResult();
            if (pendingAction == PendingAction.Apply)
            {
                accept(result);
            }
            else if (pendingAction is PendingAction.Inventory or PendingAction.Roster)
            {
                preview = new(Campaign, result);
                draft = result;
                extended = null;
                if (pendingAction == PendingAction.Inventory)
                {
                    OpenInventory();
                }
                else
                {
                    ShowRoster();
                }
            }
            else
            {
                CharacterAppearanceMapping[] selected = CharacterMappingAssociations.Normalize(result.Mappings.Where(m => !edited.Contains(m.StoryGame)).Concat(mappings.Where(m => edited.Contains(m.StoryGame))));
                beforeFile = mappings;
                editedBeforeFile = edited.ToArray();
                draft = result;
                mappings = selected;
                extended = null;
                preview = null;
                ResetInventory();
                notice = string.Join(" + ", CrossWorldSession.Worlds.Where(result.HasWorld).Select(CrossWorldSession.Name));
            }
        }
    }

    public void Update(InputFrame input, MouseState mouse, Rectangle bounds, bool tab)
    {
        try
        {
            if (Busy)
            {
                Poll();
                return;
            }
            if (details != null)
            {
                details.Update(input, mouse, bounds, tab);
                return;
            }
            if (input.Cancel || mouse.RightButton == ButtonState.Pressed && previous.RightButton == ButtonState.Released)
            {
                Apply(MenuInput.Cancel);
            }
            else if (input.Confirm)
            {
                Apply(MenuInput.Confirm);
            }
            else if (tab)
            {
                Apply(MenuInput.Tab);
            }
            else if (input.MenuPage != 0)
            {
                Apply(input.MenuPage < 0 ? MenuInput.PageUp : MenuInput.PageDown);
            }
            else if (input.MenuVertical != 0 || mouse.ScrollWheelValue != previous.ScrollWheelValue)
            {
                Apply(input.MenuVertical < 0 || mouse.ScrollWheelValue > previous.ScrollWheelValue ? MenuInput.Up : MenuInput.Down);
            }
            else if (input.MenuHorizontal != 0)
            {
                Apply(input.MenuHorizontal < 0 ? MenuInput.Left : MenuInput.Right);
            }
            else if (mouse.LeftButton == ButtonState.Pressed && previous.LeftButton == ButtonState.Released)
            {
                if (InventoryOpen)
                {
                    ClickInventory(mouse, bounds);
                    return;
                }
                Rectangle panel = Panel(bounds);
                if (portraitChoices != null)
                {
                    ClickPortrait(mouse.Position, panel);
                    return;
                }
                int row = (int)Math.Floor((mouse.Y - panel.Top) / RowHeight(panel)) - 2;
                if (panel.Contains(mouse.Position) && row >= 0 && row <= ApplyRow)
                {
                    cursor = row;
                    Apply(mouse.X < panel.Center.X && row == 0 ? MenuInput.Left : MenuInput.Confirm);
                }
            }
        }
        catch (Exception error) when (GameInstallationCheck.IsInstallationError(error) || error is InvalidOperationException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            if (pendingAction == PendingAction.Import && ReferenceEquals(Campaign, original))
            {
                file = null;
            }
            notice = error.Message;
        }
        finally
        {
            previous = mouse;
        }
    }

    private static Rectangle Panel(Rectangle bounds)
    {
        int width = Math.Min((int)(bounds.Width * 0.94), (int)(bounds.Height * 1.28));
        return new(bounds.Center.X - width / 2, bounds.Y + bounds.Height / 25, width, bounds.Height * 23 / 25);
    }

    private static float RowHeight(Rectangle panel) => Math.Max(1, panel.Height / 20.5f);

    public void Draw(SpriteBatch batch, Rectangle bounds, string family)
    {
        if (InventoryOpen)
        {
            DrawInventory(batch, bounds, family);
            return;
        }
        if (details != null)
        {
            canvas!.BeginFrame(TimeSpan.Zero);
            details.Draw(detailBatch!, bounds, family);
            return;
        }
        Rectangle panel = Panel(bounds);
        float row = RowHeight(panel);
        float font = Math.Min(row * 0.59f, panel.Width * 0.026f);
        Color gold = new(255, 219, 140);
        text.BeginFrame();
        batch.Begin(samplerState: SamplerState.LinearClamp);
        batch.Draw(pixel, bounds, Color.Black * 0.82f);
        batch.Draw(pixel, panel, new Color(17, 29, 49));
        if (portraitChoices != null)
        {
            DrawPortraitChoices(batch, panel, family, font, gold);
            batch.End();
            return;
        }
        text.DrawLine(batch, Label("menu", "Cross-world"), font * 1.3f, new(panel.X + row, panel.Y + row * 0.35f), gold, family);
        string title = string.Join("   ·   ", worlds.Select(game => CrossWorldSession.Name(game) + (Campaign.HasWorld(game) ? " ✓" : "")));
        text.DrawLine(batch, title, font * 0.8f, new(panel.Center.X, panel.Y + row * 0.6f), Color.LightBlue, family);
        void Row(int index, string left, string right, int? role = null, CharacterAppearanceMapping? visitor = null)
        {
            int y = panel.Top + (int)((2 + index) * row);
            Rectangle strip = new(panel.X + 8, y, panel.Width - 16, (int)row);
            if (cursor == index)
            {
                batch.Draw(pixel, strip, new Color(43, 74, 109));
                batch.Draw(pixel, new Rectangle(strip.X, strip.Y, Math.Max(1, (int)row / 10), strip.Height), gold);
            }
            else if (role != null && role % 2 == 0)
            {
                batch.Draw(pixel, strip, new Color(24, 39, 61));
            }
            Color color = cursor == index ? gold : Color.White;
            float leftX = panel.Left + row;
            float rightX = panel.Center.X;
            if (role is int slot)
            {
                DrawPortrait(batch, Host, slot, new((int)leftX, y + 1, strip.Height - 2, strip.Height - 2));
                leftX += row * 1.25f;
                if (visitor != null)
                {
                    DrawPortrait(batch, visitor.AppearanceGame, visitor.AppearanceCharacter, new((int)rightX, y + 1, strip.Height - 2, strip.Height - 2));
                }
                rightX += row * 1.25f;
            }
            Rectangle leftClip = new(strip.X, strip.Y, panel.Center.X - strip.X, strip.Height);
            text.DrawLineClipped(batch, left, font, new(leftX, y + row * 0.09f), color, leftClip, family);
            text.DrawLineClipped(batch, right, font, new(rightX, y + row * 0.09f), cursor != index && role != null && visitor == null ? Color.LightSteelBlue : color, strip, family);
        }
        CombinedSessionSave campaign = Campaign;
        Row(0, Label("destination", "Destination"), $"‹  {CrossWorldSession.Name(Host)}   ·   {(campaign.HasWorld(Host) ? Label("continue", "Continue") : Label("new", "New Game"))}  ›");
        Row(1, bank != null ? Label("slot", "Choose FFVII slot") : file != null ? Label("remove", "Remove selection") : Label("file", "Choose one save"), bank != null ? $"‹  {bankSlot + 1} / 15  ›" : file ?? (CrossWorldSession.CanImport(campaign) ? Label("browse", "Browse…") : Label("linked", "Already linked")));
        Row(2, Label("reset", "Reset this party"), Label("originals", "Original characters"));
        for (int i = 0; i < WorldRoster.Count(Host); i++)
        {
            CharacterAppearanceMapping? m = Mapping(i);
            Row(3 + i, Names(Host)[i], m == null ? Label("original", "Original") : $"{CrossWorldSession.Name(m.AppearanceGame)}   ·   {VisitorName(m)}", i, m);
        }
        Row(InventoryRow, Label("inventory", "Guest inventory"), HasInventoryChanges ? "✓  ›" : CanOpenInventory ? "›" : "—");
        Row(ApplyRow, Label("apply", "Apply"), Busy ? Label("busy", "Preparing…") : $"{(!campaign.HasWorld(Host) ? Label("new", "New Game") : Label("continue", "Continue"))}  {CrossWorldSession.Name(Host)}");
        string help = notice ?? Label("controls", "↑ ↓ Select   ← → Change   Confirm to choose   Cancel to return") + (CanInspect ? "    " + Label("details", "Tab · FFVIII portraits and animations") : CanShowRoster ? "    " + Label("roster", "Tab · Prepare FFVIII roster") : "");
        text.DrawWrappedClipped(batch, help, font * 0.78f, new(panel.X + row, panel.Y + row * 18.45f), panel.Width - row * 2, notice == null ? Color.LightBlue : gold, panel, family);
        batch.End();
    }

    public void Dispose()
    {
        CloseInventory();
        CloseDetails();
        foreach (RosterNames roster in rosterNames.Values)
        {
            roster.Dispose();
        }
        canvas?.Dispose();
        detailBatch?.Dispose();
        mount?.Dispose();
        pixel.Dispose();
        text.Dispose();
    }
}
