using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class QuadMistPointerTests
{
    [Theory]
    [InlineData(960, 672)]
    [InlineData(1280, 720)]
    public void MouseSelectsCopiesDragsToFreeCellsAndChoosesOnlyLegalTargetsAndPrizes(int width, int height)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX card resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Progress.AddItem(512, 5);
        session.Progress.AddItem(522, 2);
        session.Progress.CardCollection.Wins = 1;
        QuadMistMatch match = QuadMistMatch.Open(session.Progress, resources.CardRules, 0);
        session.State.QuadMist = match;
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(width, height);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        long frame = 0;
        Draw();
        Click(195, 205);
        Assert.Equal(10, match.Cursor);
        Assert.Empty(match.Selection);
        Click(1224, 589);
        Assert.Equal(1, match.Offset);
        Click(1000, 340, Ff9Session.ConfirmButton);
        Assert.Equal([6], match.Selection);
        Click(129, 205);
        Click(1000, 340);
        Click(933, 753);
        Assert.Equal([0], match.Selection);

        for (int step = 0; step < 100 && match.Phase != QuadMistPhase.Coin; step++)
        {
            match.Handle(match.NextButton(session.Progress), session.Progress, resources.CardRules);
        }
        Assert.Equal(QuadMistPhase.Coin, match.Phase);
        match.Phase = QuadMistPhase.Hand;
        match.PlayerTurn = true;
        match.Delay = 0;
        match.HandSlot = 0;
        Array.Fill(match.Board, QuadMistMatch.Empty);
        match.Board[0] = 1;
        match.Board[1] = 5;
        match.Board[6] = 6;
        match.Pieces[0] = match.Pieces[0] with { Arrows = 5 };
        match.Pieces[5] = match.Pieces[5] with { Arrows = 16 };
        match.Pieces[6] = match.Pieces[6] with { Arrows = 64 };
        Draw();
        Mouse(1300, 125, true);
        Mouse(855, 425, false);
        session.Tick();
        Assert.Equal(QuadMistPhase.Hand, match.Phase);
        Assert.Equal(6, match.Board[6]);
        Mouse(1300, 125, true);
        Mouse(656, 425, true);
        session.Tick();
        Draw();
        Mouse(656, 425, false);
        session.Tick();
        Assert.Equal(0, match.Board[5]);
        Assert.Equal(QuadMistPhase.Target, match.Phase);
        WaitFor(QuadMistPhase.Target);
        Click(858, 136);
        Assert.Equal(2, match.Cursor);
        Assert.Equal(QuadMistPhase.Target, match.Phase);
        RestoreFrame();
        Click(855, 425);
        Assert.Equal(QuadMistPhase.Battle, match.Phase);
        Assert.Equal(6, match.Defender);

        match.Board = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, -1, -1, -1, -1, -1, -1];
        match.Red = [false, false, false, false, false, false, true, true, false, true];
        match.Defender = -1;
        match.Delay = 0;
        session.Tick();
        Assert.Equal(QuadMistPhase.Score, match.Phase);
        Draw();
        Click(768, 551);
        Assert.Equal(QuadMistPhase.ReturnHands, match.Phase);
        session.Tick();
        RestoreFrame();
        WaitFor(QuadMistPhase.ReturnHands);
        Assert.Equal(QuadMistPhase.Prize, match.Phase);
        // The highlighted card is in front of the second card. Click its exposed left edge.
        Click(100, 311);
        Assert.Equal(QuadMistPhase.Prize, match.Phase);
        Assert.Equal(5, match.Cursor);
        Click(175, 626);
        Assert.Equal(8, match.Cursor);
        Click(175, 626);
        Assert.Equal([8], match.Transferred);
        Assert.Equal(8, session.Progress.Cards.Count);
        session.Tick();
        RestoreFrame();
        WaitFor(QuadMistPhase.Transfer);
        Click(770, 550);
        session.Tick();
        RestoreFrame();
        WaitFor(QuadMistPhase.ReturnPrize);
        Assert.Equal(QuadMistPhase.Rematch, match.Phase);
        Assert.Equal(8, session.Progress.Cards.Count);

        void WaitFor(QuadMistPhase phase)
        {
            for (int i = 0; i < 32 && match.Phase == phase && match.Delay != 0; i++)
            {
                session.Tick();
            }
            Draw();
        }

        void Mouse(int x, int y, bool down)
        {
            float scale = Math.Min(width / 1543f, height / 1080f);
            int px = (int)Math.Round(width / 2f + (x - 771.5f) * scale);
            int py = (int)Math.Round(height / 2f + (y - 540) * scale);
            MouseState mouse = new(px, py, 0, down ? ButtonState.Pressed : ButtonState.Released, default, default, default, default);
            scene.SampleQuadMist(match, new HostMenuInput(keyboard, default, default, default, mouse, true, ++frame, 0), target.Bounds);
        }

        void Click(int x, int y, int buttons = 0)
        {
            Mouse(x, y, true);
            Mouse(x, y, false);
            session.Tick(new FieldInput(buttons));
            Draw();
        }

        void RestoreFrame()
        {
            Draw();
            Color[] before = GpuTestDevice.Read(target);
            session = Ff9Session.Restore(resources, session.Capture());
            match = session.State.QuadMist!;
            Draw();
            Assert.True(before.AsSpan().SequenceEqual(GpuTestDevice.Read(target)));
        }

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
        }
    }
}
