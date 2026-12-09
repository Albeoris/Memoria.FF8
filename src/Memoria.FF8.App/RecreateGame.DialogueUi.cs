using Memoria.FF8.Runtime;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly Dictionary<int, (string Key, UiView View)> dialogueUiViews = [];
    private UiView? timerUi;
    private UiLabel? timerUiText;
    private readonly DialoguePageCache dialoguePages = new();
    private readonly FieldDialogueInput fieldDialogueInput = new();

    private (IReadOnlyList<DialogueVisualPage> Pages, DialoguePager Pager) GetDialoguePages(DialogueState dialogue)
    {
        DialogueState display = LocalizedDialogue(dialogue);
        bool fieldDialogue = DialogueField is not null;
        string? fieldSource = fieldDialogue && dialogue.MessageId >= 0 && !dialogue.IsNamePrompt && dialogue.Text != display.Text ? dialogue.Text : null;
        if (display.Text.Contains("{Item ", StringComparison.Ordinal))
        {
            EnsureLiveMenuCatalog();
            display = display with { Text = DialogueTextFormatter.ExpandItemNames(display.Text, liveMenuCatalog!.EncodedItemName) };
        }
        DialogueWindow? window = dialogue.X == 0 && dialogue.Y == 0 ? events!.Scene.DialogueWindows.GetValueOrDefault(dialogue.Channel) : null;
        window = LocalizedWindow(dialogue, window);
        string ButtonPrompt(ushort button) => keyboard.NativeButtonBindingPrompt(DialogueButtonMask(dialogue, button));
        string expanded = DialogueTextFormatter.ExpandButtonBindings(NativeMessageVariables.Expand(display.Text, events!.MessageVariables), ButtonPrompt);
        IReadOnlyDictionary<int, string> textNames = fieldDialogue ? world!.FieldDialogueNames(expanded) : events.Scene.Names;
        foreach (var name in textNames.OrderBy(pair => pair.Key))
        {
            expanded += "\u0001" + name.Key + "=" + name.Value;
        }
        // Names, message variables and input bindings can change while a window retains its native identity.
        var terms = world!.TextTerms;
        string key = expanded + "\u0002" + display.X + "," + display.Y + "," + display.FirstChoice + "," + display.LastChoice + "\u0003" + terms.Generation + "\u0004" + uiPreferences.TextFontMode + ":" + uiPreferences.TextLayoutMode + ":" + nativeTextFont?.ProfileFor(NativeDialogueContext)?.Id + ":" + nativeTextFont?.Revision + "\u0005" + window?.Width + "," + window?.Height;
        IReadOnlyList<DialogueVisualPage> CreatePresentation()
        {
            var document = authoringDraftPreview is not null && IsEditingAuthoringOccurrence(dialogue) && authoringDraftPreview.Length > 0 ? ParseAuthoringPreview(authoringDraftPreview, OriginalTextLayout) : DialogueTextFormatter.Parse(display.Text, textNames, events.MessageVariables, ButtonPrompt, terms, originalCompatible: OriginalTextLayout, fieldSource: fieldSource);
            float size = uiPreferences.DialogueFontSize;
            string font = uiPreferences.DialogueFontFamily;
            if (NativeGameFonts)
            {
                float nativeLineHeight = NativeDialogueLineHeight;
                float MeasureNative(string value) => nativeTextFont?.Measure(value, NativeDialogueContext) ?? 0;
                return OriginalTextLayout ? DialogueLayout.CreateNative(document, display, window, nativeLineHeight, MeasureNative, icon => uiCanvas!.DialogueIconAdvance(icon, nativeLineHeight)) : DialogueLayout.Create(document, display, window, nativeLineHeight, MeasureNative, icon => uiCanvas!.DialogueIconAdvance(icon, nativeLineHeight));
            }
            using var measurer = SystemTextLayout.CreateMeasurer(size, font);
            return DialogueLayout.Create(document, display, window, measurer.LineHeight, measurer.Measure, icon => uiCanvas!.DialogueIconAdvance(icon, measurer.LineHeight));
        }
        (IReadOnlyList<DialogueVisualPage> Pages, DialoguePager Pager) presentation;
        if (authoringDraftPreview is not null && IsEditingAuthoringOccurrence(dialogue))
        {
            if (authoringPreviewPagesKey != key || authoringPreviewPages is null)
            {
                authoringPreviewPages = CreatePresentation();
                authoringPreviewPagesKey = key;
                if (dialoguePages.ReadPager(dialogue.Channel) is { } baseline)
                {
                    authoringPreviewPager.ReflowFrom(baseline, authoringPreviewPages);
                }
                authoringPreviewPager.RevealCurrentPage(authoringPreviewPages[authoringPreviewPager.PageIndex]);
            }
            localizationWorkbench.SetPreviewPages(authoringPreviewPages.Count, authoringPreviewPages[authoringPreviewPager.PageIndex].Lines.Where(line => line.IsChoice).GroupBy(line => line.SourceLineIndex).Select(group => string.Concat(group.SelectMany(line => line.Runs).Select(run => run.Run.Text))).ToArray());
            presentation = (authoringPreviewPages, authoringPreviewPager);
        }
        else
        {
            presentation = dialoguePages.Get(dialogue, window, uiPreferences.DialogueFontFamily, uiPreferences.DialogueFontSize, key, session.State.Scene == SceneKind.WorldMap, CreatePresentation, retainPosition: true);
        }
        if (dialogue.IsNamePrompt)
        {
            presentation.Pager.UpdateReveal(TimeSpan.Zero, presentation.Pages[presentation.Pager.PageIndex], uiPreferences.FieldMessageSpeed, instant: true);
        }
        return presentation;
    }

    private ushort DialogueButtonMask(DialogueState dialogue, ushort button)
    {
        return session.State.Scene == SceneKind.WorldMap && resourceHost?.Resources.Source.Edition is GameDataEdition edition
            ? ControllerGameplayInput.WorldTutorialButton(edition, dialogue.MessageId, button)
            : button;
    }

    private IEnumerable<DialogueState> VisibleDialogues
    {
        get
        {
            if (session.State.Scene == SceneKind.WorldMap)
            {
                return world?.CurrentDialogue is { } current ? new[] { current } : [];
            }
            return events is null ? [] : events.DialogueTemplates.OrderBy(dialogue => dialogue.Channel);
        }
    }

    private DrawPointStockAward? ReadPresentedDrawPointAward(DialogueState dialogue)
    {
        return session.State.Scene == SceneKind.WorldMap ? world?.WorldScene?.ReadDrawPointStockAward(dialogue) : events?.ReadDrawPointStockAward(dialogue);
    }

    private void UpdateDialoguePages(TimeSpan elapsed)
    {
        var visible = VisibleDialogues.ToArray();
        dialoguePages.RetainChannels(visible.Select(dialogue => dialogue.Channel));
        foreach (var dialogue in visible)
        {
            var presentation = GetDialoguePages(dialogue);
            presentation.Pager.UpdateReveal(elapsed, presentation.Pages[presentation.Pager.PageIndex], uiPreferences.FieldMessageSpeed, instant: dialogue.IsNamePrompt);
            if (session.State.Scene == SceneKind.WorldMap && dialogue.Operation == WorldMapScene.NativeEventChoiceOperation)
            {
                if (dialogue.CanConfirm)
                {
                    presentation.Pager.RevealCurrentPage(presentation.Pages[presentation.Pager.PageIndex]);
                }
            }
            else if (!dialogue.CanConfirm && dialogue.NativeWindow is not { Delta: < 0 })
            {
                presentation.Pager.UpdatePopup(elapsed, presentation.Pages, DialoguePager.CharactersPerSecond(uiPreferences.FieldMessageSpeed));
            }
        }
    }

    private void SynchronizeFieldVoices()
    {
        if (fieldAudio is null || resourceHost is null)
        {
            return;
        }
        bool active = session.State.Scene == SceneKind.Field && field is not null;
        FieldVoiceDialogue[] voices = active ? VisibleDialogues.Select(dialogue =>
        {
            var presentation = GetDialoguePages(dialogue);
            DialogueVisualPage page = presentation.Pages[presentation.Pager.PageIndex];
            bool focused = dialogue.Channel == events?.CurrentDialogue?.Channel;
            int? choice = page.HasChoices && focused && presentation.Pager.IsPageRevealed(page) ? selectedChoice : null;
            return new FieldVoiceDialogue(dialogue, page.SourcePageIndex, choice);
        }).ToArray() : [];
        NativeScalarValue? story = active ? events?.EventMemory.Read(256, 2) : null;
        int? gameMoment = story is { IsExact: true } ? story.RequireExact() : null;
        fieldAudio.SynchronizeVoices(active ? field!.Name : null, active ? field : null, voices, resourceHost.Resources, resourceHost.VoiceResolver, gameMoment);
    }

    private bool CanVoiceAutoAdvance(DialogueState dialogue)
    {
        if (fieldAudio?.CanVoiceAutoAdvance(dialogue.Channel) != true)
        {
            return false;
        }
        var presentation = GetDialoguePages(dialogue);
        return presentation.Pager.IsPageRevealed(presentation.Pages[presentation.Pager.PageIndex]);
    }

    private bool UpdateFieldDialogueInput(InputFrame input, ushort heldButtons, bool allowVoiceAdvance)
    {
        DialogueState? dialogue = events!.CurrentDialogue;
        DialoguePresentation.UpdateDraft(dialogue, ref presentedDialogue, session.State.DialogueDraft, ref selectedChoice, ref enteredName, events.PendingNameDefault ?? "Squall");
        if (allowVoiceAdvance && dialogue is { CanConfirm: true, FirstChoice: null, IsNamePrompt: false } && !input.Confirm && !input.Cancel && !input.CardChallenge && CanVoiceAutoAdvance(dialogue))
        {
            input = input with { Confirm = true };
        }
        bool hasAutomaticDialogue = (input.Confirm || input.CardChallenge) && events.DialogueTemplates.Any(item => item.CanConfirm && item.FirstChoice is null && !item.IsNamePrompt);
        var routed = fieldDialogueInput.Route(dialogue, hasAutomaticDialogue, input, heldButtons, AdvanceDialoguePages, ref selectedChoice, enteredName);
        if (!options.ControlStep && (events.ButtonInput?.PhysicalHeld ?? 0) != routed.HeldButtons)
        {
            world!.Apply(new PlayerAction(PlayerActionKind.FieldButtons, routed.HeldButtons));
        }
        if (routed.Action is { } action && world!.Apply(action).Accepted && dialogue is not null && (dialogue.FirstChoice is null || action.Kind == PlayerActionKind.Choose))
        {
            dialoguePages.Complete(dialogue);
            session.SetDialogueDraft(null);
        }
        return routed.Handled;
    }

    private bool AdvanceDialoguePages(bool includeChoices = true)
    {
        var channels = VisibleDialogues.Where(dialogue => dialogue.CanConfirm && (includeChoices || dialogue.FirstChoice is null) && ReadPresentedDrawPointAward(dialogue) is null).Select(dialogue =>
        {
            var presentation = GetDialoguePages(dialogue);
            return (Dialogue: dialogue, presentation.Pager, presentation.Pages);
        }).ToArray();
        bool revealed = false;
        foreach (var channel in channels)
        {
            revealed |= channel.Pager.RevealCurrentPage(channel.Pages[channel.Pager.PageIndex]);
        }
        return revealed || DialoguePager.AdvanceConfirmable(channels.Select(channel => (channel.Dialogue, channel.Pager, channel.Pages.Count)));
    }

    internal static int AuthoringPreviewChoiceLine(DialogueVisualPage page, int choice, int fallback)
    {
        int[] lines = page.Lines.Where(line => line.IsChoice).Select(line => line.SourceLineIndex).Distinct().ToArray();
        return lines.Length == 0 ? fallback : lines[Math.Clamp(choice, 0, lines.Length - 1)];
    }

    private void DrawDialogueUi(Rectangle bounds, PixelBounds viewport, DialogueState dialogue, double seconds)
    {
        DialogueState display = LocalizedDialogue(dialogue);
        float scale = viewport.Width / 320f;
        var presentation = GetDialoguePages(dialogue);
        var page = presentation.Pages[presentation.Pager.PageIndex];
        DialogueWindow? scriptWindow = dialogue.X == 0 && dialogue.Y == 0 ? events!.Scene.DialogueWindows.GetValueOrDefault(dialogue.Channel) : null;
        DialogueWindow? window = LocalizedWindow(dialogue, scriptWindow);
        PixelBounds panelBounds = DialoguePresentation.Bounds(display, window, viewport, page.Width * scale, page.Height * scale);
        PixelBounds nativeOrigin = panelBounds;
        if (localizationWorkbench.Enabled && nativeTextFont?.Ready == true)
        {
            IReadOnlyDictionary<int, string> textNames = DialogueField is not null ? world!.FieldDialogueNames(display.Text) : events!.Scene.Names;
            DialogueDocument nativeDocument = DialogueTextFormatter.Parse(display.Text, textNames, events!.MessageVariables, button => keyboard.NativeButtonBindingPrompt(DialogueButtonMask(dialogue, button)), world!.TextTerms, originalCompatible: true);
            DialogueVisualPage nativePage = DialogueLayout.CreateNative(nativeDocument, display, window, NativeDialogueLineHeight, value => nativeTextFont.Measure(value, NativeDialogueContext), icon => uiCanvas!.DialogueIconAdvance(icon, NativeDialogueLineHeight))[0];
            nativeOrigin = DialoguePresentation.Bounds(display, window, viewport, nativePage.Width * scale, nativePage.Height * scale);
        }
        ObserveAuthoringDialogue(dialogue, panelBounds, viewport, nativeOrigin);
        DialogueChannelStyle style = events?.Scene.MessageChannelStyles.GetValueOrDefault(dialogue.Channel) ?? DialogueChannelStyle.Default;
        if (style.HasPanel)
        {
            // Script-owned positions become viewport anchors; templates never assign pixel coordinates.
            var anchors = new UiAnchors((panelBounds.X - viewport.X) / (float)viewport.Width, (panelBounds.Y - viewport.Y) / (float)viewport.Height, (panelBounds.X + panelBounds.Width - viewport.X) / (float)viewport.Width, (panelBounds.Y + panelBounds.Height - viewport.Y) / (float)viewport.Height);
            string key = anchors.ToString();
            if (!dialogueUiViews.TryGetValue(dialogue.Channel, out var cached) || cached.Key != key)
            {
                var root = new UiAnchorPanel();
                var panel = new UiPanel { Anchors = anchors, CaptionHeight = 0, Padding = new UiThickness(DialoguePresentation.Padding) };
                root.Children.Add(panel);
                cached = (key, new UiView(root) { DesignWidth = 320, DesignHeight = 240 });
                dialogueUiViews[dialogue.Channel] = cached;
            }
            cached.View.Resize(bounds.Width, bounds.Height);
            // TODO(TD-003): Match the complete native UI material and device profile.
            cached.View.Draw(uiCanvas!, CreateUiTheme(8, style.BackgroundAlpha));
        }
        float fontSize = (NativeGameFonts ? NativeDialogueLineHeight : uiPreferences.DialogueFontSize) * scale;
        string family = uiPreferences.DialogueFontFamily;
        float lineHeight = (NativeGameFonts ? NativeDialogueLineHeight : SystemTextLayout.LineHeight(uiPreferences.DialogueFontSize, family)) * scale;
        Rectangle textClip = Rectangle.Intersect(bounds, new Rectangle(panelBounds.X, panelBounds.Y, panelBounds.Width, panelBounds.Height));
        var position = new Vector2(panelBounds.X + DialoguePresentation.Padding * scale, panelBounds.Y + DialoguePresentation.Padding * scale);
        if (page.Speaker is string speaker)
        {
            if (!DrawNativeDialogueText(speaker, position, scale * page.SpeakerScale, new Color(148, 213, 255), textClip))
            {
                text.DrawLine(batch, speaker, fontSize * page.SpeakerScale, position, new Color(148, 213, 255), family);
            }
            position.Y += lineHeight * page.SpeakerScale + DialogueLayout.SpeakerGap * scale;
        }
        int remaining = presentation.Pager.VisibleCharacters;
        bool worldDialogue = session.State.Scene == SceneKind.WorldMap;
        bool nativeWorldChoice = worldDialogue && dialogue.Operation == WorldMapScene.NativeEventChoiceOperation;
        DialogueState? focusedDialogue = worldDialogue ? dialogue : events?.CurrentDialogue;
        bool focused = focusedDialogue?.Channel == dialogue.Channel;
        int choice = nativeWorldChoice ? dialogue.InitialChoice ?? 0 : selectedChoice;
        if (!nativeWorldChoice && focused && focusedDialogue is { CanConfirm: true, FirstChoice: not null } && presentedDialogue != focusedDialogue &&
            (presentedDialogue is null || !DialoguePageCache.SameOpening(presentedDialogue, focusedDialogue, worldDialogue)))
        {
            // The engine can open the window after this frame has sampled dialogue input.
            choice = DialoguePresentation.ResolveDraft(dialogue, worldDialogue ? null : session.State.DialogueDraft, "").Selection;
        }
        int selectedRow = DialoguePresentation.ResolveSelection(dialogue, choice);
        int translatedRowOffset = display.FirstChoice.GetValueOrDefault() - dialogue.FirstChoice.GetValueOrDefault();
        int choiceLine = selectedRow + translatedRowOffset;
        bool authoringPreview = authoringDraftPreview is not null && IsEditingAuthoringOccurrence(dialogue);
        if (authoringPreview && localizationWorkbench.Session?.Mode == Localization.Authoring.LocalizationSessionMode.Preview)
        {
            choiceLine = AuthoringPreviewChoiceLine(page, localizationWorkbench.PreviewChoice, choiceLine);
        }
        foreach (var line in page.Lines)
        {
            if (line.IsChoice && line.SourceLineIndex == choiceLine && (!nativeWorldChoice || dialogue.CanConfirm))
            {
                UiRect? artworkPointer = !style.HasPanel && DialogueField is not null ? DialoguePresentation.FieldArtworkChoicePointer(dialogue, scriptWindow, page, choiceLine - translatedRowOffset, viewport) : null;
                uiCanvas!.MenuPointer(artworkPointer ?? new UiRect(position.X, position.Y, DialogueLayout.ChoiceIndent(lineHeight) - DialogueLayout.ChoicePointerGap, lineHeight));
                if (focused && dialogue.CanConfirm && !authoringPreview && presentation.Pager.PresentChoiceCursor(selectedRow))
                {
                    fieldAudio?.PlayUiSound(MenuSound.Move);
                }
            }
            foreach (var run in line.Runs)
            {
                float alpha = run.Run.Blink ? DialogueBlink.Opacity(seconds) : 1;
                string visibleText = ButtonPrompt.VisibleText(run.Run, ref remaining);
                Vector2 runPosition = position + new Vector2(run.X * scale, 0);
                if (run.Run.Icon is int icon)
                {
                    if (visibleText.Length > 0)
                    {
                        uiCanvas!.DrawDialogueIcon(icon, runPosition, lineHeight, run.Run.Color * alpha, textClip);
                    }
                }
                else if (run.Run.IsButton)
                {
                    ButtonPrompt.Draw(batch, pixel, text, visibleText, fontSize, runPosition, lineHeight, alpha, family, bounds, uiCanvas);
                }
                else
                {
                    if (!DrawNativeDialogueText(visibleText, runPosition, scale, run.Run.Color * alpha, textClip))
                    {
                        text.DrawLine(batch, visibleText, fontSize, runPosition, run.Run.Color * alpha, family);
                    }
                }
            }
            position.Y += lineHeight;
        }
    }

    private void DrawTimerUi(Rectangle bounds, NativeExamTimerState timer)
    {
        if (timerUi is null)
        {
            var root = new UiAnchorPanel();
            timerUiText = new UiLabel { FontSize = 10, HorizontalAlignment = UiAlignment.Start, VerticalAlignment = UiAlignment.Start };
            root.Children.Add(timerUiText);
            timerUi = new UiView(root) { DesignWidth = 320, DesignHeight = 240 };
        }
        string displayed = timer.FieldDisplayText();
        var anchors = new UiAnchors(timer.DisplayX / 320f, timer.DisplayY / 240f, timer.DisplayX / 320f + 0.5f, timer.DisplayY / 240f + 0.1f);
        if (timerUiText!.Text != displayed || timerUiText.Anchors != anchors)
        {
            timerUiText.Text = displayed;
            timerUiText.Anchors = anchors;
            timerUi.InvalidateLayout();
        }
        timerUi.Resize(bounds.Width, bounds.Height);
        timerUi.Draw(uiCanvas!, CreateUiTheme(10));
    }
}
