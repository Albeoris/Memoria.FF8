using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public int EscapeCount { get; set; }
}

public sealed partial class BattleUnit
{
    internal bool RunningAway { get; set; }
    internal int EscapeDistance { get; set; }

    internal bool CanEscape => Active && IsPlayer && Alive && !Has(BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Zombie | BattleCondition.Stop | BattleCondition.Sleep | BattleCondition.Freeze | BattleCondition.Jump);
}

public sealed partial class Ff9Battle
{
    private const int EscapePhase = 5;
    private const int EscapeButtons = 0xC00;
    private int _escapeHold;
    private bool _escapeHeld;
    private bool _escapeQueued;
    private bool _flee;
    private int _escapeFade = 32;

    private bool EscapeAllowed()
    {
        if (Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoEscape))
        {
            FollowMessage(4);
            return false;
        }
        return Units.Any(unit => unit.CanEscape);
    }

    private void CheckEscape(int held)
    {
        if (Phase != ActivePhase || _escapeQueued)
        {
            return;
        }

        bool trying = (held & EscapeButtons) == EscapeButtons;
        if (trying || _escapeHeld)
        {
            _escapeHeld = trying;
            foreach (BattleUnit unit in Units)
            {
                unit.RunningAway = trying && unit.CanEscape;
            }
        }
        if (!trying)
        {
            _escapeHold = 0;
            return;
        }

        _escapeHold += Ff9Session.FieldTicksPerBattleTick;
        if (_escapeHold <= Ff9Session.FieldTicksPerSecond)
        {
            return;
        }
        _escapeHold = 0;
        if (!EscapeAllowed() || WaitingForInput)
        {
            return;
        }
        int players = AverageLevel(true);
        int enemies = AverageLevel(false);
        int chance = 200 / enemies * players / 16;
        // CheckEscape precedes TickCommand. The outgoing command has already
        // finished at its exclusive end, before the next enemy can take over.
        _escapeQueued = chance > _random.Word() % 100 && (_currentCommand == null || Unit(_currentCommand.Value.Slot).IsPlayer || CurrentTiming?.End <= Frame);

        int AverageLevel(bool players)
        {
            int sum = 0;
            int count = 0;
            foreach (BattleUnit unit in Units)
            {
                if (unit.Active && unit.IsPlayer == players)
                {
                    sum += unit.Level;
                    count++;
                }
            }
            return Math.Max(1, sum / Math.Max(1, count));
        }
    }

    private void Flee(Command command)
    {
        if (Phase == ActivePhase && EscapeAllowed())
        {
            _escapeQueued = true;
            _flee = true;
        }
        Record(command, 57, missed: !_flee);
    }

    private void BeginEscape()
    {
        _escapeQueued = false;
        if (Phase != ActivePhase || !Units.Any(unit => unit.CanEscape))
        {
            return;
        }

        Phase = EscapePhase;
        CancelCommands();
        _progress.EscapeCount++;
        foreach (BattleUnit unit in Units)
        {
            if (unit.CanEscape && !unit.RunningAway)
            {
                unit.RunningAway = true;
                unit.AnimationFrame = 0;
            }
        }
    }

    private void TickEscape()
    {
        foreach (BattleUnit unit in Units)
        {
            if (!unit.CanEscape)
            {
                continue;
            }

            unit.EscapeDistance += 100;
            unit.SequenceFade = _escapeFade;
            if (_escapeFade == 0)
            {
                unit.Hidden = true;
            }
            else if (_escapeFade == 32)
            {
                for (int sound = 2906; sound <= 2908; sound++)
                {
                    Sound?.Invoke(new FieldSound(0xd000, sound, 0, 128, 127));
                }
                _escapeFade -= 2;
            }
        }

        if (_escapeFade > 0)
        {
            _escapeFade -= 2;
            return;
        }
        if (Units.Any(unit => unit.Active && !unit.Alive && Falling(unit)))
        {
            return;
        }

        int amount = (Rewards.Gil + Units.Where(unit => unit.Active && !unit.IsPlayer).Sum(unit => unit.Monster!.Gil)) / 10;
        Rewards = !_flee && PartyHas(SupportAbility.FleeGil) ? BattleRewards.PayEscapeGil(_progress, Units, amount) : new BattleRewards();
        if (_flee)
        {
            int lost = Math.Min(amount, _progress.Gil);
            _progress.ChangeGil(-lost);
            FollowMessage(30, lost.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        StartResult(4);
    }
}
