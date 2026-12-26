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

    private readonly GameProgress _progress;
    private readonly EventProgram _program;
    private readonly Random _random;
    private readonly BattleUnit?[] _slots = new BattleUnit?[8];
    private readonly Queue<Command> _commands = [];
    private readonly List<BattleAction> _actions = [];
    private EventMachine _machine;
    private int _previousButtons;
    private int _previousX;
    private bool _inResult;
    private int? _pendingResult;
    private int? _messageOwner;

    private readonly record struct Command(BattleActionKind Kind, int Slot, int TargetMask, int Ability);

    public Ff9Battle(BattleResources resources, GameProgress progress, PartyCatalog catalog, byte[] globals, int? seed = null)
    {
        Resources = resources;
        _progress = progress;
        _program = EventProgram.Parse(resources.Script);
        _random = new Random(seed ?? unchecked((int)progress.Ticks));
        _machine = new EventMachine(_program, this, globals, this);
        Phase = resources.Scene.Flags.HasFlag(BattleSceneFlags.SpecialStart) ? ScriptPhase : ActivePhase;
        PatternIndex = ChoosePattern(resources.Scene.Patterns);
        BattlePattern formation = resources.Scene.Patterns[PatternIndex];

        if (progress.Party.Slots.Length != 4)
        {
            throw new InvalidDataException("A battle party must declare four slots.");
        }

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

            _slots[i] = new BattleUnit(i, progress.Party.Members[member], catalog);
        }

        if (!_slots.Any(unit => unit != null))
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
        foreach (BattleUnit unit in Units)
        {
            if (unit.MaxAtb <= 0)
            {
                throw new InvalidDataException($"Invalid ATB capacity in slot {unit.Slot}.");
            }

            unit.Atb = RandomWord() % unit.MaxAtb;
        }

        ActiveMask = Units.Sum(unit => unit.Mask);
    }

    public BattleResources Resources { get; }
    public int PatternIndex { get; }
    public IReadOnlyList<BattleUnit> Units { get; }
    public IReadOnlyList<BattleAction> Actions { get; }
    public int ActiveMask { get; }
    public int Frame { get; private set; }
    public int Phase { get; private set; }
    public int Result { get; private set; }
    public bool Finished { get; private set; }
    public int? ReadySlot { get; private set; }
    public int SelectedTarget { get; private set; } = -1;
    public string? Message { get; private set; }
    public ScreenFade? Fade { get; private set; }
    public int? NextMap { get; private set; }

    public FieldInput AutoPlayInput()
    {
        if ((Message != null || ReadySlot != null) && (_previousButtons & Ff9Session.ConfirmButton) == 0)
        {
            return new FieldInput(Ff9Session.ConfirmButton);
        }

        return default;
    }

    public void Tick(FieldInput input = default)
    {
        if (Finished)
        {
            return;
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
            SelectCommand(Unit(slot), pressed, Math.Sign(input.X));
        }

        _previousButtons = input.Buttons;
        _previousX = Math.Sign(input.X);

        if (_commands.TryDequeue(out Command command))
        {
            Resolve(command);
        }

        if (Phase == ActivePhase && !Units.Any(unit => unit.IsPlayer && unit.Alive))
        {
            Phase = DefeatPhase;
        }

        _machine.Tick();
        if (!_inResult && _pendingResult is int result)
        {
            StartResult(result);
        }
        else if (Phase == DefeatPhase)
        {
            StartResult(Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoGameOver) ? 3 : 6);
        }
        else if (Phase == ActivePhase)
        {
            AdvanceGauges();
        }

        Frame++;
    }

    private void StartResult(int result)
    {
        Result = result == 2 ? 1 : result;
        Phase = ClosePhase;
        _pendingResult = null;
        _commands.Clear();
        ReadySlot = null;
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
            Finished = true;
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
            if (!unit.CanAct || unit.Queued)
            {
                continue;
            }

            unit.Atb = Math.Min(unit.Atb + NormalAtbRate, unit.MaxAtb);
            if (unit.Atb < unit.MaxAtb)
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
                SelectedTarget = Units.FirstOrDefault(IsEnemyTarget)?.Slot ?? -1;
            }
        }
    }

    private void SelectCommand(BattleUnit unit, int pressed, int direction)
    {
        if (direction != 0 && direction != _previousX)
        {
            int[] targets = Units.Where(IsEnemyTarget).Select(candidate => candidate.Slot).ToArray();
            if (targets.Length > 0)
            {
                int index = Array.IndexOf(targets, SelectedTarget);
                SelectedTarget = targets[(index + direction + targets.Length) % targets.Length];
            }
        }

        if ((pressed & Ff9Session.CancelButton) != 0)
        {
            _commands.Enqueue(new Command(BattleActionKind.Defend, unit.Slot, unit.Mask, 0));
        }
        else if ((pressed & Ff9Session.ConfirmButton) != 0 && SelectedTarget >= 0 && IsEnemyTarget(Unit(SelectedTarget)))
        {
            _commands.Enqueue(new Command(BattleActionKind.Attack, unit.Slot, 1 << SelectedTarget, unit.Member!.Equipment[0]));
        }
        else
        {
            return;
        }

        unit.Queued = true;
        ReadySlot = null;
    }

    private static bool IsEnemyTarget(BattleUnit candidate)
    {
        return !candidate.IsPlayer && candidate.Targetable && candidate.Alive && !candidate.Hidden;
    }

    private BattleUnit Unit(int slot)
    {
        if ((uint)slot >= _slots.Length || _slots[slot] is not BattleUnit unit)
        {
            throw new InvalidDataException($"Inactive battle slot {slot}.");
        }

        return unit;
    }

    private int RandomWord() => _random.Next(65536);

    private int ChoosePattern(IReadOnlyList<BattlePattern> patterns)
    {
        if (patterns.Count == 1)
        {
            return 0;
        }

        int roll = _random.Next(100);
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
