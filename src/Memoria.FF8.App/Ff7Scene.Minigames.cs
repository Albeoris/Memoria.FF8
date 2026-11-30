using Memoria.FF7.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private ushort ReadMinigameHeldInput()
    {
        ushort input = Ff7ControlButtons.FromShared(sharedInput.HeldFieldButtons);
        input |= semanticInput.Horizontal < 0 ? (ushort)0x8000 : semanticInput.Horizontal > 0 ? (ushort)0x2000 : (ushort)0;
        input |= semanticInput.Vertical < 0 ? (ushort)0x1000 : semanticInput.Vertical > 0 ? (ushort)0x4000 : (ushort)0;
        return input;
    }

    private void AdvanceMinigameCallbacks<T>(GameTime time, Ff7Session session, T owner, Func<Ff7Session, T?> readOwner, Action submitInput, Action? consumePressed = null, bool ensureMixedBattle = false, bool stopOnAutoPlayPause = false) where T : class
    {
        session.AdvanceClock(time.ElapsedGameTime);
        Ff7FieldTiming.Advance(sharedClock, TimeSpan.FromSeconds(Math.Min(time.ElapsedGameTime.TotalSeconds, 0.25)), TimingScene, RequiresRealTimeFieldInput, Advance, ref tickRemainder);
        UpdateAudio();

        bool Advance()
        {
            if (autoPlay?.Running == true && !autoPlay.Paused)
            {
                AdvanceAutoPlay();
                if (stopOnAutoPlayPause && (error is not null || autoPlay.Paused))
                {
                    return false;
                }
            }
            else
            {
                submitInput();
                AdvanceFieldTick();
            }
            consumePressed?.Invoke();
            if (ReferenceEquals(readOwner(session), owner))
            {
                return error is null;
            }
            if (ensureMixedBattle && session.Battle is { } battle)
            {
                EnsureMixedBattle(battle);
            }
            pendingPressedKeys = 0;
            heldKeys = Ff7ControlButtons.FromShared(sharedInput.HeldFieldButtons);
            tickRemainder = 0;
            autoPlay?.ResetIdleDeadline();
            RememberReportCheckpoint();
            return false;
        }
    }
}
