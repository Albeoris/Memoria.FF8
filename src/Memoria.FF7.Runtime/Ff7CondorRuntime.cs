using Memoria.FF7.Events;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public enum Ff7CondorPhase
{
    Introduction,
    Deployment,
    StartConfirmation,
    Starting,
    CombatIntroduction,
    Combat,
    Overrun,
    Returning,
    Completed,
    Victory
}

public enum Ff7CondorMenu
{
    None,
    Recruit,
    Commands,
    Target,
    Rotate,
    Pause,
    Overview,
    SelectUnit
}

public enum Ff7CondorCommand
{
    None,
    Move,
    Remove,
    Rotate,
    Stop
}

public sealed record Ff7CondorChoice(int Type, int Cost, bool Available, Ff7CondorCommand Command)
{
    public int Slot { get; init; } = -1;
}

public sealed record Ff7CondorSnapshot(FieldHostRequest Request, int Attack, uint Funds, uint RandomSeed, long Tick, Ff7CondorPhase Phase, Ff7CondorUnitState[] Enemies, int NextEnemy, uint SpawnClock, ushort ClockFrames, ushort ClockMinutes, int IntroState, int Alpha, int FadeAcceleration, int CursorY, int MapY, int TextY, int MenuSelection, int OutcomeCounter, ushort PreviousInput)
{
    public Ff7CondorUnitState[] Allies { get; init; } = [];
    public Ff7CondorProjectile[] Projectiles { get; init; } = [];
    public int CursorX { get; init; } = 248;
    public int MapX { get; init; } = 96;
    public int Speed { get; init; } = 2;
    public int SelectedSlot { get; init; } = -1;
    public Ff7CondorMenu Menu { get; init; }
    public int RecruitFlags { get; init; }
    public int HeldFrames { get; init; }
    public int RecruitAngle { get; init; }
    public int RecruitTurn { get; init; }
    public int SavedDirection { get; init; }
    public bool Buying { get; init; }
    public bool SelectingTarget { get; init; }
    public bool Won { get; init; }
    public bool CommanderDefeated { get; init; }
    public uint Spent { get; init; }
    public int PausedX { get; init; }
    public int PausedY { get; init; }
}

public sealed record Ff7CondorFrame(Ff7CondorPhase Phase, uint Funds, IReadOnlyList<Ff7CondorUnitState> Enemies, int MenuSelection, int TextY, int Alpha, int MapY, bool CanAcknowledge)
{
    public IReadOnlyList<Ff7CondorUnitState> Allies { get; init; } = [];
    public IReadOnlyList<Ff7CondorProjectile> Projectiles { get; init; } = [];
    public long Tick { get; init; }
    public int Attack { get; init; }
    public int NextEnemy { get; init; }
    public int WaveSize { get; init; }
    public int Speed { get; init; }
    public int CursorX { get; init; }
    public int CursorY { get; init; }
    public int MapX { get; init; }
    public int DeploymentLine { get; init; }
    public int SelectedSlot { get; init; }
    public int HoverSlot { get; init; }
    public int HoverCount { get; init; }
    public bool Buying { get; init; }
    public bool CanPlace { get; init; }
    public bool CanTarget { get; init; }
    public Ff7CondorMenu Menu { get; init; }
    public IReadOnlyList<Ff7CondorChoice> Choices { get; init; } = [];
}

public sealed partial class Ff7CondorRuntime
{
    private readonly Ff7CondorResources resources;
    private readonly Ff7CondorGeometry.TerrainCell[] terrain;
    private readonly IReadOnlyList<Ff7CondorEnemyWave> wave;
    private readonly Ff7CondorUnitState?[] slots = new Ff7CondorUnitState?[40];
    private readonly List<Ff7CondorProjectile> projectiles = [];
    private readonly Ff7CondorUnitType?[] types = new Ff7CondorUnitType?[32];
    private Ff7CondorFrame? frame;
    private Ff7CondorSnapshot state;

    public Ff7CondorRuntime(Ff7CondorResources resources, FieldHostRequest request, int attack, uint funds, uint randomSeed, Ff7CondorSnapshot? restored = null, int recruitFlags = 0)
    {
        if (request.Command is not FieldMinigameCommand { Game: 3 } || (uint)attack >= Ff7CondorResources.AttackCount)
        {
            throw new NotSupportedException("The FFVII Condor module requires a native attack and departure owner.");
        }
        this.resources = resources;
        wave = resources.ReadWave(attack);
        terrain = resources.TerrainCells.Select(cell => Ff7CondorGeometry.ReadCell(cell.Span)).ToArray();
        state = restored ?? new(request, attack, funds, randomSeed, 0, Ff7CondorPhase.Introduction, [], 0, 0, 0, 0, 0, 0, 0, 96, 0, 96, 16, 0, 0) { RecruitFlags = recruitFlags & 3 };
        Restore(request, attack);
        state = state with { Allies = [], Enemies = [], Projectiles = [] };
    }

    internal static int AttackIndex(byte value) => value < Ff7CondorResources.AttackCount ? value : 0;

    public Ff7CondorResources Resources => resources;
    public FieldHostRequest Request => state.Request;
    public Ff7CondorPhase Phase => state.Phase;
    public uint Funds => state.Funds;
    public uint RandomSeed => state.RandomSeed;
    internal ushort PreviousInput => state.PreviousInput;
    internal int MenuSelection => state.MenuSelection;
    internal Ff7CondorMenu Menu => state.Menu;
    internal bool CanAcknowledge => Phase == Ff7CondorPhase.Overrun && state.TextY >= 64;
    internal int AllyCount => Count(0);
    internal int EnemyCount => Count(20);
    public byte NativeFieldResult => Finished ? (byte)(state.Won ? 0 : 1) : throw new InvalidOperationException("The FFVII Condor module has not returned.");
    public bool Finished => Phase == Ff7CondorPhase.Completed;
    public Ff7CondorFrame Frame => frame ??= CreateFrame();
    public string NativeProgress => $"{Phase}:{Menu}:{state.MenuSelection}:" + string.Join(';', slots.OfType<Ff7CondorUnitState>().Select(unit => $"{unit.Slot},{unit.PathIndex},{unit.X},{unit.Y},{unit.Hp}"));
    public Ff7CondorSnapshot Capture() => state with { Allies = Units(0), Enemies = Units(20), Projectiles = projectiles.ToArray() };

    private Ff7CondorUnitType Type(int type) => types[type] ??= resources.ReadUnitType(type);
    private Ff7CondorUnitState[] Units(int start) => slots.Skip(start).Take(20).OfType<Ff7CondorUnitState>().ToArray();

    private int Count(int start)
    {
        int count = 0;
        for (int i = start; i < start + 20; i++)
        {
            if (slots[i] is { Hp: > 0 })
            {
                count++;
            }
        }
        return count;
    }

    private ushort RollTint()
    {
        uint seed = unchecked(state.RandomSeed * 214013 + 2531011);
        state = state with { RandomSeed = seed };
        return (ushort)((seed >> 16) & 0x3FF);
    }

    public void Advance(ushort held, ushort pressed)
    {
        if (Finished)
        {
            return;
        }
        frame = null;
        state = state with { Tick = checked(state.Tick + 1), PreviousInput = held };
        switch (Phase)
        {
            case Ff7CondorPhase.Introduction:
            case Ff7CondorPhase.CombatIntroduction:
                AdvanceIntroduction();
                break;
            case Ff7CondorPhase.Deployment:
            case Ff7CondorPhase.Combat:
                HandleInput(held, pressed);
                if (Phase == Ff7CondorPhase.Combat && Menu == Ff7CondorMenu.None)
                {
                    AdvanceCombat();
                }
                break;
            case Ff7CondorPhase.StartConfirmation:
                if ((pressed & 0x40) != 0 || (pressed & 0x20) != 0 && state.MenuSelection != 0)
                {
                    state = state with { Phase = Ff7CondorPhase.Deployment };
                }
                else if ((pressed & 0x20) != 0)
                {
                    state = state with { Phase = Ff7CondorPhase.Starting };
                }
                else if ((pressed & 0x5000) is 0x1000 or 0x4000)
                {
                    state = state with { MenuSelection = 16 - state.MenuSelection };
                }
                break;
            case Ff7CondorPhase.Starting:
                foreach (Ff7CondorUnitState ally in Units(0))
                {
                    slots[ally.Slot] = ally with { Tint = RollTint() };
                }
                state = state with { Phase = Ff7CondorPhase.CombatIntroduction, IntroState = 0, CursorX = 248, CursorY = 96, MapX = 96, MapY = 0, TextY = 96, Speed = 2, HeldFrames = 0 };
                break;
            case Ff7CondorPhase.Victory:
            case Ff7CondorPhase.Overrun:
                bool victory = Phase == Ff7CondorPhase.Victory;
                int counter = state.OutcomeCounter + 1;
                int textY = Math.Min(64, state.TextY + 1);
                bool retire = victory ? counter > 360 : counter > 600 || textY >= 64 && (pressed & 0x60) != 0;
                state = state with { OutcomeCounter = counter, TextY = textY, Phase = retire ? Ff7CondorPhase.Returning : Phase };
                break;
            case Ff7CondorPhase.Returning:
                state = state with { Phase = Ff7CondorPhase.Completed };
                break;
        }
    }

    private void AdvanceIntroduction()
    {
        if (state.IntroState == 0)
        {
            state = state.Alpha < 128 ? state with { Alpha = Math.Min(128, state.Alpha + state.FadeAcceleration), FadeAcceleration = state.FadeAcceleration + 2 } : state with { IntroState = 1 };
            return;
        }
        if (state.IntroState == 1)
        {
            if (Phase == Ff7CondorPhase.Introduction)
            {
                state = state with { IntroState = 2 };
            }
            else
            {
                int textY = state.TextY - 2;
                state = state with { TextY = textY, IntroState = textY == -24 ? 2 : 1 };
            }
            return;
        }
        for (int index = 0; index < 3; index++)
        {
            int cursor = state.CursorY + 1;
            state = state with { CursorY = cursor, MapY = cursor > 104 ? state.MapY + 1 : state.MapY };
        }
        if (state.MapY >= 328)
        {
            state = state with { Phase = Phase == Ff7CondorPhase.Introduction ? Ff7CondorPhase.Deployment : Ff7CondorPhase.Combat };
        }
    }

    private void Restore(FieldHostRequest request, int attack)
    {
        if (state.Request != request || state.Attack != attack || state.Tick < 0 || !Enum.IsDefined(Phase) || !Enum.IsDefined(Menu) || state.Enemies is null || state.Allies is null || state.Projectiles is null)
        {
            throw new InvalidDataException("The FFVII Condor snapshot has invalid native execution ownership or state.");
        }
        if (state.Enemies.Length > 20 || state.Allies.Length > 20 || state.NextEnemy < state.Enemies.Length || state.NextEnemy > wave.Count || state.RecruitFlags is < 0 or > 3)
        {
            throw new InvalidDataException("The FFVII Condor snapshot has invalid unit or wave counts.");
        }
        if (state.IntroState is < 0 or > 2 || state.Alpha is < 0 or > 128 || state.FadeAcceleration < 0 || state.ClockFrames >= 3600 || state.Speed is < 1 or > 4 || state.OutcomeCounter < 0)
        {
            throw new InvalidDataException("The FFVII Condor snapshot has an invalid clock or introduction state.");
        }
        if (state.CursorX is < 0 or > 512 || state.CursorY is < 0 or > 1008 || state.MapX is < 0 or > 192 || state.MapY is < 0 or > 804 || state.HeldFrames is < 0 or > 16 || state.RecruitAngle is < 0 or >= 4096 || state.RecruitTurn is not (-48 or 0 or 48))
        {
            throw new InvalidDataException("The FFVII Condor cursor or recruitment ring is outside the battlefield.");
        }
        HashSet<int> spawned = [];
        foreach (Ff7CondorUnitState unit in state.Allies.Concat(state.Enemies))
        {
            if (unit is null || (uint)unit.Slot >= 40 || slots[unit.Slot] is not null || unit.Type > 19 || unit.Interval != Type(unit.Type).Interval || unit.Cell < -1 || unit.Cell >= terrain.Length || unit.TargetSlot is < -1 or >= 40 || unit.DuelSlot is < -1 or >= 40)
            {
                throw new InvalidDataException("The FFVII Condor snapshot has an invalid native unit.");
            }
            bool enemy = unit.Slot >= 20;
            int row = unit.WaveIndex < 0 && enemy ? unit.Slot - 20 : unit.WaveIndex;
            if (unit.DuelStage is < 0 or > 5 || unit.DuelSlot >= 0 && enemy == (unit.DuelSlot >= 20) || unit.Motion is < 0 or > 7 || unit.MotionFrames < -1 || unit.Direction is < 0 or > 4095 || unit.Delay < 0 || unit.Stun is < 0 or > 40 || unit.BehaviorMode is < 0 or > 4)
            {
                throw new InvalidDataException("The FFVII Condor unit has an invalid command or motion.");
            }
            if (enemy && (!spawned.Add(row) || row >= state.NextEnemy || unit.Type != wave[row].RowType || unit.Path != wave[row].Path && !(wave[row].Extra == 4 && unit.Path is 2 or 10) || unit.PathIndex < 0 || unit.PathIndex > resources.ReadPath(unit.Path).Count))
            {
                throw new InvalidDataException("The FFVII Condor enemy does not match its saved wave.");
            }
            if (enemy != state.Enemies.Contains(unit) || !enemy && !Roster().Contains((int)unit.Type) || unit.Cell >= 0 && !terrain[unit.Cell].Contains((short)(unit.X - 256), (short)(unit.Y - 512)))
            {
                throw new InvalidDataException("The FFVII Condor snapshot has an invalid native roster or position.");
            }
            int maximum = Type(unit.Type).Hp;
            if (unit.Hp == -1 && unit.MaxHp == -1 && enemy)
            {
                slots[unit.Slot] = unit with { Hp = maximum, MaxHp = maximum, WaveIndex = row, BehaviorMode = wave[row].Extra, Direction = Ff7CondorGeometry.Direction(unit.VelocityX, unit.VelocityY) & 4095, Delay = Type(unit.Type).Delay };
            }
            else if (unit.Hp < 0 || unit.Hp > maximum || unit.MaxHp != maximum)
            {
                throw new InvalidDataException("The FFVII Condor unit has invalid hit points.");
            }
            else
            {
                slots[unit.Slot] = unit;
            }
        }
        if (state.Projectiles.Any(p => p is null || p.Type is not (4 or 5 or 6 or 7 or 8 or 11 or 19) || p.Owner is < -1 or >= 40 || p.Explosion is < -1 or >= 64) || state.Projectiles.Count(p => p.Explosion < 0) > 29 || state.Projectiles.Count(p => p.Explosion >= 0) > 8)
        {
            throw new InvalidDataException("The FFVII Condor projectile has an invalid owner or native type.");
        }
        projectiles.AddRange(state.Projectiles);
        bool terminal = Phase is Ff7CondorPhase.Overrun or Ff7CondorPhase.Victory or Ff7CondorPhase.Returning or Ff7CondorPhase.Completed;
        bool overrun = state.Enemies.Any(Ff7CondorUnit.ReachedShed) || AllyCount == 0 && Funds < 400;
        bool cleared = state.NextEnemy > 0 && (EnemyCount == 0 || state.CommanderDefeated);
        if (state.CommanderDefeated && (!state.Won || !wave.Take(state.NextEnemy).Any(row => row.RowType == 16)) || state.Won && (!terminal || Phase == Ff7CondorPhase.Overrun || !cleared) || !state.Won && terminal && (Phase == Ff7CondorPhase.Victory || !overrun))
        {
            throw new InvalidDataException("The FFVII Condor terminal state lacks its native outcome.");
        }
        bool requiresUnit = Menu is Ff7CondorMenu.Target or Ff7CondorMenu.Rotate or Ff7CondorMenu.Commands || state.SelectingTarget;
        bool hasChoices = Menu is Ff7CondorMenu.Commands or Ff7CondorMenu.SelectUnit or Ff7CondorMenu.Recruit;
        if (Menu != Ff7CondorMenu.None && Phase is not (Ff7CondorPhase.Deployment or Ff7CondorPhase.Combat) || state.Buying && Menu != Ff7CondorMenu.Rotate || state.SelectingTarget && Menu != Ff7CondorMenu.SelectUnit)
        {
            throw new InvalidDataException("The FFVII Condor menu has no valid interaction owner.");
        }
        if (state.SelectedSlot is < -1 or >= 40 || requiresUnit && (state.SelectedSlot < 0 || state.SelectedSlot >= 20 || slots[state.SelectedSlot] is not { Hp: > 0 }) || hasChoices && (uint)state.MenuSelection >= Choices().Length)
        {
            throw new InvalidDataException("The FFVII Condor selection has no matching unit or menu entry.");
        }
    }
}
