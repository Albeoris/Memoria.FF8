using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private UiView? savesWindowUi;
    private string? savesWindowKey;
    private GameResourceHost? classicSaveStatsHost;
    private NativeStatDefinitions? classicSaveStats;
    private UiView? nativePartyWindowUi;
    private CombinedSessionSave? partyWindowVisitors;
    private string? nativePartyWindowKey;
    private UiView? bottomNoticeWindowUi;
    private string? bottomNoticeWindowText;

    private void DrawTitleUi(Rectangle bounds)
    {
        string[] choices = titleActions.Select(choice => LocalizeAuthored(choice.TextId, SystemTextCatalog.Defaults[choice.TextId])).ToArray();
        float size = Math.Min(bounds.Height * 0.044f, bounds.Width * 0.06f);
        float rowHeight = bounds.Height * 0.074f;
        // The title wordmark ends at y = 530 in the artwork's 900-unit design height.
        float blackAreaTop = bounds.Y + bounds.Height * (530f / 900f);
        float groupHeight = rowHeight * (choices.Length - 1) + text.MeasureWrapped(choices[^1], size, float.PositiveInfinity, "Times New Roman").Y;
        float top = (blackAreaTop + bounds.Bottom - groupHeight) / 2;
        titleHitTargets.Clear();
        for (int index = 0; index < choices.Length; index++)
        {
            Vector2 measured = text.MeasureWrapped(choices[index], size, float.PositiveInfinity, "Times New Roman");
            float y = top + rowHeight * index;
            titleHitTargets.Add((new Rectangle((int)(bounds.Center.X - measured.X / 2 - size), (int)y, (int)(measured.X + size * 2), (int)rowHeight), index));
            text.DrawCentered(batch, choices[index], size, new Vector2(bounds.Center.X, y), Color.White, "Times New Roman");
            if (index == titleSelection)
            {
                float pointerHeight = size * 0.85f;
                uiCanvas?.MenuPointer(new UiRect(bounds.Center.X - measured.X / 2 - pointerHeight * 1.8f, y + (measured.Y - pointerHeight) / 2, pointerHeight * 1.5f, pointerHeight));
            }
        }
    }

    private float WindowTextScale => uiPreferences.TextScale / 100f * uiPreferences.UiFontSize / 24f;

    private UiTheme PlayerSaveTheme => InFf7 && ff7Scene is not null ? ff7Scene.Ff7MenuTheme() : uiTheme;

    private void DrawPlayerSavesUi(Rectangle bounds)
    {
        if (saveMenu.ClassicDrawParent)
        {
            batch.Draw(pixel, bounds, Color.Black * saveMenu.ClassicParentDarkness);
            return;
        }
        batch.Draw(pixel, bounds, Color.Black);
        if (saveMenu.UsesClassicFullLayout)
        {
            DrawClassicPlayerSavesUi(bounds);
            return;
        }
        PlayerSaveView.ConfigureTextScale(saveMenu, WindowTextScale);
        IEnumerable<PlayerSaveEntry> displayedEntries = saveMenu.VisibleEntries;
        string key = string.Join("|", saveMenu.Layout, uiPreferences.SaveSlotColors, WindowTextScale, uiPreferences.UiFontFamily, saveMenu.Mode, saveMenu.Bank, saveMenu.Page, saveMenu.SelectedSlot, saveMenu.ConfirmOverwrite, saveMenu.TransferSource, saveMenu.Message, string.Join(";", displayedEntries.Select(entry => $"{entry}:{string.Join(",", entry.PartyPortraits)}")), keyboard.Profile.GetHashCode(), keyboard.ControllerPresentation, keyboard.LastInputDevice);
        if (savesWindowUi is null || savesWindowKey != key)
        {
            string transferHint = $"{keyboard.BindingPrompt(ControlAction.Card)}: Transfer";
            string navigationHint = $"{keyboard.BindingPrompt(ControlAction.MoveLeft)} / {keyboard.BindingPrompt(ControlAction.MoveRight)}: Bank    {keyboard.BindingPrompt(ControlAction.UiPageUp)} / {keyboard.BindingPrompt(ControlAction.UiPageDown)}: Page";
            savesWindowUi = PlayerSaveView.Build(saveMenu, transferHint, navigationHint, keyboard.BindingPrompt(ControlAction.Confirm), keyboard.BindingPrompt(ControlAction.Cancel), WindowTextScale, uiPreferences.SaveSlotColors, ResolveClassicSaveLevel, ResolveClassicSaveName);
            savesWindowKey = key;
        }
        DrawWindowView(savesWindowUi, bounds, PlayerSaveTheme);
    }

    private void DrawClassicPlayerSavesUi(Rectangle bounds, float? loadProgress = null)
    {
        if (uiCanvas is null)
        {
            return;
        }
        string? key = loadProgress.HasValue ? null : string.Join("|", saveMenu.Layout, uiPreferences.SaveSlotColors, WindowTextScale, uiPreferences.UiFontFamily, saveMenu.Mode, saveMenu.ClassicStage, saveMenu.ClassicFadeFrame, saveMenu.ClassicPageDirection, saveMenu.ClassicPageFrame, saveMenu.ClassicCheckFrame, saveMenu.ClassicWriteFrame, saveMenu.ClassicWriting, saveMenu.ClassicSavedFrame > 0, saveMenu.ClassicBankSelection, saveMenu.Bank, saveMenu.Page, saveMenu.SelectedSlot, saveMenu.ConfirmOverwrite, saveMenu.ClassicOverwriteYes, saveMenu.TransferSource, saveMenu.Message, saveMenu.EntriesRevision);
        UiView view;
        if (loadProgress.HasValue)
        {
            view = ClassicPlayerSaveView.Build(saveMenu, WindowTextScale, loadProgress);
        }
        else
        {
            if (savesWindowUi is null || savesWindowKey != key)
            {
                savesWindowUi = ClassicPlayerSaveView.Build(saveMenu, WindowTextScale, resolveLevel: ResolveClassicSaveLevel, resolveName: ResolveClassicSaveName, slotColors: uiPreferences.SaveSlotColors);
                savesWindowKey = key;
            }
            view = savesWindowUi;
        }
        bool nativeFonts = uiCanvas.UseNativeFonts;
        try
        {
            uiCanvas.UseNativeFonts = false;
            DrawWindowView(view, bounds, PlayerSaveTheme);
        }
        finally
        {
            uiCanvas.UseNativeFonts = nativeFonts;
        }
    }

    private int? ResolveClassicSaveLevel(byte identity, uint experience, int maximum)
    {
        if (resourceHost is null)
        {
            return null;
        }
        if (classicSaveStats is null || classicSaveStatsHost != resourceHost)
        {
            using GameAssets assets = new(options.GameDirectory, resources: resourceHost.Resources);
            classicSaveStats = assets.ReadNewGameCharacterVitals().Definitions;
            classicSaveStatsHost = resourceHost;
        }
        return identity < classicSaveStats.Characters.Length ? NativeStatDefinitions.Level(experience, classicSaveStats.Characters[identity], maximum) : null;
    }

    private string? ResolveClassicSaveName(byte identity)
    {
        EnsureLiveMenuCatalog();
        return liveMenuCatalog?.CharacterName(identity);
    }

    private void DrawNativePartyUi(Rectangle bounds)
    {
        NativePartyMenuState menu = events!.PartyMenu!;
        batch.Draw(pixel, bounds, Color.Black * 0.8f);
        if (GameUi.NativePartyMenuProjection.HasPanes(menu))
        {
            IReadOnlySet<int> visible = menu.TemporaryCombatParty!.Concat(menu.TemporaryReserveParty!).Where(row => row != 255).Select(row => (int)row).ToHashSet();
            string key = string.Join("|", WindowTextScale, uiPreferences.UiFontFamily, menu.Kind, menu.NativeEntrySelection, menu.Phase, menu.SelectedPartySlot, menu.LockedMask, partyMenuCandidate, string.Join(",", menu.TemporaryCombatParty!), string.Join(",", menu.TemporaryReserveParty!), keyboard.Profile.GetHashCode(), keyboard.ControllerPresentation, keyboard.LastInputDevice, string.Join(";", visible.Select(row => session.State.CharacterVitals?.Records.ElementAtOrDefault(row)).Where(character => character is not null).Select(character => $"{character!.CharacterId}:{character.Experience}:{character.HitPoints}:{GameUi.LiveMenuData.CharacterName(session.State, character.CharacterId, events.Scene.Names, liveMenuCatalog)}")));
            if (nativePartyWindowUi is null || nativePartyWindowKey != key || !ReferenceEquals(partyWindowVisitors, crossover))
            {
                GameUi.MenuData data = GameUi.LiveMenuData.Build(session.State, events.Scene.Names, liveMenuCatalog, visible, menuRules: resourceHost?.GameplayPolicy.MenuRules);
                world?.ProjectFieldVisitors(data, liveMenuCatalog);
                nativePartyWindowUi = GameUi.PartySelectionView.Build(menu, data, partyMenuCandidate, keyboard.BindingPrompt(ControlAction.Cancel), WindowTextScale, LocalizeUiText);
                partyWindowVisitors = crossover;
                nativePartyWindowKey = key;
            }
            DrawWindowView(nativePartyWindowUi, bounds);
            return;
        }
    }
    private void DrawNoticeUi(Rectangle bounds, string message, bool bottom)
    {
        if (!bottom)
        {
            if (uiCanvas is not null)
            {
                noticeWindow.Draw(uiCanvas, CreateUiTheme(8), bounds.Width, bounds.Height, message, NativeGameFonts ? NativeDialogueLineHeight : uiPreferences.DialogueFontSize, uiPreferences.DialogueFontFamily);
            }
            return;
        }
        if (errorIncident is not null && error is not null && message == error)
        {
            DrawWindowView(BuildErrorReportView(), bounds);
            return;
        }
        if (bottomNoticeWindowUi is null || bottomNoticeWindowText != message)
        {
            UiAnchorPanel root = new();
            UiPanel panel = new() { Anchors = new UiAnchors(0.03f, 0.69f, 0.97f, 0.97f), Padding = 14 };
            panel.Children.Add(new UiLabel { Text = message, FontSize = 19 });
            root.Children.Add(panel);
            bottomNoticeWindowUi = CreateWindowView(root);
            bottomNoticeWindowText = message;
        }

        DrawWindowView(bottomNoticeWindowUi, bounds);
    }

    private static UiView CreateWindowView(UiElement root)
    {
        return new UiView(root) { DesignWidth = 960, DesignHeight = 672 };
    }

    private void DrawWindowView(UiView view, Rectangle bounds, UiTheme? theme = null)
    {
        if (uiCanvas is null)
        {
            return;
        }

        view.Resize(bounds.Width, bounds.Height);
        view.Draw(uiCanvas, theme ?? uiTheme);
    }
}
