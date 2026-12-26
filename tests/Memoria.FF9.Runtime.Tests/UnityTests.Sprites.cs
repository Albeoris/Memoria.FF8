using System.Numerics;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private static void TestSpriteClock()
    {
        foreach (int rate in new[] { -127, -33, -16, -9, -1, 0, 7, 16, 29, 100 })
        {
            FieldState state = new();
            state.SetSprite(0, new ModelEffect(130, 1, 0, 0), frameCount: 4);
            state.SetSprite(0, new ModelEffect(160, rate, 0, 0));
            int phase = 0;
            for (int tick = 1; tick < 100; tick++)
            {
                state.Frame = tick;
                Require(state.SpritePhase(0) == phase, "positive and negative sprite rate boundaries");
                phase += rate;
                if (phase < 0)
                {
                    phase = 48;
                }
                else if (phase >= 64)
                {
                    phase = 0;
                }
            }
        }
        FieldState previous = new() { Frame = 11 };
        previous.SpriteClocks[0] = new FieldSpriteClock(1, 0);
        previous.Sprites[160] = new ModelEffect(160, -9, 0, 0);
        Require(previous.SpritePhase(0, 4) == 21, "older clocks take the frame count from the selected sequence");
    }

    private static void TestInstalledSprites(Ff9Resources resources)
    {
        FieldResources crystal = resources.LoadField(2929);
        Require(crystal.SpriteProjection is { PositionScale: 0.9925f, AngleDivisor: 2 } && resources.ReadFieldSps(crystal.BackgroundId!, 980).Frames.Length == 124, "projected sprite plane and installed motion");
        FieldResources chamber = resources.LoadField(2553);
        Require(chamber.SpriteProjection == null && chamber.SuppressesSprite(464) && chamber.SuppressesSprite(467) && chamber.SuppressesSprite(506) &&
            chamber.SuppressesSprite(510) && !chamber.SuppressesSprite(992) && !crystal.SuppressesSprite(464), "suppressed sprite references and adjacent active effects");
        foreach (int id in new[] { 911, 1911, 50 })
        {
            FieldResources field = resources.LoadField(id);
            bool reset = id != 50;
            Require(field.RequiresSpritePositionTarget == reset && field.ResetsSpriteTransform(33) == reset && field.ResetsSpriteTransform(34) == reset && !field.ResetsSpriteTransform(35), "sprite transform reset selectors");
            FieldState state = new() { Map = id };
            state.SetSprite(0, new ModelEffect(135, 8, 9, 10), field);
            Require((state.SpriteVector(0, 135) == Vector3.Zero) == reset, "position before first load");
            state.SetSprite(0, new ModelEffect(130, reset ? 33 : 43, 0, 0), field);
            state.SetSprite(0, new ModelEffect(135, 1, 2, 3), field);
            state.SetSprite(0, new ModelEffect(140, 400, 0, 0), field);
            state.SetSprite(0, new ModelEffect(145, 128, 0, 0), field);
            state.SetSprite(0, new ModelEffect(150, 8, 12, 0), field);
            state.SetSprite(0, new ModelEffect(130, -1, 0, 0), field);
            Require((state.SpriteVector(0, 135) == Vector3.Zero) == reset && (state.SpriteVector(0, 140) == Vector3.Zero) == reset &&
                state.SpriteValue(0, 145, 4096).A == (reset ? 4096 : 128) && state.SpriteValue(0, 150, -1).A == -1, "clear detaches the bone and resets selected transforms");
        }

        Ff9Session session = Ff9Session.NewGame(resources);
        MovementTests.Commands(session, [
            0xda, 0, 0, 129, 50, 0, 0, 0, 0,
            0xda, 0, 1, 130, 43, 0, 0, 0, 0,
            0xb3, 0, 1, 155, 255, 255, 0, 0, 0, 0,
            0xb3, 0, 1, 160, 247, 255, 0, 0, 0, 0, 4]).Tick();
        FieldState scene = session.State;
        Require(scene.SpriteMap == 50 && scene.SpriteClocks[1].FrameCount == 14 && scene.SpriteValue(1, 155).A == 255, "byte and word sprite commands share the installed table");
        scene.Frame += 2;
        session.Progress.Ticks += 2;
        Ff9Session restored = Ff9Session.Restore(resources, session.Capture());
        Require(restored.State.SpritePhase(1) == 208, "sprite wrap restored at the last frame");
        MovementTests.Commands(restored, [0xda, 0, 1, 160, 17, 0, 0, 0, 0, 4]).Tick();
        restored.State.Frame += 3;
        restored.Progress.Ticks += 3;
        Require(restored.State.SpritePhase(1) == 0, "sprite rate change after restore preserves the phase and discards forward overflow");
    }
}
