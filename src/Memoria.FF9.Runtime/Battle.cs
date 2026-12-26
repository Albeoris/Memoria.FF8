using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

/// <summary>Logical battle clock, command queue and event interpreter for one installed formation.</summary>
public sealed partial class Ff9Battle : IEventHost, IBattleEventHost
{
    private const int ScriptPhase = 1;
    private const int ActivePhase = 4;
    private const int DefeatPhase = 7;
    private const int ClosePhase = 8;
    private const int NormalAtbRate = 10;

    public string CharacterName(PartyMember member) => _progress.CharacterName(Resources.Assets, member);

    private readonly GameProgress _progress;
    private readonly PartyCatalog _catalog;
    private readonly EventProgram _program;
    private readonly GameplayRandom _random;
    private readonly BattleUnit?[] _slots = new BattleUnit?[8];
    private readonly Queue<Command> _commands = [];
    private readonly List<BattleAction> _actions = [];
    private EventMachine _machine;
    private int _previousButtons;
    private int _previousX;
    private bool _inResult;
    private int? _pendingResult;
    private int? _messageOwner;
    private Command? _currentCommand;
    private BattleSequenceSignal? _sequence;
    private int _sequenceStart;
    private bool _initialized;
    private int _messageDuration;

    private readonly record struct Command(BattleActionKind Kind, int Slot, int TargetMask, int Ability, int SpellCommand = 0);

    public Ff9Battle(BattleResources resources, GameProgress progress, PartyCatalog catalog, byte[] globals, int? seed = null)
    {
        Resources = resources;
        Rig = new Ff9BattleEffectRig(resources.Assets);
        _progress = progress;
        _catalog = catalog;
        _program = EventProgram.Parse(resources.Script);
        _random = progress.Random;
        if (seed is int initial)
        {
            _random.State = (uint)initial;
        }

        _machine = new EventMachine(_program, this, globals, this);
        BattleSceneFlags flags = resources.Scene.Flags;
        Phase = flags.HasFlag(BattleSceneFlags.SpecialStart) ? ScriptPhase : ActivePhase;
        PatternIndex = ChoosePattern(resources.Scene.Patterns);
        bool ambush = flags.HasFlag(BattleSceneFlags.BackAttack);
        bool preemptive = false;
        if (Phase == ActivePhase && !ambush)
        {
            ambush = _random.Byte() < 24;
            preemptive = _random.Byte() < 16;
        }

        BattlePattern formation = resources.Scene.Patterns[PatternIndex];
        Rewards.AbilityPoints = checked((int)formation.AbilityPoints);

        if (progress.Party.Slots.Length != 4)
        {
            throw new InvalidDataException("A battle party must declare four slots.");
        }

        // A sparse field roster is packed into contiguous battle IDs.
        // The script's line number retains the original party position.
        int nextSlot = 0;
        for (int i = 0; i < 4; i++)
        {
            int member = progress.Party.Slots[i];
            if (member == -1)
            {
                continue;
            }

            if ((uint)member >= progress.Party.Members.Length)
            {
                throw new InvalidDataException($"Missing party member {member}.");
            }

            PartyMember player = progress.Party.Members[member];
            bool gauge = globals[16] != 0 && (player.Category & 16) == 0 && (player.Slot != 2 || globals[17] == 0);
            _slots[nextSlot] = new BattleUnit(nextSlot, i, player, catalog, ambush, gauge);
            nextSlot++;
        }

        if (nextSlot == 0)
        {
            throw new InvalidDataException("Battle requires at least one party member.");
        }

        for (int i = 0; i < formation.Spawns.Count; i++)
        {
            BattleSpawn spawn = formation.Spawns[i];
            _slots[i + 4] = new BattleUnit(i + 4, spawn, resources.Scene.Monsters[spawn.MonsterIndex]);
        }

        Units = Array.AsReadOnly(_slots.OfType<BattleUnit>().ToArray());
        Actions = _actions.AsReadOnly();
        // The enemy formation consumes its initial gauge rolls before the party.
        foreach (BattleUnit unit in Units.OrderBy(unit => unit.IsPlayer))
        {
            StartStatusTimers(unit, unit.Status);
            if (unit.MaxAtb <= 0)
            {
                throw new InvalidDataException($"Invalid ATB capacity in slot {unit.Slot}.");
            }

            if (unit.IsPlayer && (ambush || preemptive))
            {
                unit.Atb = ambush ? 0 : unit.MaxAtb - 1;
            }
            else
            {
                unit.Atb = _random.Word() % unit.MaxAtb;
                if (!unit.IsPlayer && preemptive && !ambush)
                {
                    unit.Atb = 0;
                }
            }
        }
    }

    public BattleResources Resources { get; }
    public int PatternIndex { get; }
    public BattleRewards Rewards { get; } = new();
    public int Camera { get; private set; }
    internal Ff9BattleEffectRig Rig { get; }
    internal BattlePerformance? Performance { get; private set; }
    public BattleCommandTiming? CurrentTiming => Performance?.Timing;
    public bool SequencePlaying => _sequence != null || CurrentTiming?.Kind == BattleActionKind.ScriptSequence || _commands.Any(command => command.Kind == BattleActionKind.ScriptSequence);
    public string? BattleMessage { get; private set; }
    public int? ScannedSlot { get; private set; }
    public Dictionary<int, int> MessageValues { get; } = [];
    public IReadOnlyList<BattleUnit> Units { get; }
    public IReadOnlyList<BattleAction> Actions { get; }
    public int ActiveMask => Units.Where(unit => unit.Active).Sum(unit => unit.Mask);
    public BattleActionKind SelectedAction { get; private set; } = BattleActionKind.Attack;
    public int Frame { get; private set; }
    public int Phase { get; private set; }
    public int Result { get; private set; }
    public bool Finished { get; private set; }
    public int? ReadySlot { get; private set; }
    public int SelectedTarget { get; private set; } = -1;
    public int SelectedAbility => ReadySlot is int slot && SelectedTarget >= 0
        ? SelectedAction switch
        {
            BattleActionKind.Item => FindRestorative(Unit(SelectedTarget)),
            BattleActionKind.Spell => FindSpell(Unit(slot)),
            BattleActionKind.Attack => _catalog.Commands[1].Ability,
            _ => -1
        }
        : -1;
    public string? Message { get; private set; }
    public ScreenFade? Fade { get; private set; }
    public int? NextMap { get; private set; }

    public FieldInput AutoPlayInput()
    {
        if ((_previousButtons & Ff9Session.ConfirmButton) != 0)
        {
            return default;
        }

        if (Message != null)
        {
            return new FieldInput(Ff9Session.ConfirmButton);
        }

        return ReadySlot is int slot ? PlanCommand(Unit(slot)) : default;
    }

    public void Tick(FieldInput input = default)
    {
        if (Finished)
        {
            return;
        }

        _progress.TickTimer();
        if (_messageDuration > 0 && --_messageDuration == 0)
        {
            BattleMessage = null;
            ScannedSlot = null;
        }

        int pressed = input.Buttons & ~_previousButtons;
        if (Message != null)
        {
            if ((pressed & Ff9Session.ConfirmButton) != 0)
            {
                Message = null;
                _messageOwner = null;
            }
        }
        else if (ReadySlot is int slot)
        {
            SelectCommand(Unit(slot), pressed, Math.Sign(input.X), Math.Sign(input.Z));
        }

        _previousButtons = input.Buttons;
        _previousX = Math.Sign(input.X);

        TickCommand();
        TickSequence();
        TickCamera();

        if (Phase == ActivePhase && !Units.Any(unit => unit.IsPlayer && unit.CanFight))
        {
            Phase = DefeatPhase;
        }

        _machine.Tick();
        if (!_initialized)
        {
            // Publish the loaded formation only after its actor initializers
            // have run. The root script can now inspect the actor masks.
            int initialized = 0;
            foreach (EventObject actor in _machine.Objects)
            {
                if (actor.BattleSlot >= 4 && actor.Tag != 0)
                {
                    initialized |= actor.ActorMask;
                }
            }

            _initialized = (initialized & ActiveMask & 240) == (ActiveMask & 240);
            Frame++;
            return;
        }

        if (Performance == null && !_inResult && _pendingResult is int result)
        {
            StartResult(result);
        }
        else if (Performance == null && Phase == DefeatPhase)
        {
            StartResult(Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoGameOver) ? 3 : 6);
        }
        else if (Phase == ActivePhase)
        {
            if (Performance == null)
            {
                CheckDefeatedEnemies();
            }
            if (Phase == ActivePhase)
            {
                AdvanceGauges();
            }
        }

        Frame++;
    }

    private void TickSequence()
    {
        if (_sequence is not BattleSequenceSignal signal)
        {
            return;
        }

        int frame = Frame - _sequenceStart;
        if (frame == signal.TriggerFrame)
        {
            switch (signal.Callback)
            {
                case 112:
                    _machine.Globals[199] |= 16;
                    break;
                default:
                    throw new NotSupportedException($"Unsupported battle sequence callback {signal.Callback}.");
            }
        }

        if (frame >= signal.FinishFrame)
        {
            _sequence = null;
        }
    }

    private void CheckDefeatedEnemies()
    {
        bool defeated = true;
        foreach (BattleUnit enemy in Units.Where(unit => !unit.IsPlayer))
        {
            if (enemy.Alive || _machine.Objects.Any(actor => actor.BattleSlot == enemy.Slot && actor.Level <= 2) ||
                _commands.Any(command => command.Slot == enemy.Slot && command.Kind == BattleActionKind.Death))
            {
                defeated = false;
                continue;
            }

            RegisterBonus(enemy);
        }

        if (defeated)
        {
            StartResult(1);
        }
    }

    private void RegisterBonus(BattleUnit enemy)
    {
        if (!enemy.BonusRegistered && enemy.Monster != null)
        {
            Rewards.Register(enemy.Monster, _random);
            enemy.BonusRegistered = true;
        }
    }

    private void StartResult(int result)
    {
        Result = result == 2 ? 1 : result;
        Phase = ClosePhase;
        _pendingResult = null;
        CancelCommands();
        foreach (BattleUnit unit in Units)
        {
            unit.Commit();
        }

        if (Resources.Scene.Flags.HasFlag(BattleSceneFlags.AfterEvent) && Result != 6)
        {
            _inResult = true;
            _machine = new EventMachine(_program, this, _machine.Globals, this);
        }
        else
        {
            if (Result == 1)
            {
                Rewards.Pay(_progress, _catalog, Units, _machine.Globals);
            }

            Finished = true;
        }
    }

    private void CancelCommands()
    {
        _commands.Clear();
        ReadySlot = null;
        SelectedTarget = -1;
        foreach (BattleUnit unit in Units)
        {
            unit.Queued = false;
        }
    }

    private void AdvanceGauges()
    {
        if (ReadySlot is int current && !Unit(current).CanAct)
        {
            ReadySlot = null;
        }

        foreach (BattleUnit unit in Units)
        {
            int rate = unit.Has(BattleCondition.Haste) ? NormalAtbRate * 3 / 2 : unit.Has(BattleCondition.Slow) ? NormalAtbRate * 2 / 3 : NormalAtbRate;
            TickStatuses(unit, rate);

            if (!unit.Charging || unit.Queued)
            {
                continue;
            }

            unit.Atb = Math.Min(unit.Atb + rate * 4, unit.MaxAtb);
            if (unit.Atb < unit.MaxAtb || !unit.CanAct)
            {
                continue;
            }

            if (!unit.IsPlayer)
            {
                unit.Queued = _machine.RequestBattleAction(unit.Slot, BattleEvent.Turn);
            }
            else if (ReadySlot == null)
            {
                ReadySlot = unit.Slot;
                SelectedAction = BattleActionKind.Attack;
                SelectedTarget = -1;
            }
        }

        if (ReadySlot == null)
        {
            SelectedTarget = -1;
        }
        else if (SelectedTarget < 0 || !IsSelectable(Unit(SelectedTarget)))
        {
            SelectedTarget = Units.FirstOrDefault(IsSelectable)?.Slot ?? -1;
        }
    }

    private void SelectCommand(BattleUnit unit, int pressed, int direction, int vertical)
    {
        SelectedAction = vertical switch
        {
            < 0 => BattleActionKind.Item,
            > 0 => BattleActionKind.Spell,
            _ => BattleActionKind.Attack
        };
        if (SelectedTarget < 0 || !IsSelectable(Unit(SelectedTarget)))
        {
            SelectedTarget = Units.FirstOrDefault(IsSelectable)?.Slot ?? -1;
        }

        if (direction != 0 && direction != _previousX)
        {
            int[] targets = Units.Where(IsSelectable).Select(candidate => candidate.Slot).ToArray();
            if (targets.Length > 0)
            {
                int index = Array.IndexOf(targets, SelectedTarget);
                SelectedTarget = targets[(index + direction + targets.Length) % targets.Length];
            }
        }

        if ((pressed & Ff9Session.CancelButton) != 0)
        {
            _commands.Enqueue(new Command(BattleActionKind.Defend, unit.Slot, unit.Mask, _catalog.Commands[4].Ability));
        }
        else if ((pressed & Ff9Session.ConfirmButton) != 0 && SelectedTarget >= 0 && IsSelectable(Unit(SelectedTarget)))
        {
            int ability = SelectedAbility;
            if (ability < 0)
            {
                return;
            }

            int mask = 1 << SelectedTarget;
            if (SelectedAction == BattleActionKind.Spell && (pressed & Ff9Session.SpecialButton) != 0 && _catalog.Abilities[ability].Cursor is >= 3 and <= 5)
            {
                bool ally = Unit(SelectedTarget).IsPlayer;
                foreach (BattleUnit target in Units)
                {
                    if (target.IsPlayer == ally && IsSelectable(target))
                    {
                        mask |= target.Mask;
                    }
                }
            }

            int spellCommand = SelectedAction == BattleActionKind.Spell ? FindAbilityCommand(unit, ability) : 0;
            Command command = new(SelectedAction, unit.Slot, mask, ability, spellCommand);
            _commands.Enqueue(command);
            if (spellCommand is 21 or 23 && unit.Mp >= _catalog.Abilities[ability].MpCost * 2)
            {
                _commands.Enqueue(command);
            }
        }
        else
        {
            return;
        }

        unit.Status &= ~(uint)BattleCondition.Defend;
        unit.Queued = true;
        ReadySlot = null;
    }

    private bool IsSelectable(BattleUnit candidate)
    {
        if (SelectedAction == BattleActionKind.Item)
        {
            return candidate.Active && candidate.Targetable && FindRestorative(candidate) >= 0;
        }
        if (SelectedAction == BattleActionKind.Spell && ReadySlot is int slot)
        {
            int spell = FindSpell(Unit(slot));
            if (spell < 0)
            {
                return false;
            }
            if (_catalog.Abilities[spell].Program == 10)
            {
                return candidate.Active && candidate.Targetable && candidate.Alive;
            }
        }
        return IsEnemyTarget(candidate);
    }

    private static bool IsEnemyTarget(BattleUnit candidate)
    {
        // Visibility and targetability are independent script properties.
        return candidate.Active && !candidate.IsPlayer && candidate.Targetable && candidate.Alive;
    }

    private BattleUnit Unit(int slot)
    {
        if ((uint)slot >= _slots.Length || _slots[slot] is not BattleUnit unit)
        {
            throw new InvalidDataException($"Inactive battle slot {slot}.");
        }

        return unit;
    }

    private int ChoosePattern(IReadOnlyList<BattlePattern> patterns)
    {
        int roll = _random.Range(100);
        for (int i = 0; i < patterns.Count; i++)
        {
            roll -= patterns[i].Rate;
            if (roll < 0)
            {
                return i;
            }
        }

        throw new InvalidDataException("Battle formation rates do not cover the selected percentage.");
    }
}
