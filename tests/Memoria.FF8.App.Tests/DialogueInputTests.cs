using System.Buffers.Binary;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class DialogueInputTests
{
    [Theory]
    [InlineData(Keys.X)]
    [InlineData(Keys.C)]
    [InlineData(Keys.S)]
    public void Field_button_reveals_the_displayed_message_once_and_a_fresh_press_closes_it(Keys key)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        session.InitializeNewGameCharacterVitals(assets.ReadNewGameCharacterVitals());
        session.InitializeNewGameEconomy(assets.ReadNewGameEconomy());
        session.InitializeNewGameInputConfiguration(assets.ReadNewGameInputConfiguration());
        EventEngine engine = new(session);
        engine.LoadField(600, TwoMessages(), ["A{End}", new string('B', 100) + "{End}"], nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En);
        for (int frame = 0; frame < 12; frame++)
        {
            engine.Step();
        }
        Assert.Equal(0, engine.CurrentDialogue!.MessageId);
        Assert.True(engine.CurrentDialogue.NativeWindow!.Text!.Ready);

        KeyboardInput keyboard = new();
        keyboard.Read(default, true);
        FieldDialogueInput router = new();
        DialoguePager pager = new();
        DialogueVisualPage Page(string text) => Assert.Single(DialogueLayout.Create(DialogueTextFormatter.Parse(text), engine.CurrentDialogue!, null, 10, value => value.Length));
        DialogueVisualPage page = Page("Переведённая реплика.");
        pager.UpdateReveal(TimeSpan.FromSeconds(0.1), page, 1);
        Assert.Equal(1, pager.VisibleCharacters);
        int selectedChoice = 0;

        void Sample(bool down)
        {
            InputFrame input = keyboard.Read(down ? new KeyboardState(key) : default, true);
            var routed = router.Route(engine.CurrentDialogue, hasAutomaticDialogue: true, input, keyboard.HeldFieldButtons, _ => pager.RevealCurrentPage(page), ref selectedChoice, "");
            Assert.True(engine.Apply(new(PlayerActionKind.FieldButtons, routed.HeldButtons)).Accepted);
            if (routed.Action is { } action)
            {
                Assert.True(engine.Apply(action).Accepted);
            }
            engine.Step();
        }

        Sample(true);
        Assert.True(pager.IsPageRevealed(page));
        Assert.Empty(engine.DialogueOutcomes);
        Sample(true);
        Assert.Empty(engine.DialogueOutcomes);
        Assert.Equal<ushort?>(0, engine.ButtonInput!.Pressed);

        Sample(false);
        Sample(true);
        Assert.Equal(0, Assert.Single(engine.DialogueOutcomes).MessageId);
        for (int frame = 0; frame < 8 && engine.CurrentDialogue?.MessageId != 1; frame++)
        {
            Sample(true);
        }
        Assert.Equal(1, engine.CurrentDialogue!.MessageId);
        Assert.Single(engine.DialogueOutcomes);

        pager = new();
        page = Page("Короткая реплика.");
        Sample(false);
        Sample(true);
        Assert.True(pager.IsPageRevealed(page));
        Assert.Single(engine.DialogueOutcomes);
        Assert.False(engine.CurrentDialogue!.NativeWindow!.Text!.Ready);
        Sample(false);
        Sample(true);
        Assert.Equal(new[] { 0, 1 }, engine.DialogueOutcomes.Select(outcome => outcome.MessageId));
        Assert.Null(engine.LastFault);
    }

    private static byte[] TwoMessages()
    {
        int[] operations = [(int)Jsm.Opcode.LBL << 24, (int)Jsm.Opcode.RET << 24 | 8, (int)Jsm.Opcode.LBL << 24 | 1,
            (int)Jsm.Opcode.PSHN_L << 24, (int)Jsm.Opcode.PSHN_L << 24, (int)Jsm.Opcode.MESW,
            (int)Jsm.Opcode.PSHN_L << 24, (int)Jsm.Opcode.PSHN_L << 24 | 1, (int)Jsm.Opcode.MESW,
            (int)Jsm.Opcode.HALT, (int)Jsm.Opcode.RET << 24 | 8];
        const int operationsOffset = 16;
        byte[] program = new byte[operationsOffset + operations.Length * sizeof(int)];
        program[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(program.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(program.AsSpan(6), operationsOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(program.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(program.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(program.AsSpan(14), (ushort)operations.Length);
        for (int i = 0; i < operations.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(program.AsSpan(operationsOffset + i * sizeof(int)), operations[i]);
        }
        return program;
    }

    [Fact]
    public void Confirmed_choice_keeps_its_cursor_until_the_physical_window_closes_and_a_new_opening_resets_it()
    {
        var window = new NativeDialogueWindowState(1, 4096, 0);
        DialogueState dialogue = new(0, 10, "Choose{Line}First{Line}Second", 0, 0, FirstChoice: 1, LastChoice: 2, InitialChoice: 1, NativeWindow: window);
        DialogueState? presented = null;
        int selected = 0;
        string name = "";
        DialoguePresentation.UpdateDraft(dialogue, ref presented, null, ref selected, ref name, "Squall");
        Assert.Equal(1, selected);
        DialoguePresentation.ResolveInput(dialogue, new InputFrame(0, 0, false, false, false, false, MenuVertical: 1), ref selected, name);
        Assert.Equal(new PlayerAction(PlayerActionKind.Choose, 2), DialoguePresentation.ResolveInput(dialogue, new InputFrame(0, 0, true, false, false, false), ref selected, name));
        DialogueState closing = dialogue with { CanConfirm = false };
        window.Delta = -512;
        for (int progress = 4096; progress > 0; progress -= 512)
        {
            window.Progress = progress;
            DialoguePresentation.UpdateDraft(closing, ref presented, null, ref selected, ref name, "Squall");
            Assert.Equal(2, selected);
            Assert.Null(DialoguePresentation.ResolveInput(closing, new InputFrame(0, 0, false, false, false, false, MenuVertical: -1), ref selected, name));
        }
        DialogueState reopened = dialogue with { NativeWindow = new NativeDialogueWindowState(1, 4096, 0) };
        DialoguePresentation.UpdateDraft(reopened, ref presented, null, ref selected, ref name, "Squall");
        Assert.Equal(1, selected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4)]
    public void Choice_selection_is_valid_before_input_and_after_restoring_an_out_of_range_draft(int previous)
    {
        DialogueState dialogue = new(6, -1, "Who will draw?{Line}Don't draw{Line}Squall{Line}Irvine", 0, 0, FirstChoice: 1, LastChoice: 3, InitialChoice: 2, CancelChoice: 1);
        Assert.Equal(2, DialoguePresentation.ResolveSelection(dialogue, previous));
        Assert.Equal(2, DialoguePresentation.ResolveDraft(dialogue, new DialogueDraft(6, -1, previous, ""), "").Selection);
        int selected = previous;
        Assert.Equal(new PlayerAction(PlayerActionKind.Choose, 2), DialoguePresentation.ResolveInput(dialogue, new InputFrame(0, 0, true, false, false, false), ref selected, ""));
        Assert.Equal(2, selected);
        foreach (bool native in new[] { false, true })
        {
            DialogueDocument document = DialogueTextFormatter.Parse(dialogue.Text, originalCompatible: native);
            var pages = native ? DialogueLayout.CreateNative(document, dialogue, null, 10, text => text.Length) : DialogueLayout.Create(document, dialogue, null, 10, text => text.Length);
            DialogueVisualPage page = Assert.Single(pages);
            Assert.Contains(page.Lines, line => line.IsChoice && line.SourceLineIndex == DialoguePresentation.ResolveSelection(dialogue, previous));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Cancel_moves_to_the_authored_row_and_waits_for_confirm(int cancelChoice)
    {
        DialogueState dialogue = new(0, 10, "Choose", 0, 0, FirstChoice: 1, LastChoice: 3, InitialChoice: 1, CancelChoice: cancelChoice);
        int selected = 1;
        InputFrame cancel = new(0, 0, false, true, false, false);

        Assert.Null(DialoguePresentation.ResolveInput(dialogue, cancel, ref selected, ""));
        Assert.Equal(cancelChoice, selected);
        Assert.Null(DialoguePresentation.ResolveInput(dialogue, cancel, ref selected, ""));
        Assert.Equal(cancelChoice, selected);

        PlayerAction? action = DialoguePresentation.ResolveInput(dialogue, new InputFrame(0, 0, true, false, false, false), ref selected, "");
        Assert.Equal(new PlayerAction(PlayerActionKind.Choose, cancelChoice), action);
    }

    [Fact]
    public void Choice_without_cancel_row_ignores_cancel_and_still_allows_navigation()
    {
        DialogueState dialogue = new(0, 10, "Choose", 0, 0, FirstChoice: 3, LastChoice: 6);
        int selected = 4;
        Assert.Null(DialoguePresentation.ResolveInput(dialogue, new InputFrame(0, 0, false, true, false, false), ref selected, ""));
        Assert.Equal(4, selected);
        Assert.Null(DialoguePresentation.ResolveInput(dialogue, new InputFrame(0, 0, false, false, false, false, MenuVertical: 1), ref selected, ""));
        Assert.Equal(5, selected);
    }

    [Fact]
    public void Player_can_move_away_from_cancel_row_before_confirming()
    {
        DialogueState dialogue = new(0, 10, "Choose", 0, 0, FirstChoice: 1, LastChoice: 3, CancelChoice: 3);
        int selected = 1;
        Assert.Null(DialoguePresentation.ResolveInput(dialogue, new InputFrame(0, 0, false, true, false, false), ref selected, ""));
        Assert.Null(DialoguePresentation.ResolveInput(dialogue, new InputFrame(0, 0, false, false, false, false, MenuVertical: -1), ref selected, ""));
        Assert.Equal(new PlayerAction(PlayerActionKind.Choose, 2), DialoguePresentation.ResolveInput(dialogue, new InputFrame(0, 0, true, false, false, false), ref selected, ""));
    }

    [Fact]
    public void Confirm_takes_priority_over_simultaneous_cancel()
    {
        DialogueState dialogue = new(0, 10, "Choose", 0, 0, FirstChoice: 1, LastChoice: 3, CancelChoice: 3);
        int selected = 2;
        Assert.Equal(new PlayerAction(PlayerActionKind.Choose, 2), DialoguePresentation.ResolveInput(dialogue, new InputFrame(0, 0, true, true, false, false), ref selected, ""));
    }

    [Fact]
    public void Plain_messages_keep_cancel_and_name_prompts_require_confirm()
    {
        DialogueState dialogue = new(0, 10, "Message", 0, 0);
        int selected = 0;
        InputFrame cancel = new(0, 0, false, true, false, false);
        Assert.Equal(new PlayerAction(PlayerActionKind.Cancel), DialoguePresentation.ResolveInput(dialogue, cancel, ref selected, ""));
        Assert.Null(DialoguePresentation.ResolveInput(dialogue with { IsNamePrompt = true }, cancel, ref selected, "Squall"));
        Assert.Null(DialoguePresentation.ResolveInput(dialogue with { CanConfirm = false }, cancel, ref selected, ""));
    }
}
